namespace Cortex.Domain.Entities;

public sealed class CatalogProductVariant
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public required string ExternalId { get; init; }
    public string? Sku { get; init; }
    public decimal Price { get; init; }
    public required string Currency { get; init; }
    public int? StockQuantity { get; init; }
    public bool? IsAvailable { get; init; }
    public string Attributes { get; init; } = "{}";
    public bool IsActive { get; set; } = true;
    public DateTime LastSyncedAt { get; set; }
}
