using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Common;
using Cortex.Domain.Entities;

namespace Cortex.Application.Interfaces;

public sealed record MerchantPageRequest(int Offset, string? Cursor, int MaxItems, CatalogSearch? Search = null);

public sealed record MerchantPage(IReadOnlyList<CatalogProduct> Products, int Received, int Rejected,
    IReadOnlyList<CatalogMappingError> Errors, string? NextCursor, int Bytes);

public interface IMerchantCatalogClient
{
    Task<Result<CatalogConnectionTest>> TestAsync(CatalogIntegration integration, CancellationToken ct);
    Task<Result<MerchantPage>> GetProductsAsync(CatalogIntegration integration, MerchantPageRequest request, CancellationToken ct);
    Task<Result<CatalogProduct>> GetProductAsync(CatalogIntegration integration, string externalId, CancellationToken ct);
}

public interface ICatalogCredentialProtector
{
    Result<string> Protect(Guid organizationId, string origin, string value);
    Result<string> Unprotect(CatalogIntegration integration);
}
