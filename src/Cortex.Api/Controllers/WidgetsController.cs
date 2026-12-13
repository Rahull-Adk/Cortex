using Cortex.Application.Widgets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cortex.Api.Controllers;

[Authorize]
[Route("api/organizations/{organizationId:guid}/widget")]
[Tags("Widgets")]
public sealed class WidgetsController(WidgetService widgets, IConfiguration configuration) : ApiControllerBase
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

    [HttpGet("embed")]
    public async Task<IActionResult> Embed(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        var result = await widgets.GetAsync(userId, organizationId, ct);
        if (result.IsFailure) return Problem(result.Error);
        var address = configuration["Widget:PublicBaseUrl"];
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == "https" || (uri.IsLoopback && uri.Scheme == "http")) ||
            uri.Query.Length + uri.Fragment.Length + uri.UserInfo.Length != 0)
            return Problem(statusCode: 503, detail: "Configure Widget:PublicBaseUrl for the public API address.");
        var scriptUrl = uri.AbsoluteUri.TrimEnd('/') + "/widget.js";
        var publicId = result.Value.PublicId;
        var encodedUrl = System.Net.WebUtility.HtmlEncode(scriptUrl);
        return Ok(new { publicId, scriptUrl, snippet = $"<script async src=\"{encodedUrl}\" data-widget-id=\"{publicId}\"></script>" });
    }

    [HttpPost("rotate-public-id")]
    public async Task<IActionResult> Rotate(Guid organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return FromResult(await widgets.RotateAsync(userId, organizationId, ct), Ok);
    }
}