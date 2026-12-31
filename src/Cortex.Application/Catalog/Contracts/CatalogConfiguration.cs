using System.Text.Json;
using System.Text.Json.Serialization;
using Cortex.Domain.Entities;
using Cortex.Domain.Enums;

namespace Cortex.Application.Catalog.Contracts;

public sealed class CatalogAuthentication
{
    public CatalogAuthenticationType Type { get; init; }
    public string? HeaderName { get; init; }
    public string? Value { get; init; }
}

public sealed record CatalogPagination
{
    public CatalogPaginationType Type { get; init; }
    public string PageParameter { get; init; } = "page";
    public string? PageSizeParameter { get; init; } = "limit";
    public int? PageSize { get; init; }
    public int FirstPage { get; init; } = 1;
    public string CursorParameter { get; init; } = "cursor";
    public string? NextCursorPath { get; init; }
}

public sealed record CatalogQueryParameters
{
    public string? Search { get; init; }
    public string? Category { get; init; }
    public string? Brand { get; init; }
    public string? MinPrice { get; init; }
    public string? MaxPrice { get; init; }
    public string? Currency { get; init; }
    public string? InStock { get; init; }
    public Dictionary<string, string>? Attributes { get; init; }
}

public record OfferMapping
{
    public string ExternalId { get; init; } = "id";
    public string? Price { get; init; }
    public string? Currency { get; init; }
    public string? StockQuantity { get; init; }
    public string? IsAvailable { get; init; }
    public Dictionary<string, string>? Attributes { get; init; }
}

public sealed record VariantMapping : OfferMapping
{
    public string? Sku { get; init; }
}

public sealed record ProductMapping : OfferMapping
{
    [JsonConverter(typeof(JsonStringEnumConverter<CatalogEntityType>))]
    public CatalogEntityType? EntityType { get; init; }
    public string? ItemsPath { get; init; }
    public string? DetailPath { get; init; }
    public string Name { get; init; } = "name";
    public string? Description { get; init; }
    public string? DefaultCurrency { get; init; }
    public string? ImageUrl { get; init; }
    public string ProductUrl { get; init; } = "url";
    public string? Category { get; init; }
    public string? Brand { get; init; }
    public string? VariantsPath { get; init; }
    public VariantMapping? Variant { get; init; }
}

public record CatalogConnectionRequest
{
    public required string BaseUrl { get; init; }
    public required string ProductsPath { get; init; }
    public CatalogAuthentication? Authentication { get; init; }
    public CatalogPagination? Pagination { get; init; }
}

public sealed record CatalogIntegrationRequest : CatalogConnectionRequest
{
    public required string Name { get; init; }
    public CatalogSourceType SourceType { get; init; }
    public string? ProductDetailPath { get; init; }
    public CatalogQueryParameters? QueryParameters { get; init; }
    public required ProductMapping Mapping { get; init; }
    public int? SyncIntervalMinutes { get; init; }
    public bool IsEnabled { get; init; } = true;
}

// The only data serialized to configuration JSONB. Credentials are never part of this contract.
public sealed record CatalogConfiguration(string? HeaderName, CatalogPagination Pagination,
    CatalogQueryParameters QueryParameters, ProductMapping Mapping)
{
    public static CatalogConfiguration Read(CatalogIntegration integration) =>
        JsonSerializer.Deserialize<CatalogConfiguration>(integration.Configuration, JsonSerializerOptions.Web)!;

    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);
}
