using Cortex.Application.Authorization;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using FluentValidation;

namespace Cortex.Application.Catalog;

public sealed class CatalogProductService(ICatalogRepository repository, OrganizationAuthorizer authorizer,
    IMerchantCatalogClient merchant, IValidator<CatalogSearch> searchValidator,
    IValidator<VerifyCatalogRequest> verifyValidator, CatalogOptions options, TimeProvider clock)
{
    public async Task<Result<CatalogPage<CatalogProductDto>>> SearchProductsAsync(Guid userId, Guid organizationId,
        CatalogSearch search, CancellationToken ct = default)
    {
        var access = await FindAsync(userId, organizationId, Permission.CatalogView, ct);
        if (access.IsFailure) return access.Error;
        var validation = await searchValidator.ValidateAsync(search, ct);
        if (!validation.IsValid) return Error.Validation(validation.Errors[0].ErrorMessage);
        var integration = access.Value;
        var result = await repository.SearchAsync(integration.Id, search, ct);
        return new CatalogPage<CatalogProductDto>(result.Items.Select(p => Stored(integration, p)).ToList(),
            result.Page, result.PageSize, result.Total);
    }

    public async Task<Result<CatalogProductDto>> GetProductAsync(Guid userId, Guid organizationId, Guid productId,
        CancellationToken ct = default)
    {
        var access = await FindAsync(userId, organizationId, Permission.CatalogView, ct);
        if (access.IsFailure) return access.Error;
        var products = await repository.FindProductsAsync(access.Value.Id, [productId], ct);
        return products.Count == 0 ? CatalogErrors.NotFound : Stored(access.Value, products[0]);
    }

    public async Task<Result<CatalogLiveSearch>> SearchLiveProductsAsync(Guid userId, Guid organizationId,
        CatalogSearch search, string? cursor = null, CancellationToken ct = default)
    {
        var access = await FindAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        var integration = access.Value;
        var configuration = CatalogConfiguration.Read(integration);
        if (configuration.QueryParameters.Search == null) return CatalogErrors.Unsupported;
        var validation = await searchValidator.ValidateAsync(search, ct);
        if (!validation.IsValid) return Error.Validation(validation.Errors[0].ErrorMessage);
        var type = configuration.Pagination.Type;
        if (type != CatalogPaginationType.Page && search.Page != 1 ||
            cursor != null && (type != CatalogPaginationType.Cursor || cursor.Length is 0 or > 1024 || cursor.Any(char.IsControl)))
            return Error.Validation("Use the pagination method supported by this merchant.");

        var result = await merchant.GetProductsAsync(integration, new(search.Page - 1, cursor, search.PageSize, search), ct);
        if (result.IsFailure) return result.Error;
        if (!await repository.IsCurrentAsync(integration, ct)) return CatalogErrors.Changed;

        var now = clock.GetUtcNow().UtcDateTime;
        var page = result.Value;
        var ids = page.Products.Select(p => p.ExternalId).ToArray();
        var matched = (await repository.MatchProductsAsync(integration.Id, ids, ct)).ToDictionary(p => p.ExternalId);
        var products = page.Products.Select(p =>
            CatalogProductDto.From(p, "live", now, matched.GetValueOrDefault(p.ExternalId))).ToList();
        return new CatalogLiveSearch(products, page.Errors, page.NextCursor,
            type == CatalogPaginationType.Page && page.Received >= search.PageSize ? search.Page + 1 : null);
    }

    public async Task<Result<CatalogProductDto>> GetLiveProductAsync(Guid userId, Guid organizationId, Guid productId,
        CancellationToken ct = default)
    {
        var result = await VerifyProductsAsync(userId, organizationId, new([new(productId)]), ct);
        if (result.IsFailure) return result.Error;
        return result.Value[0].Product is { } product ? product : CatalogErrors.NotFound;
    }

    public async Task<Result<IReadOnlyList<CatalogVerification>>> VerifyProductsAsync(Guid userId, Guid organizationId,
        VerifyCatalogRequest request, CancellationToken ct = default)
    {
        var access = await FindAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        var integration = access.Value;
        if (integration.ProductDetailPath == null) return CatalogErrors.Unsupported;
        var validation = await verifyValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Error.Validation(validation.Errors[0].ErrorMessage);

        return await VerifyAsync(integration, request, ct);
    }

    internal async Task<Result<IReadOnlyList<CatalogVerification>>> VerifyAsync(CatalogIntegration integration,
        VerifyCatalogRequest request, CancellationToken ct)
    {

        var ids = request.Items.Select(i => i.ProductId).Distinct().ToArray();
        var stored = (await repository.FindProductsAsync(integration.Id, ids, ct)).ToDictionary(p => p.Id);
        bool Owned(VerifyCatalogItem item) => stored.TryGetValue(item.ProductId, out var p) &&
            (item.VariantId == null || p.Variants.Any(v => v.Id == item.VariantId));

        // Share a detail response across variants and never use the scoped DbContext from concurrent tasks.
        var live = new Dictionary<Guid, Result<CatalogProduct>>();
        foreach (var batch in request.Items.Where(Owned).Select(i => i.ProductId).Distinct().Chunk(options.VerificationConcurrency))
        {
            if (!await repository.IsCurrentAsync(integration, ct)) return CatalogErrors.Changed;
            var results = await Task.WhenAll(batch.Select(id => merchant.GetProductAsync(integration, stored[id].ExternalId, ct)));
            for (var i = 0; i < batch.Length; i++) live.Add(batch[i], results[i]);
        }
        if (!await repository.IsCurrentAsync(integration, ct)) return CatalogErrors.Changed;

        var now = clock.GetUtcNow().UtcDateTime;
        var verified = new List<CatalogVerification>();
        foreach (var item in request.Items)
        {
            CatalogVerification Unavailable() => new(item.ProductId, item.VariantId, "unavailable", null, null,
                "The requested product or variant is unavailable.");
            if (!Owned(item))
            {
                verified.Add(Unavailable());
                continue;
            }

            var product = stored[item.ProductId];
            var result = live[item.ProductId];
            var valid = result.IsSuccess && result.Value.ExternalId == product.ExternalId;
            var dto = valid ? CatalogProductDto.From(result.Value, "live", now, product)
                : CatalogProductDto.From(product, "stale");
            var variant = item.VariantId.HasValue ? dto.Variants.SingleOrDefault(v => v.Id == item.VariantId) : null;
            if (item.VariantId.HasValue && variant == null) verified.Add(Unavailable());
            else verified.Add(new(item.ProductId, item.VariantId, dto.Freshness, dto, variant,
                valid ? null : "Live verification failed. Showing synchronized data."));
        }
        return verified;
    }

    private async Task<Result<CatalogIntegration>> FindAsync(Guid userId, Guid organizationId,
        Permission permission, CancellationToken ct)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, permission, ct);
        if (access.IsFailure) return access.Error;
        var integration = await repository.FindAsync(organizationId, ct);
        if (integration == null) return CatalogErrors.NotConnected;
        if (permission == Permission.CatalogManage && !integration.IsEnabled) return CatalogErrors.Disabled;
        return integration;
    }

    internal CatalogProductDto Stored(CatalogIntegration integration, CatalogProduct product)
    {
        var stale = !integration.IsEnabled || integration.LastSuccessfulSyncAt != product.LastSyncedAt ||
            product.LastSyncedAt < integration.UpdatedAt ||
            product.LastSyncedAt.AddMinutes(integration.SyncIntervalMinutes) <= clock.GetUtcNow().UtcDateTime;
        return CatalogProductDto.From(product, stale ? "stale" : "synced");
    }
}
