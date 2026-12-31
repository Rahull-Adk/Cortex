using Cortex.Domain.Entities;

namespace Cortex.Application.Interfaces;

public record ChatTurn(string Role, string Content);
public record ChatRecommendation(string Name, decimal? Price, string? Currency, string? Url,
    string? ImageUrl, string? Explanation = null, bool Stale = false);
public record WidgetAnswer(string Text, IReadOnlyList<ChatRecommendation>? Recommendations = null);
public record ChatReply(Guid ConversationId, Guid MessageId, string Answer,
    IReadOnlyList<ChatRecommendation>? Recommendations = null);
public record ChatSummary(Guid Id, string Title, DateTime UpdatedAt);
public record ChatLine(Guid Id, string Role, string Content, int Sequence, DateTime CreatedAt,
    IReadOnlyList<ChatRecommendation>? Recommendations = null);
public record ChatPage<T>(List<T> Items, string? NextCursor);

public interface IConversationStore
{
    Task<WidgetVisitor?> ResolveAsync(Guid widgetId, string origin, string hash, bool create, CancellationToken ct);
    Task<bool> AcquireAsync(WidgetVisitor visitor, CancellationToken ct);
    Task ReleaseAsync(WidgetVisitor visitor);
    Task<ChatPage<ChatSummary>> ListAsync(Guid visitor, Guid? before, CancellationToken ct);
    Task<WidgetConversation?> FindAsync(Guid visitor, Guid id, CancellationToken ct);
    Task<ChatPage<ChatLine>> LinesAsync(Guid conversation, int? before, int count, CancellationToken ct);
    Task<ChatReply?> ReplayAsync(Guid visitor, Guid request, CancellationToken ct);
    Task<ChatReply> AppendAsync(WidgetVisitor visitor, WidgetConversation? conversation,
        int sequence, Guid request, string question, WidgetAnswer answer, CancellationToken ct);
    Task<bool> DeleteAsync(Guid visitor, Guid conversation, CancellationToken ct);
}
