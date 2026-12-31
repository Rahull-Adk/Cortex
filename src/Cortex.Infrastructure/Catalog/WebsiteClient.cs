using System.Net.Http.Json;
using System.Text.Json;
using Cortex.Application.Websites;
using static Cortex.Application.Websites.WebsiteService;

namespace Cortex.Infrastructure.Catalog;

internal sealed class WebsiteClient(HttpClient http) : IWebsiteClient
{
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private sealed record Listing(Guid OrganizationId, WebsiteSummary[] Websites);
    private sealed record Capability(bool Ready, int Entities, int Documents, int Chunks);
    private sealed record Capabilities(Capability Recommendation, Capability PolicyQuestion);
    private sealed record Site(Guid TenantId, string WebsiteId, string RootUrl, string Status, string? LatestJobId,
        Capabilities Capabilities);
    private sealed record Job(Guid TenantId, string JobId, string WebsiteId, string Status);
    private sealed record Price(decimal? Amount, string? Currency);
    private sealed record Hit(string WebsiteId, string EntityId, string Name, string EntityType, Price? Price,
        string? SourceUrl, string? ImageUrl, string? Explanation);
    private sealed record Ranking(string WebsiteId, Hit[] Recommendations, string? Message);

    public async Task<WebsiteSummary[]> ListAsync(Guid tenant, CancellationToken ct)
    {
        var result = await SendAsync<Listing>(tenant, $"documents?organization_id={tenant}", null, ct);
        if (result.OrganizationId != tenant || result.Websites == null || result.Websites.Any(x =>
            x == null || !ValidId(x.WebsiteId) || !Uri.TryCreate(x.RootUrl, UriKind.Absolute, out _))) throw Invalid();
        return result.Websites;
    }

    public async Task<WebsiteOperation> IngestAsync(Guid tenant, string url, CancellationToken ct)
    {
        var result = await SendAsync<WebsiteOperation>(tenant, "api/v1/websites/ingest",
            new { organization_id = tenant, url }, ct);
        return Check(result);
    }

    public async Task<WebsiteOperation> RefreshAsync(Guid tenant, string site, CancellationToken ct)
    {
        var result = await SendAsync<WebsiteOperation>(tenant, $"api/v1/websites/{site}/refresh", new { }, ct);
        return result.WebsiteId == site ? Check(result) : throw Invalid();
    }

    public async Task<WebsiteStatus> StatusAsync(Guid tenant, string site, CancellationToken ct)
    {
        var result = await SendAsync<Site>(tenant, $"api/v1/websites/{site}/status", null, ct);
        if (result.TenantId != tenant || result.WebsiteId != site ||
            result.Capabilities?.Recommendation is not { } rec || result.Capabilities.PolicyQuestion is not { } docs)
            throw Invalid();
        return new(site, result.RootUrl, result.Status, result.LatestJobId, rec.Ready, rec.Entities,
            docs.Ready, docs.Documents, docs.Chunks);
    }

    public async Task<WebsiteOperation> JobAsync(Guid tenant, string job, bool cancel, CancellationToken ct)
    {
        var route = $"api/v1/jobs/{job}" + (cancel ? "/cancel" : "");
        var result = await SendAsync<Job>(tenant, route, cancel ? new { } : null, ct);
        if (result.TenantId != tenant || result.JobId != job) throw Invalid();
        return Check(new(result.WebsiteId, job, result.Status));
    }

    public async Task<WebsiteRecommendations> QueryAsync(Guid tenant, string site, string query, int count, CancellationToken ct)
    {
        // The AI query route filters by website_id alone. Check ownership via the tenant-aware route first.
        var status = await StatusAsync(tenant, site, ct);
        if (!status.RecommendationsReady)
            throw new HttpRequestException("Website index is not ready.", null, System.Net.HttpStatusCode.Conflict);
        var response = await SendAsync<Ranking>(tenant, "api/v1/recommendations/query",
            new { website_id = site, query, top_k = count }, ct);
        if (response.WebsiteId != site || response.Recommendations == null || response.Recommendations.Length > count)
            throw Invalid();

        var offers = new List<WebsiteOffer>();
        foreach (var hit in response.Recommendations)
        {
            if (hit?.WebsiteId != site || hit.EntityId?.StartsWith(site + ":", StringComparison.Ordinal) != true ||
                string.IsNullOrWhiteSpace(hit.Name) || hit.Price?.Amount < 0) throw Invalid();
            offers.Add(new(hit.EntityId, hit.Name, hit.EntityType, hit.Price?.Amount, hit.Price?.Currency,
                WebLink(hit.SourceUrl), WebLink(hit.ImageUrl), hit.Explanation));
        }
        return new(offers, offers.Count == 0 ? response.Message : null);
    }

    private static string? WebLink(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" &&
        url.UserInfo.Length == 0 ? url.AbsoluteUri : null;

    private static WebsiteOperation Check(WebsiteOperation result) =>
        ValidId(result.WebsiteId) && ValidId(result.JobId) && !string.IsNullOrWhiteSpace(result.Status)
            ? result : throw Invalid();

    private static HttpRequestException Invalid() => new("Unexpected website service response.");

    private async Task<T> SendAsync<T>(Guid tenant, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, path);
        if (body != null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-Tenant-Id", tenant.ToString());
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(Wire, ct) ?? throw Invalid();
    }
}
