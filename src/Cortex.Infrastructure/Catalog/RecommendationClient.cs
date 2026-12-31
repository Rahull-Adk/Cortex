using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;

namespace Cortex.Infrastructure.Catalog;

public sealed class RecommendationClient(HttpClient http) : IRecommendationClient
{
    private sealed record Intent([property: JsonPropertyName("canonical_intent")] string? Name);

    private sealed record IngestResult([property: JsonPropertyName("website_id")] Guid WebsiteId,
        [property: JsonPropertyName("entities_received"), JsonRequired] int Received);

    private sealed record Hit([property: JsonPropertyName("website_id")] Guid WebsiteId,
        [property: JsonPropertyName("entity_id")] string EntityId);

    private sealed record Ranking([property: JsonPropertyName("website_id")] Guid WebsiteId,
        Hit[] Recommendations, string? Message);

    internal async Task IngestAsync(Guid organizationId, Guid indexId, IReadOnlyList<CatalogProduct> products,
        bool prune, CancellationToken ct)
    {
        var data = new List<object>();
        foreach (var product in products)
        {
            var dto = CatalogProductDto.From(product, "synced");
            if (RecommendationOffer.From(dto) is not { } offer || dto.Name.Length < 2) continue;
            var attributes = new Dictionary<string, string>(dto.Attributes);
            var variant = dto.Variants.FirstOrDefault(v => v.Id == offer.VariantId);
            if (variant != null)
                foreach (var pair in variant.Attributes) attributes[pair.Key] = pair.Value;
            // The normalizer reads pre-grouped attributes before top-level offer fields.
            // Do not let a mapped custom field override the selected variant's price or stock.
            foreach (var key in new[] { "price", "currency", "availability", "brand" }) attributes.Remove(key);
            attributes.Remove("entity_type", out var type);
            data.Add(new
            {
                id = offer.ProductId, entity_type = type is { Length: > 0 and <= 64 } ? type : "product",
                name = Limit(dto.Name, 300), description = Limit(dto.Description, 3000),
                dto.Brand, category = Limit(dto.Category, 128), url = dto.ProductUrl, image_url = dto.ImageUrl,
                offer.Price, offer.Currency, availability = offer.IsAvailable, attributes
            });
        }
        if (data.Count == 0 && !prune) return;
        var response = await PostAsync<IngestResult>(organizationId, "recommendations/ingest", new
        {
            website_id = indexId, prune_missing = prune, data
        }, ct);
        // AI may deliberately discard navigation boilerplate and duplicate records after normalization.
        if (response.WebsiteId != indexId || response.Received != data.Count)
            throw new HttpRequestException("The recommendation service did not accept the entire batch.");
    }

    private static string? Limit(string? value, int length) => value == null || value.Length <= length
        ? value : string.Concat(value.EnumerateRunes().Take(length));

    public async Task<RankedProducts> QueryAsync(Guid organizationId, Guid indexId, string query, int count,
        CancellationToken ct)
    {
        var result = await PostAsync<Ranking>(organizationId, "recommendations/query", new
        {
            website_id = indexId, query, top_k = count
        }, ct);
        if (result.WebsiteId != indexId || result.Recommendations == null || result.Recommendations.Length > count)
            throw new HttpRequestException("Invalid recommendation response.");

        var ids = new List<Guid>();
        foreach (var hit in result.Recommendations)
        {
            // AI builds entity IDs from website_id, normalized entity type and the supplied source ID.
            var parts = hit?.EntityId?.Split(':');
            if (hit?.WebsiteId != indexId || parts is not [var site, _, var source] || site != indexId.ToString() ||
                !Guid.TryParseExact(source, "D", out var id))
                throw new HttpRequestException("Invalid recommendation entity.");
            if (!ids.Contains(id)) ids.Add(id);
        }
        return new(ids, ids.Count == 0 ? result.Message : null);
    }

    public async Task<bool> WantsProductsAsync(Guid organizationId, string question, IReadOnlyList<ChatTurn>? history,
        CancellationToken ct)
    {
        // The unified AI route currently passes an empty history to policy RAG.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var intent = await PostAsync<Intent>(organizationId, "intent/classify",
                new { tenant_id = organizationId, text = question, context = new { history = history ?? [] } }, timeout.Token);
            return intent.Name == "recommendation";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            // Keep document answers available during a classifier outage or a rolling upgrade.
            return false;
        }
    }

    private async Task<T> PostAsync<T>(Guid organizationId, string route, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/" + route)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-Tenant-Id", organizationId.ToString());
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ??
            throw new HttpRequestException("Missing recommendation response.");
    }
}
