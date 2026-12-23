using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cortex.Api.Controllers;

[Authorize]
[Tags("Catalog integration")]
[Route("api/organizations/{organizationId:guid}/catalog")]
[RequestSizeLimit(65536)]
[ProducesProblem(401, Description = "Sign in to Cortex.")]
[ProducesProblem(403, Description = "Only Owners and Admins can manage the catalog.")]
[ProducesProblem(404, Description = "Organization or catalog integration not found.")]
public sealed class CatalogIntegrationsController(CatalogIntegrationService integrations, CatalogSyncService sync)
    : ApiControllerBase
{
    [HttpPost("integration/test")]
    [EndpointSummary("Test a merchant connection without saving it")]
    [EndpointDescription("Supply a public HTTPS origin and a collection path. Use a read-only credential if required. The sample contains field types and example paths. Sensitive fields are omitted.")]
    [ProducesResponseType<CatalogConnectionTest>(200, "application/json")]
    [ProducesValidationProblem]
    [ProducesProblem(429)]
    [ProducesProblem(502)]
    [ProducesProblem(503)]
    public async Task<IActionResult> Test(Guid organizationId, CatalogConnectionRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await integrations.TestAsync(userId, organizationId, request, ct), Ok);
    }

    [HttpPost("integration/preview")]
    [EndpointSummary("Preview the first five merchant records")]
    [EndpointDescription("Use the same body as Create. Product paths are relative to each item, variant paths to each variant. Leave itemsPath empty for a root array. The preview reports mapping errors without writing to the catalog.")]
    [ProducesResponseType<CatalogPreview>(200, "application/json")]
    [ProducesValidationProblem]
    [ProducesProblem(429)]
    [ProducesProblem(502)]
    [ProducesProblem(503)]
    public async Task<IActionResult> Preview(Guid organizationId, CatalogIntegrationRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await integrations.PreviewAsync(userId, organizationId, request, ct), Ok);
    }

    [HttpPost("integration")]
    [EndpointSummary("Connect one product source and schedule its initial import")]
    [EndpointDescription("Use a read-only API key or bearer token. Cortex can only send GET requests and cannot check the scope granted by the merchant. Store credentials only in authentication.value.")]
    [ProducesResponseType<CatalogIntegrationDto>(201, "application/json")]
    [ProducesValidationProblem]
    [ProducesProblem(409)]
    [ProducesProblem(503)]
    public async Task<IActionResult> Create(Guid organizationId, CatalogIntegrationRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await integrations.SaveAsync(userId, organizationId, request, true, ct),
            dto => CreatedAtAction(nameof(Get), new { organizationId }, dto));
    }

    [HttpGet("integration")]
    [EndpointSummary("Read catalog settings and live capabilities without credentials")]
    [ProducesResponseType<CatalogIntegrationDto>(200, "application/json")]
    public async Task<IActionResult> Get(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await integrations.GetAsync(userId, organizationId, ct), Ok);
    }

    [HttpPut("integration")]
    [EndpointSummary("Replace settings, rotate credentials or suspend the catalog")]
    [EndpointDescription("Omit authentication or its value to keep the credential for the same origin, authentication type and header. Set type to None to clear it. Enabled configurations schedule a fresh import.")]
    [ProducesResponseType<CatalogIntegrationDto>(200, "application/json")]
    [ProducesValidationProblem]
    [ProducesProblem(409)]
    [ProducesProblem(503)]
    public async Task<IActionResult> Update(Guid organizationId, CatalogIntegrationRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await integrations.SaveAsync(userId, organizationId, request, false, ct), Ok);
    }

    [HttpDelete("integration")]
    [EndpointSummary("Disconnect and delete the imported products, variants and sync history")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Delete(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await integrations.DeleteAsync(userId, organizationId, ct), NoContent);
    }

    [HttpPost("sync")]
    [EndpointSummary("Queue a sync or return the pending or running operation")]
    [ProducesResponseType<CatalogSyncRunDto>(202, "application/json")]
    [ProducesProblem(409)]
    public async Task<IActionResult> Trigger(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await sync.TriggerAsync(userId, organizationId, ct),
            run => AcceptedAtAction(nameof(Status), new { organizationId }, run));
    }

    [HttpGet("sync/status")]
    [EndpointSummary("Read the latest operation and next scheduled sync")]
    [ProducesResponseType<CatalogSyncState>(200, "application/json")]
    public async Task<IActionResult> Status(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await sync.StatusAsync(userId, organizationId, ct), Ok);
    }

    [HttpGet("sync/history")]
    [EndpointSummary("List synchronization results, newest first")]
    [ProducesResponseType<CatalogPage<CatalogSyncRunDto>>(200, "application/json")]
    [ProducesProblem(400)]
    public async Task<IActionResult> History(Guid organizationId, CancellationToken ct, int page = 1, int pageSize = 20)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await sync.HistoryAsync(userId, organizationId, page, pageSize, ct), Ok);
    }
}
