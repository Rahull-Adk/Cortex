using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Cortex.Application.Interfaces;
using Cortex.Application.Widgets;
using Cortex.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace Cortex.Api.Controllers;

[AllowAnonymous]
[EnableCors("WidgetPublic")]
[EnableRateLimiting("WidgetPublic")]
[Route("api/public/widgets")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Tags("Widgets")]
public sealed class PublicWidgetsController(WidgetService widgets, WidgetChatService chat,
    IConversationStore store, IDataProtectionProvider protection) : ApiControllerBase
{
    private readonly ITimeLimitedDataProtector sessions = protection.CreateProtector("Cortex.WidgetSession.v2").ToTimeLimitedDataProtector();

    public sealed record Resume([RegularExpression("^[A-F0-9]{64}$")] string? VisitorToken);
    public sealed record Message([Required, StringLength(1000)] string Question,
        [Required, StringLength(2048)] string Session, Guid? ConversationId = null, Guid? RequestId = null);

    [HttpPost("{publicId}/session")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> Session(string publicId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] Resume? body, CancellationToken ct)
    {
        var origin = Request.Headers.Origin.ToString();
        var config = await widgets.GetPublicConfigAsync(publicId, origin, ct);
        if (config.IsFailure) return Problem(config.Error);
        var token = string.IsNullOrEmpty(body?.VisitorToken) ? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) : body.VisitorToken;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{publicId}|{origin}|{token}")));
        return Ok(new
        {
            config = config.Value, visitorToken = token,
            session = sessions.Protect($"{publicId}|{origin}|{hash}", TimeSpan.FromMinutes(20))
        });
    }

    private async Task<IActionResult> WithVisitor(string publicId, CancellationToken ct,
        Func<Widget, WidgetVisitor?, Task<IActionResult>> action, string? session = null)
    {
        var origin = Request.Headers.Origin.ToString();
        var bearer = Request.Headers.Authorization.ToString();
        if (session == null && bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) session = bearer[7..];
        if (string.IsNullOrEmpty(session) || session.Length > 2048) return Unauthorized();
        string identity;
        try { identity = sessions.Unprotect(session); }
        catch (CryptographicException) { return Unauthorized(); }
        var prefix = $"{publicId}|{origin}|";
        if (!identity.StartsWith(prefix, StringComparison.Ordinal)) return Unauthorized();
        var access = await widgets.ResolvePublicAsync(publicId, origin, ct);
        if (access.IsFailure) return Problem(access.Error);
        var visitor = await store.ResolveAsync(access.Value.Id, origin, identity[prefix.Length..],
            Request.Method == "POST", ct);
        return await action(access.Value, visitor);
    }

    [HttpPost("{publicId}/messages")]
    [RequestSizeLimit(16384)]
    public Task<IActionResult> Answer(string publicId, Message request, CancellationToken ct) =>
        WithVisitor(publicId, ct, async (widget, visitor) =>
        {
            if (visitor == null) return Unauthorized();
            if (request.RequestId == Guid.Empty || request.Question.Contains('\0')) return BadRequest();
            return FromResult(await chat.AnswerAsync(widget.OrganizationId, visitor, request.ConversationId,
                request.RequestId ?? Guid.NewGuid(), request.Question.Trim(), ct), Ok);
        }, request.Session);

    [HttpGet("{publicId}/conversations")]
    public Task<IActionResult> List(string publicId, Guid? before, CancellationToken ct) =>
        WithVisitor(publicId, ct, async (_, visitor) => FromResult(await chat.ListAsync(visitor, before, ct), Ok));

    [HttpGet("{publicId}/conversations/{id:guid}/messages")]
    public Task<IActionResult> Read(string publicId, Guid id, int? before, CancellationToken ct) =>
        WithVisitor(publicId, ct, async (_, visitor) => FromResult(await chat.ReadAsync(visitor, id, before, ct), Ok));

    [HttpDelete("{publicId}/conversations/{id:guid}")]
    public Task<IActionResult> Delete(string publicId, Guid id, CancellationToken ct) =>
        WithVisitor(publicId, ct, async (_, visitor) => FromResult(await chat.DeleteAsync(visitor, id, ct), NoContent));

    [HttpGet("{publicId}/config")]
    public async Task<IActionResult> Config(string publicId, CancellationToken ct) =>
        FromResult(await widgets.GetPublicConfigAsync(publicId, Request.Headers.Origin.ToString(), ct), Ok);
}
