using System.ComponentModel.DataAnnotations;

namespace Cortex.Application.Websites;

public sealed record IngestWebsiteRequest([Required, StringLength(2048)] string Url);
public sealed record WebsiteSummary(string WebsiteId, string RootUrl, string Status);
public sealed record WebsiteOperation(string WebsiteId, string JobId, string Status);
public sealed record WebsiteStatus(string WebsiteId, string RootUrl, string Status, string? LatestJobId,
    bool RecommendationsReady, int Entities, bool PolicyReady, int Documents, int Chunks);
public sealed record WebsiteOffer(string EntityId, string Name, string EntityType, decimal? Price, string? Currency,
    string? SourceUrl, string? ImageUrl, string? Explanation);
public sealed record WebsiteRecommendations(IReadOnlyList<WebsiteOffer> Items, string? Message);

public interface IWebsiteClient
{
    Task<WebsiteSummary[]> ListAsync(Guid tenant, CancellationToken ct);
    Task<WebsiteOperation> IngestAsync(Guid tenant, string url, CancellationToken ct);
    Task<WebsiteStatus> StatusAsync(Guid tenant, string site, CancellationToken ct);
    Task<WebsiteOperation> RefreshAsync(Guid tenant, string site, CancellationToken ct);
    Task<WebsiteOperation> JobAsync(Guid tenant, string job, bool cancel, CancellationToken ct);
    Task<WebsiteRecommendations> QueryAsync(Guid tenant, string site, string query, int count, CancellationToken ct);
}
