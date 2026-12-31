using System.Text.Json;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;

namespace Cortex.Application.Catalog.Contracts;

public sealed record CatalogAuthenticationDto(CatalogAuthenticationType Type, string? HeaderName, bool HasCredentials);

public sealed record CatalogCapabilities(bool LiveSearch, bool LiveVerification);

public sealed record CatalogIntegrationDto(Guid Id, Guid OrganizationId, string Name, CatalogSourceType SourceType,
    string BaseUrl, string ProductsPath, string? ProductDetailPath, CatalogAuthenticationDto Authentication,
    CatalogPagination Pagination, CatalogQueryParameters QueryParameters, ProductMapping Mapping,
    int SyncIntervalMinutes, bool IsEnabled, DateTime? LastSuccessfulSyncAt, DateTime? NextSyncAt,
    DateTime CreatedAt, DateTime UpdatedAt, CatalogCapabilities Capabilities);

public sealed record CatalogConnectionTest(JsonElement Sample, IReadOnlyList<string> FieldPaths, bool Truncated);
public sealed record CatalogMappingError(int Index, string Field, string Message);
public sealed record CatalogPreview(IReadOnlyList<CatalogProductDto> Products, IReadOnlyList<CatalogMappingError> Errors);

public sealed record CatalogSyncRunDto(Guid Id, CatalogSyncTrigger Trigger, CatalogSyncStatus Status,
    DateTime QueuedAt, DateTime? StartedAt, DateTime? CompletedAt, int Imported, int Updated, int Deactivated,
    int Rejected, string? ErrorSummary)
{
    public static CatalogSyncRunDto From(CatalogSyncRun run) => new(run.Id, run.Trigger, run.Status,
        run.QueuedAt, run.StartedAt, run.CompletedAt, run.Imported, run.Updated, run.Deactivated, run.Rejected, run.ErrorSummary);
}

public sealed record CatalogSyncState(bool IsEnabled, DateTime? LastSuccessfulSyncAt, DateTime? NextSyncAt,
    CatalogSyncRunDto? Latest, bool RecommendationsReady);

public sealed record CatalogPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public sealed record CatalogVariantDto(Guid? Id, string ExternalId, string? Sku, decimal Price,
    string Currency, int? StockQuantity, bool? IsAvailable, Dictionary<string, string> Attributes);

public sealed record CatalogProductDto(Guid? Id, string ExternalId, string Name, string? Description,
    string? Category, string? Brand, decimal? Price, string? Currency, string? ImageUrl, string ProductUrl,
    int? StockQuantity, bool? IsAvailable, Dictionary<string, string> Attributes,
    IReadOnlyList<CatalogVariantDto> Variants, string Freshness, DateTime? LastSyncedAt, DateTime? VerifiedAt)
{
    public static CatalogProductDto From(CatalogProduct product, string freshness,
        DateTime? verifiedAt = null, CatalogProduct? stored = null)
    {
        var matchedVariants = stored?.Variants.ToDictionary(v => v.ExternalId, v => (Guid?)v.Id, StringComparer.Ordinal);
        stored ??= product.Id == Guid.Empty ? null : product;
        return new(stored?.Id, product.ExternalId, product.Name, product.Description, product.Category, product.Brand,
            product.Price, product.Currency, product.ImageUrl, product.ProductUrl, product.StockQuantity,
            product.IsAvailable, Read(product.Attributes), product.Variants.Where(v => v.IsActive)
                .OrderBy(v => v.ExternalId, StringComparer.Ordinal)
                .Select(v => new CatalogVariantDto(v.Id != Guid.Empty ? v.Id : matchedVariants?.GetValueOrDefault(v.ExternalId),
                    v.ExternalId, v.Sku, v.Price, v.Currency, v.StockQuantity, v.IsAvailable, Read(v.Attributes))).ToList(),
            freshness, stored?.LastSyncedAt, verifiedAt);
    }

    private static Dictionary<string, string> Read(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
}

public sealed record CatalogSearch
{
    public string? Search { get; init; }
    public string? Category { get; init; }
    public string? Brand { get; init; }
    public decimal? MinPrice { get; init; }
    public decimal? MaxPrice { get; init; }
    public string? Currency { get; init; }
    public bool? InStock { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public Dictionary<string, string> Attributes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record VerifyCatalogItem(Guid ProductId, Guid? VariantId = null);
public sealed record VerifyCatalogRequest(IReadOnlyList<VerifyCatalogItem> Items);
public sealed record CatalogVerification(Guid ProductId, Guid? VariantId, string Freshness,
    CatalogProductDto? Product, CatalogVariantDto? Variant, string? Error);
public sealed record CatalogLiveSearch(IReadOnlyList<CatalogProductDto> Items,
    IReadOnlyList<CatalogMappingError> Errors, string? NextCursor, int? NextPage);
