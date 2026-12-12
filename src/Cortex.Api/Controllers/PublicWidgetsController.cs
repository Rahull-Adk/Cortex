using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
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
public sealed class PublicWidgetsController(WidgetService widgets, WidgetChatService chat, IDataProtectionProvider protection) : ApiControllerBase
{
    private readonly ITimeLimitedDataProtector sessions = protection.CreateProtector("Cortex.WidgetSession.v1").ToTimeLimitedDataProtector();

    [HttpPost("{publicId}/session")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Session(string publicId, CancellationToken ct)
    {
        var origin = Request.Headers.Origin.ToString();
        var config = await widgets.GetPublicConfigAsync(publicId, origin, ct);
        return FromResult(config, value => Ok(new
        {
            config = value,
            session = sessions.Protect($"{publicId}|{origin}", TimeSpan.FromMinutes(20))
        }));
    }

    public sealed record Message([Required, StringLength(1000)] string Question,
        [Required, StringLength(2048)] string Session);

    [HttpPost("{publicId}/messages")]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Answer(string publicId, Message request, CancellationToken ct)
    {
        var origin = Request.Headers.Origin.ToString();
        try
        {
            if (sessions.Unprotect(request.Session) != $"{publicId}|{origin}") return Unauthorized();
        }
        catch (CryptographicException) { return Unauthorized(); }

        var result = await chat.AnswerAsync(publicId, origin, request.Question.Trim(), ct);
        return FromResult(result, answer => Ok(new { answer }));
    }

    [HttpGet("{publicId}/config")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Config(string publicId, CancellationToken ct) =>
        FromResult(await widgets.GetPublicConfigAsync(publicId, Request.Headers.Origin.ToString(), ct), Ok);
}