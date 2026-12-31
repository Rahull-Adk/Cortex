namespace Cortex.Application.Interfaces;

public sealed record RankedProducts(IReadOnlyList<Guid> ProductIds, string? Message);

public interface IRecommendationClient
{
    Task<bool> WantsProductsAsync(Guid organizationId, string question, IReadOnlyList<ChatTurn>? history, CancellationToken ct);
    Task<RankedProducts> QueryAsync(Guid organizationId, Guid indexId, string query, int count, CancellationToken ct);
}
