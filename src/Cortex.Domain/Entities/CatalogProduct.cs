namespace Cortex.Domain.Entities;

public sealed class CatalogProduct
{
    public Guid Id { get; set; }
    public Guid IntegrationId { get; set; }
    public required string ExternalId { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public string? Category { get; init; }
    public string? Brand { get; init; }
    public decimal? Price { get; init; }
    public string? Currency { get; init; }
    public string? ImageUrl { get; init; }
    public required string ProductUrl { get; init; }
    public int? StockQuantity { get; init; }
    public bool? IsAvailable { get; init; }
    public string Attributes { get; init; } = "{}";
    public bool IsActive { get; set; } = true;
    public DateTime LastSyncedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<CatalogProductVariant> Variants { get; init; } = [];
}
