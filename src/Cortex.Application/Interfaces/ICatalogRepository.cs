using Cortex.Application.Catalog.Contracts;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;

namespace Cortex.Application.Interfaces;

public sealed record CatalogClaim(CatalogIntegration Integration, CatalogSyncRun Run);

public sealed record CatalogImport(CatalogSyncStatus Status, IReadOnlyCollection<CatalogProduct> Products,
    int Rejected = 0, string? Error = null);

public interface ICatalogRepository
{
    Task<CatalogIntegration?> FindAsync(Guid organizationId, CancellationToken ct);
    Task<bool> SaveAsync(CatalogIntegration integration, Guid? expectedVersion, CancellationToken ct);
    Task<bool> DeleteAsync(Guid organizationId, CancellationToken ct);
    Task<bool> IsCurrentAsync(CatalogIntegration integration, CancellationToken ct);
    Task<Guid?> ReadyIndexAsync(CatalogIntegration integration, CancellationToken ct);

    Task<CatalogSyncRun?> QueueAsync(CatalogIntegration integration, CancellationToken ct);
    Task<CatalogPage<CatalogSyncRunDto>> HistoryAsync(Guid integrationId, int page, int pageSize, CancellationToken ct);
    Task<CatalogClaim?> ClaimAsync(CancellationToken ct);
    Task<bool> RenewAsync(CatalogClaim claim, CancellationToken ct);
    Task<bool> PublishAsync(CatalogClaim claim, CatalogImport import, CancellationToken ct);

    Task<CatalogPage<CatalogProduct>> SearchAsync(Guid integrationId, CatalogSearch search, CancellationToken ct);
    Task<IReadOnlyList<CatalogProduct>> FindProductsAsync(Guid integrationId, Guid[] ids, CancellationToken ct);
    Task<IReadOnlyList<CatalogProduct>> MatchProductsAsync(Guid integrationId, string[] externalIds, CancellationToken ct);
}
