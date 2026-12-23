using Cortex.Application.Authorization;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using FluentValidation;

namespace Cortex.Application.Catalog;

public sealed class CatalogIntegrationService(ICatalogRepository repository, OrganizationAuthorizer authorizer,
    IMerchantCatalogClient merchant, ICatalogCredentialProtector credentials, CatalogOptions options,
    IValidator<CatalogConnectionRequest> connectionValidator, IValidator<CatalogIntegrationRequest> validator,
    CatalogSyncSignal signal, TimeProvider clock)
{
    public async Task<Result<CatalogConnectionTest>> TestAsync(Guid userId, Guid organizationId,
        CatalogConnectionRequest request, CancellationToken ct = default)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        var validation = await connectionValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Error.Validation(validation.Errors[0].ErrorMessage);
        var connection = Prepare(organizationId, request, null, preview: true);
        if (connection.IsFailure) return connection.Error;
        return await merchant.TestAsync(connection.Value, ct);
    }

    public async Task<Result<CatalogPreview>> PreviewAsync(Guid userId, Guid organizationId,
        CatalogIntegrationRequest request, CancellationToken ct = default)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Error.Validation(validation.Errors[0].ErrorMessage);
        var connection = Prepare(organizationId, request, null, preview: true);
        if (connection.IsFailure) return connection.Error;
        var result = await merchant.GetProductsAsync(connection.Value, new(0, null, 5), ct);
        if (result.IsFailure)
        {
            if (result.Error == CatalogErrors.Mapping)
                return new CatalogPreview([], [new(-1, "itemsPath", result.Error.Message)]);
            if (result.Error == CatalogErrors.Cursor)
                return new CatalogPreview([], [new(-1, "pagination.nextCursorPath", result.Error.Message)]);
            return result.Error;
        }
        var now = clock.GetUtcNow().UtcDateTime;
        return new CatalogPreview(result.Value.Products.Select(p => CatalogProductDto.From(p, "live", now)).ToList(),
            result.Value.Errors);
    }

    public async Task<Result<CatalogIntegrationDto>> GetAsync(Guid userId, Guid organizationId,
        CancellationToken ct = default)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        var integration = await repository.FindAsync(organizationId, ct);
        return integration == null ? CatalogErrors.NotConnected : Map(integration);
    }

    public async Task<Result<CatalogIntegrationDto>> SaveAsync(Guid userId, Guid organizationId,
        CatalogIntegrationRequest request, bool create, CancellationToken ct = default)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Error.Validation(validation.Errors[0].ErrorMessage);
        var previous = await repository.FindAsync(organizationId, ct);
        if (create && previous != null) return Error.Conflict("This organization already has a catalog integration.");
        if (!create && previous == null) return CatalogErrors.NotConnected;

        var prepared = Prepare(organizationId, request, previous, preview: false);
        if (prepared.IsFailure) return prepared.Error;
        var integration = prepared.Value;
        if (!await repository.SaveAsync(integration, previous?.Version, ct)) return CatalogErrors.Changed;
        if (integration.IsEnabled) signal.Wake();
        return Map(integration);
    }

    public async Task<Result> DeleteAsync(Guid userId, Guid organizationId, CancellationToken ct = default)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        return await repository.DeleteAsync(organizationId, ct) ? Result.Success() : CatalogErrors.NotConnected;
    }

    private Result<CatalogIntegration> Prepare(Guid organizationId, CatalogConnectionRequest request,
        CatalogIntegration? previous, bool preview)
    {
        var settings = request as CatalogIntegrationRequest;
        if (!MerchantEndpoint.TryOrigin(request.BaseUrl, options.DevelopmentSimulator, out var origin))
            return Error.Validation("Invalid merchant origin.");

        var auth = request.Authentication;
        var type = auth?.Type ?? previous?.AuthenticationType ?? CatalogAuthenticationType.None;
        var oldHeader = previous == null ? null : CatalogConfiguration.Read(previous).HeaderName;
        var header = type == CatalogAuthenticationType.ApiKey ? auth?.HeaderName ?? oldHeader : null;
        string? encrypted = null;
        if (type != CatalogAuthenticationType.None)
        {
            if (type == CatalogAuthenticationType.ApiKey && !MerchantEndpoint.ValidHeader(header))
                return Error.Validation("Provide an API key header.");
            if (auth?.Value != null)
            {
                var protectedValue = credentials.Protect(organizationId, origin, auth.Value);
                if (protectedValue.IsFailure) return protectedValue.Error;
                encrypted = protectedValue.Value;
            }
            else if (previous != null && previous.BaseUrl == origin && previous.AuthenticationType == type &&
                     string.Equals(header, oldHeader, StringComparison.OrdinalIgnoreCase))
                encrypted = previous.EncryptedCredentials;
            if (encrypted == null)
                return Error.Validation("Supply a new read-only credential for this merchant origin and authentication method.");
        }

        var pagination = request.Pagination ?? new CatalogPagination();
        var configuration = new CatalogConfiguration(header,
            pagination with { PageSize = pagination.PageSize ?? options.PageSize },
            settings?.QueryParameters ?? new(), settings?.Mapping ?? new());
        var now = clock.GetUtcNow().UtcDateTime;
        var enabled = preview || settings!.IsEnabled;
        return new CatalogIntegration
        {
            Id = previous?.Id ?? Guid.NewGuid(),
            OrganizationId = organizationId,
            Name = settings?.Name.Trim() ?? "Test",
            SourceType = settings?.SourceType ?? CatalogSourceType.RestApi,
            BaseUrl = origin,
            ProductsPath = request.ProductsPath,
            ProductDetailPath = settings?.ProductDetailPath,
            AuthenticationType = type,
            EncryptedCredentials = encrypted,
            Configuration = configuration.ToJson(),
            SyncIntervalMinutes = settings?.SyncIntervalMinutes ?? options.DefaultSyncIntervalMinutes,
            IsEnabled = enabled,
            CreatedAt = previous?.CreatedAt ?? now,
            UpdatedAt = now,
            LastSuccessfulSyncAt = previous?.LastSuccessfulSyncAt,
            NextSyncAt = enabled ? now : null
        };
    }

    private static CatalogIntegrationDto Map(CatalogIntegration integration)
    {
        var config = CatalogConfiguration.Read(integration);
        return new(integration.Id, integration.OrganizationId, integration.Name, integration.SourceType,
            integration.BaseUrl, integration.ProductsPath, integration.ProductDetailPath,
            new(integration.AuthenticationType, config.HeaderName, integration.EncryptedCredentials != null),
            config.Pagination, config.QueryParameters, config.Mapping, integration.SyncIntervalMinutes,
            integration.IsEnabled, integration.LastSuccessfulSyncAt, integration.NextSyncAt,
            integration.CreatedAt, integration.UpdatedAt, new(integration.IsEnabled && config.QueryParameters.Search != null,
                integration.IsEnabled && integration.ProductDetailPath != null));
    }
}
