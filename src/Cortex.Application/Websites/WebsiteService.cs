using System.Net;
using System.Text.Json;
using Cortex.Application.Authorization;
using Cortex.Application.Catalog;
using Cortex.Application.Catalog.Contracts;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Application.Subscriptions;

namespace Cortex.Application.Websites;

public sealed class WebsiteService(OrganizationAuthorizer authorizer, EntitlementService entitlements,
    IWebsiteClient client)
{
    public Task<Result<WebsiteSummary[]>> ListAsync(Guid user, Guid org, CancellationToken ct) =>
        AuthorizedAsync(user, org, Permission.CatalogView, () => client.ListAsync(org, ct), ct);

    public Task<Result<WebsiteStatus>> StatusAsync(Guid user, Guid org, string site, CancellationToken ct) =>
        AuthorizedAsync(user, org, Permission.CatalogView, () => client.StatusAsync(org, site, ct), ct, site);

    public Task<Result<WebsiteOperation>> JobAsync(Guid user, Guid org, string job, bool cancel, CancellationToken ct) =>
        AuthorizedAsync(user, org, cancel ? Permission.CatalogManage : Permission.CatalogView,
            () => client.JobAsync(org, job, cancel, ct), ct, job);

    public Task<Result<WebsiteOperation>> IngestAsync(Guid user, Guid org, string url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 2048 || url.Contains('\\') ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !MerchantEndpoint.TryOrigin(uri.GetLeftPart(UriPartial.Authority), false, out _))
            return Task.FromResult<Result<WebsiteOperation>>(Error.Validation("Provide a public HTTPS URL without credentials, query or fragment."));
        return AuthorizedAsync(user, org, Permission.CatalogManage,
            () => client.IngestAsync(org, uri.AbsoluteUri, ct), ct, ingestion: true);
    }

    public Task<Result<WebsiteOperation>> RefreshAsync(Guid user, Guid org, string site, CancellationToken ct) =>
        AuthorizedAsync(user, org, Permission.CatalogManage, () => client.RefreshAsync(org, site, ct), ct,
            site, ingestion: true);

    public async Task<Result<WebsiteRecommendations>> PreviewAsync(Guid user, Guid org, string site,
        RecommendationRequest request, CancellationToken ct)
    {
        var access = await authorizer.AuthorizeAsync(user, org, Permission.CatalogManage, ct);
        if (access.IsFailure) return access.Error;
        if (!ValidId(site) || !request.IsValid()) return Error.Validation("Invalid website or recommendation request.");
        return await entitlements.GenerateAiAnswerAsync(org,
            () => CallAsync(() => client.QueryAsync(org, site, request.Query.Trim(), request.Count, ct), ct), ct);
    }

    internal async Task<Result<WidgetAnswer>?> AnswerAsync(Guid org, string origin, string question, CancellationToken ct)
    {
        var listing = await CallAsync(() => client.ListAsync(org, ct), ct);
        if (listing.IsFailure) return listing.Error;
        var sites = listing.Value;
        if (sites.Length == 0) return null;
        // A single website can serve a local test widget. With multiple sites use only an exact origin.
        var matches = sites.Length == 1 ? sites : sites.Where(s => string.Equals(
            new Uri(s.RootUrl).GetLeftPart(UriPartial.Authority), origin, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1 || !ValidId(matches[0].WebsiteId)) return null;
        var result = await CallAsync(() => client.QueryAsync(org, matches[0].WebsiteId, question, 3, ct), ct);
        if (result.IsFailure) return result.Error;
        if (result.Value.Items.Count == 0)
            return new WidgetAnswer(string.IsNullOrWhiteSpace(result.Value.Message) ? "I couldn't find matching items." : result.Value.Message);
        var text = string.Join("\n\n", result.Value.Items.Select((item, i) =>
        {
            var price = item.Price == null ? "" : FormattableString.Invariant($" — {item.Price:0.####} {item.Currency}").TrimEnd();
            var explanation = string.IsNullOrWhiteSpace(item.Explanation) ? "" : $"\n{item.Explanation}";
            var link = item.SourceUrl == null ? "" : $"\n{item.SourceUrl}";
            return $"{i + 1}. {item.Name}{price}{explanation}{link}";
        }));
        return new WidgetAnswer(text, result.Value.Items.Select(item => new ChatRecommendation(item.Name,
            item.Price, item.Currency, item.SourceUrl, item.ImageUrl, item.Explanation)).ToArray());
    }

    private async Task<Result<T>> AuthorizedAsync<T>(Guid user, Guid org, Permission permission, Func<Task<T>> action,
        CancellationToken ct, string? id = null, bool ingestion = false)
    {
        var access = await authorizer.AuthorizeAsync(user, org, permission, ct);
        if (access.IsFailure) return access.Error;
        if (id != null && !ValidId(id)) return Error.Validation("Invalid website or job ID.");
        if (ingestion)
        {
            var paid = await entitlements.CheckIngestionAsync(org, ct);
            if (paid.IsFailure) return paid.Error;
        }
        return await CallAsync(action, ct);
    }

    public static bool ValidId(string? id) => id is { Length: > 0 and <= 128 } &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static async Task<Result<T>> CallAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try { return await action(); }
        catch (HttpRequestException ex)
        {
            return ex.StatusCode switch
            {
                HttpStatusCode.Forbidden or HttpStatusCode.NotFound => Error.NotFound("Website or job not found."),
                HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => Error.Validation("Website request rejected."),
                HttpStatusCode.Conflict => Error.Conflict("Website recommendations are not ready."),
                HttpStatusCode.TooManyRequests => new Error(ErrorType.RateLimited, "Please retry later."),
                _ => Unavailable
            };
        }
        catch (JsonException) { return Unavailable; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Unavailable; }
    }

    private static readonly Error Unavailable = new(ErrorType.Unavailable, "The website service is unavailable.");
}
