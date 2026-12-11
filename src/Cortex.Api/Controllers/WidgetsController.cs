using Cortex.Application.Widgets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cortex.Api.Controllers;

[Authorize]
[Route("api/organizations/{organizationId:guid}/widget")]
[Tags("Widgets")]
public sealed class WidgetsController(WidgetService widgets) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await widgets.GetAsync(userId, organizationId, ct), Ok);
    }

    [HttpPost]
    public async Task<IActionResult> Create(Guid organizationId, SaveWidgetRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await widgets.SaveAsync(userId, organizationId, request, true, ct),
            widget => CreatedAtAction(nameof(Get), new { organizationId }, widget));
    }

    [HttpPut]
    public async Task<IActionResult> Update(Guid organizationId, SaveWidgetRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await widgets.SaveAsync(userId, organizationId, request, false, ct), Ok);
    }

    [HttpPost("rotate-public-id")]
    public async Task<IActionResult> Rotate(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await widgets.RotateAsync(userId, organizationId, ct), Ok);
    }
}