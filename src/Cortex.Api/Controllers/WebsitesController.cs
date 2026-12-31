using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Websites;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cortex.Api.Controllers;

[Authorize]
[Tags("Websites")]
[Route("api/organizations/{organizationId:guid}/websites")]
[ProducesProblem(401)]
[ProducesProblem(403)]
[ProducesProblem(404)]
[ProducesProblem(429)]
[ProducesProblem(503)]
public sealed class WebsitesController(WebsiteService websites) : ApiControllerBase
{
    [HttpGet]
    [EndpointSummary("List this organization's indexed websites and active ingestions")]
    [ProducesResponseType<WebsiteSummary[]>(200, "application/json")]
    public async Task<IActionResult> List(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var user)) return Unauthorized();
        return FromResult(await websites.ListAsync(user, organizationId, ct), Ok);
    }

    [HttpPost("ingest")]
    [ProducesValidationProblem]
    [RequestSizeLimit(8192)]
    [EndpointSummary("Index a public HTTPS website for recommendations and policy answers")]
    [ProducesProblem(402)]
    [ProducesResponseType<WebsiteOperation>(202, "application/json")]
    public async Task<IActionResult> Ingest(Guid organizationId, IngestWebsiteRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var user)) return Unauthorized();
        return FromResult(await websites.IngestAsync(user, organizationId, request.Url, ct),
            job => AcceptedAtAction(nameof(Job), new { organizationId, jobId = job.JobId }, job));
    }

    [HttpGet("{websiteId}/status")]
    [EndpointSummary("Check recommendation and policy readiness")]
    [ProducesResponseType<WebsiteStatus>(200, "application/json")]
    public async Task<IActionResult> Status(Guid organizationId, string websiteId, CancellationToken ct)
    {
        if (!TryGetUserId(out var user)) return Unauthorized();
        return FromResult(await websites.StatusAsync(user, organizationId, websiteId, ct), Ok);
    }

    [HttpPost("{websiteId}/refresh")]
    [EndpointSummary("Refresh an indexed website")]
    [ProducesProblem(402)]
    [ProducesResponseType<WebsiteOperation>(202, "application/json")]
    public async Task<IActionResult> Refresh(Guid organizationId, string websiteId, CancellationToken ct)
    {
        if (!TryGetUserId(out var user)) return Unauthorized();
        return FromResult(await websites.RefreshAsync(user, organizationId, websiteId, ct),
            job => AcceptedAtAction(nameof(Job), new { organizationId, jobId = job.JobId }, job));
    }

    [HttpGet("jobs/{jobId}")]
    [EndpointSummary("Check a website ingestion job")]
    [ProducesResponseType<WebsiteOperation>(200, "application/json")]
    public async Task<IActionResult> Job(Guid organizationId, string jobId, CancellationToken ct)
    {
        if (!TryGetUserId(out var user)) return Unauthorized();
        return FromResult(await websites.JobAsync(user, organizationId, jobId, false, ct), Ok);
    }

    [HttpPost("jobs/{jobId}/cancel")]
    [EndpointSummary("Cancel a website ingestion job")]
    [ProducesResponseType<WebsiteOperation>(200, "application/json")]
    public async Task<IActionResult> Cancel(Guid organizationId, string jobId, CancellationToken ct)
    {
        if (!TryGetUserId(out var user)) return Unauthorized();
        return FromResult(await websites.JobAsync(user, organizationId, jobId, true, ct), Ok);
    }

    [HttpPost("{websiteId}/recommendations")]
    [ProducesValidationProblem]
    [RequestSizeLimit(8192)]
    [EndpointSummary("Preview ranked website recommendations using one AI answer")]
    [ProducesProblem(402)]
    [ProducesProblem(409)]
    [ProducesResponseType<WebsiteRecommendations>(200, "application/json")]
    public async Task<IActionResult> Recommend(Guid organizationId, string websiteId, RecommendationRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var user)) return Unauthorized();
        return FromResult(await websites.PreviewAsync(user, organizationId, websiteId, request, ct), Ok);
    }
}
