using Cortex.Application.Authorization;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Cortex.Application.Catalog;

public sealed class CatalogSyncService(ICatalogRepository repository, OrganizationAuthorizer authorizer,
    IMerchantCatalogClient merchant, CatalogOptions options, CatalogSyncSignal signal, ILogger<CatalogSyncService> logger)
{
    public async Task<Result<CatalogSyncRunDto>> TriggerAsync(Guid userId, Guid organizationId, CancellationToken ct = default)
    {
        var access = await FindAsync(userId, organizationId, ct);
        if (access.IsFailure) return access.Error;
        if (!access.Value.IsEnabled) return CatalogErrors.Disabled;
        var run = await repository.QueueAsync(access.Value, ct);
        if (run == null) return CatalogErrors.Changed;
        signal.Wake();
        return CatalogSyncRunDto.From(run);
    }

    public async Task<Result<CatalogSyncState>> StatusAsync(Guid userId, Guid organizationId, CancellationToken ct = default)
    {
        var access = await FindAsync(userId, organizationId, ct);
        if (access.IsFailure) return access.Error;
        var integration = access.Value;
        var history = await repository.HistoryAsync(integration.Id, 1, 1, ct);
        return new CatalogSyncState(integration.IsEnabled, integration.LastSuccessfulSyncAt,
            integration.NextSyncAt, history.Items.FirstOrDefault(),
            integration.IsEnabled && await repository.ReadyIndexAsync(integration, ct) != null);
    }

    public async Task<Result<CatalogPage<CatalogSyncRunDto>>> HistoryAsync(Guid userId, Guid organizationId,
        int page, int pageSize, CancellationToken ct = default)
    {
        var access = await FindAsync(userId, organizationId, ct);
        if (access.IsFailure) return access.Error;
        if (page is < 1 or > 100_000 || pageSize is < 1 or > 100)
            return Error.Validation("Use a positive page number and a page size between 1 and 100.");
        return await repository.HistoryAsync(access.Value.Id, page, pageSize, ct);
    }

    private async Task<Result<CatalogIntegration>> FindAsync(Guid userId, Guid organizationId, CancellationToken ct)
    {
        var access = await authorizer.AuthorizeAsync(userId, organizationId, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        var integration = await repository.FindAsync(organizationId, ct);
        return integration == null ? CatalogErrors.NotConnected : integration;
    }

    public async Task<bool> RunNextAsync(CancellationToken ct)
    {
        var claim = await repository.ClaimAsync(ct);
        if (claim == null) return false;
        try
        {
            var import = await DownloadAsync(claim, ct);
            if (import != null) await repository.PublishAsync(claim, import, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Do not log exception text from merchant-controlled input or credentials.
            logger.LogError("Catalog run {RunId} failed with {ExceptionType}.", claim.Run.Id, ex.GetType().Name);
            await repository.PublishAsync(claim, new(CatalogSyncStatus.Failed, [], Error: "Synchronization failed."), ct);
        }
        return true;
    }

    private async Task<CatalogImport?> DownloadAsync(CatalogClaim claim, CancellationToken ct)
    {
        var pagination = CatalogConfiguration.Read(claim.Integration).Pagination;
        var products = new Dictionary<string, CatalogProduct>(StringComparer.Ordinal);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        string? warning = null;
        int rejected = 0, received = 0, variants = 0;
        long bytes = 0;

        // Discard incomplete downloads. A fully traversed catalog may still contain isolated bad records.
        CatalogImport Interrupted(string reason) => new(received == 0 ? CatalogSyncStatus.Failed : CatalogSyncStatus.Partial,
            [], rejected, reason);

        for (var offset = 0; offset < options.MaxPagesPerRun; offset++)
        {
            if (!await repository.RenewAsync(claim, ct)) return null;
            var remaining = options.MaxProductsPerRun - received;
            var result = await merchant.GetProductsAsync(claim.Integration, new(offset, cursor, remaining), ct);
            if (result.IsFailure) return Interrupted(result.Error.Message);
            var page = result.Value;
            bytes += page.Bytes;
            variants += page.Products.Sum(p => p.Variants.Count);
            if (page.Received > remaining || bytes > options.MaxRunBytes || variants > options.MaxVariantsPerRun)
                return Interrupted("The catalog exceeds the configured import limit.");

            received += page.Received;
            rejected += page.Rejected;
            if (page.Errors.FirstOrDefault() is { } error)
                warning ??= $"Page {offset + 1}, item {error.Index + 1}, {error.Field}. {error.Message}";
            var added = 0;
            foreach (var product in page.Products)
            {
                if (products.TryAdd(product.ExternalId, product)) added++;
                else
                {
                    rejected++;
                    warning ??= "Duplicate product identifiers were ignored.";
                }
            }

            if (page.Products.Count > 0 && added == 0)
                return Interrupted("The merchant repeated a product page.");
            if (pagination.Type == CatalogPaginationType.Cursor)
            {
                cursor = page.NextCursor;
                if (cursor != null && !cursors.Add(cursor)) return Interrupted("The merchant repeated a pagination cursor.");
                if (cursor != null) continue;
            }
            else if (pagination.Type == CatalogPaginationType.Page &&
                     page.Received >= (pagination.PageSize ?? options.PageSize)) continue;

            return new(rejected == 0 ? CatalogSyncStatus.Completed : CatalogSyncStatus.Partial,
                products.Values, rejected, warning);
        }
        return Interrupted("The merchant exceeded the pagination limit.");
    }
}
