using System.ComponentModel.DataAnnotations;

namespace Cortex.Application.Catalog.Contracts;

public sealed record RecommendationRequest(
    [Required, StringLength(1000)] string Query, [Range(1, 5)] int Count = 3)
{
    internal bool IsValid() => !string.IsNullOrWhiteSpace(Query) && Query.Length <= 1000 &&
        !Query.Contains('\0') && Count is >= 1 and <= 5;
}

public sealed record CatalogRecommendations(IReadOnlyList<RecommendationOffer> Items, string? Message);

public sealed record RecommendationOffer(Guid ProductId, Guid? VariantId, string Name, decimal Price, string Currency,
    string ProductUrl, string? ImageUrl, bool? IsAvailable, string Freshness, DateTime? LastSyncedAt, DateTime? VerifiedAt)
{
    public static RecommendationOffer? From(CatalogProductDto product)
    {
        if (product.Id is not Guid id || product.IsAvailable == false) return null;
        var variants = product.Variants.Where(v => v.IsAvailable != false).ToArray();
        if (product.Variants.Count > 0 && variants.Length == 0) return null;

        // Choose one real offer. Never pair one variant's stock with another variant's price.
        var currency = variants.Any(v => v.Currency == product.Currency) ? product.Currency : variants.FirstOrDefault()?.Currency;
        var variant = variants.Where(v => v.Currency == currency).OrderBy(v => v.Price).FirstOrDefault();
        if (variant == null && (product.Price == null || product.Currency == null)) return null;
        return new(id, variant?.Id, product.Name, variant?.Price ?? product.Price!.Value,
            variant?.Currency ?? product.Currency!, product.ProductUrl, product.ImageUrl,
            variant == null ? product.IsAvailable : variant.IsAvailable,
            product.Freshness, product.LastSyncedAt, product.VerifiedAt);
    }
}
