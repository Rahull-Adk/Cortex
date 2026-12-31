using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cortex.Api.Controllers;

[Authorize]
[Tags("Catalog products")]
[Route("api/organizations/{organizationId:guid}/catalog/products")]
[ProducesProblem(401, Description = "Sign in to Cortex.")]
[ProducesProblem(404, Description = "Organization, integration or product not found.")]
public sealed class CatalogProductsController(CatalogProductService products) : ApiControllerBase
{
    [HttpPost("recommendations")]
    [RequestSizeLimit(8192)]
    [EndpointSummary("Preview product recommendations")]
    [EndpointDescription("Owner or Admin. Uses one AI answer. Returns up to five available offers in ranked order.")]
    [ProducesResponseType<CatalogRecommendations>(200, "application/json")]
    [ProducesValidationProblem]
    [ProducesProblem(402)]
    [ProducesProblem(403)]
    [ProducesProblem(409)]
    [ProducesProblem(503)]
    public async Task<IActionResult> Recommend(Guid organizationId, RecommendationRequest request,
        [FromServices] CatalogRecommendationService recommendations, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await recommendations.PreviewAsync(userId, organizationId, request, ct), Ok);
    }

    [HttpGet]
    [EndpointSummary("Search the synchronized catalog")]
    [EndpointDescription("Any member. Add mapped attribute names directly to the query, for example ?search=running+shoes&color=red&size=42&maxPrice=150&currency=USD&inStock=true. All offer filters must match the same variant.")]
    [ProducesResponseType<CatalogPage<CatalogProductDto>>(200, "application/json")]
    [ProducesValidationProblem]
    public async Task<IActionResult> Search(Guid organizationId, [FromQuery] CatalogSearch query, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await products.SearchProductsAsync(userId, organizationId, WithAttributes(query), ct), Ok);
    }

    [HttpGet("{id:guid}")]
    [EndpointSummary("Get a stored product and its active variants")]
    [ProducesResponseType<CatalogProductDto>(200, "application/json")]
    public async Task<IActionResult> Get(Guid organizationId, Guid id, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await products.GetProductAsync(userId, organizationId, id, ct), Ok);
    }

    [HttpGet("{id:guid}/live")]
    [EndpointSummary("Verify a stored product with the merchant")]
    [EndpointDescription("Owner or Admin. Use the internal Cortex product ID. Check freshness for live or stale fallback data.")]
    [ProducesResponseType<CatalogProductDto>(200, "application/json")]
    [ProducesProblem(403)]
    [ProducesProblem(409)]
    public async Task<IActionResult> Live(Guid organizationId, Guid id, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await products.GetLiveProductAsync(userId, organizationId, id, ct), Ok);
    }

    [HttpPost("verify")]
    [RequestSizeLimit(8192)]
    [EndpointSummary("Verify one to five stored products or variants")]
    [EndpointDescription("Owner or Admin. Send items with a Cortex productId and optional variantId. Results follow input order. Check each result for live, stale or unavailable data.")]
    [ProducesResponseType<IReadOnlyList<CatalogVerification>>(200, "application/json")]
    [ProducesValidationProblem]
    [ProducesProblem(403)]
    [ProducesProblem(409)]
    public async Task<IActionResult> Verify(Guid organizationId, VerifyCatalogRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await products.VerifyProductsAsync(userId, organizationId, request, ct), Ok);
    }

    [HttpGet("live-search")]
    [EndpointSummary("Search directly on the merchant API")]
    [EndpointDescription("Owner or Admin. Use configured search parameters and attributes. For cursor pagination pass nextCursor as cursor on the next request.")]
    [ProducesResponseType<CatalogLiveSearch>(200, "application/json")]
    [ProducesValidationProblem]
    [ProducesProblem(403)]
    [ProducesProblem(409)]
    [ProducesProblem(429)]
    [ProducesProblem(502)]
    [ProducesProblem(503)]
    public async Task<IActionResult> LiveSearch(Guid organizationId, [FromQuery] CatalogSearch query,
        [FromQuery] string? cursor, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await products.SearchLiveProductsAsync(userId, organizationId, WithAttributes(query), cursor, ct), Ok);
    }

    private static readonly HashSet<string> StandardParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "search", "category", "brand", "minPrice", "maxPrice", "currency", "inStock", "page", "pageSize", "cursor"
    };

    private CatalogSearch WithAttributes(CatalogSearch query)
    {
        var attributes = new Dictionary<string, string>(query.Attributes, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in Request.Query)
            if (!StandardParameters.Contains(name) && !name.StartsWith("attributes[", StringComparison.OrdinalIgnoreCase))
                attributes[name] = value.ToString();
        return query with { Attributes = attributes };
    }
}
