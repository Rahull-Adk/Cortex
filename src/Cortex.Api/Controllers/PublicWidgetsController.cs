using Cortex.Application.Widgets;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Cortex.Api.Controllers;

[AllowAnonymous]
[EnableCors("WidgetPublic")]
[EnableRateLimiting("WidgetPublic")]
[Route("api/public/widgets")]
[Tags("Widgets")]
public sealed class PublicWidgetsController(WidgetService widgets) : ApiControllerBase
{
    [HttpGet("{publicId}/config")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Config(string publicId, CancellationToken ct) =>
        FromResult(await widgets.GetPublicConfigAsync(publicId, Request.Headers.Origin.ToString(), ct), Ok);
}