namespace Cortex.Domain.Entities;

public sealed class WidgetVisitor
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid WidgetId { get; init; }
    public required string TokenHash { get; init; }
    public required string Origin { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime LastSeenAt { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseUntil { get; set; }
}

public sealed class WidgetConversation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid VisitorId { get; init; }
    public required string Title { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class WidgetMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid ConversationId { get; init; }
    public required string Role { get; init; }
    public required string Content { get; init; }
    public int Sequence { get; init; }
    public Guid RequestId { get; init; }
    public DateTime CreatedAt { get; init; }
}
