using Cortex.Application.Catalog;
using Cortex.Application.Common;
using Cortex.Application.Interfaces;
using Cortex.Application.Subscriptions;
using Cortex.Domain.Entities;

namespace Cortex.Application.Widgets;

public sealed class WidgetChatService(IConversationStore store, EntitlementService entitlements, IWidgetAnswerProvider answers,
    IWidgetRecommendations recommendations)
{
    private static readonly Error Missing = Error.NotFound("Conversation not found.");
    private static readonly Error Busy = Error.Conflict("Another message is being processed. Please retry.");

    public async Task<Result<ChatPage<ChatSummary>>> ListAsync(WidgetVisitor? visitor, Guid? before, CancellationToken ct)
    {
        if (visitor == null) return new ChatPage<ChatSummary>([], null);
        return await store.ListAsync(visitor.Id, before, ct);
    }

    public async Task<Result<ChatPage<ChatLine>>> ReadAsync(WidgetVisitor? visitor, Guid id, int? before, CancellationToken ct)
    {
        if (visitor == null || await store.FindAsync(visitor.Id, id, ct) == null) return Missing;
        return await store.LinesAsync(id, before, 50, ct);
    }

    public async Task<Result> DeleteAsync(WidgetVisitor? visitor, Guid id, CancellationToken ct)
    {
        if (visitor == null) return Missing;
        if (!await store.AcquireAsync(visitor, ct)) return Busy;
        try { return await store.DeleteAsync(visitor.Id, id, ct) ? Result.Success() : Missing; }
        finally { await store.ReleaseAsync(visitor); }
    }

    public async Task<Result<ChatReply>> AnswerAsync(Guid organizationId, WidgetVisitor visitor, Guid? id,
        Guid request, string question, CancellationToken ct)
    {
        if (!await store.AcquireAsync(visitor, ct)) return Busy;
        try
        {
            var replay = await store.ReplayAsync(visitor.Id, request, ct);
            if (replay != null)
            {
                if (id != null && replay.ConversationId != id) return Missing;
                return replay;
            }
            WidgetConversation? conversation = null;
            List<ChatLine> lines = [];
            if (id is Guid existing)
            {
                conversation = await store.FindAsync(visitor.Id, existing, ct);
                if (conversation == null) return Missing;
                lines = (await store.LinesAsync(existing, null, 6, ct)).Items;
            }
            var history = lines.Select(x => new ChatTurn(x.Role,
                string.Concat(x.Content.EnumerateRunes().Take(4000)))).ToList();
            return await entitlements.GenerateAiAnswerAsync<ChatReply>(organizationId, async () =>
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
                budget.CancelAfter(TimeSpan.FromSeconds(100)); // Stay inside the two-minute visitor lease.
                var recommendation = await recommendations.TryAnswerAsync(organizationId, question, history, budget.Token, visitor.Origin);
                if (recommendation is { IsFailure: true }) return recommendation.Error;
                var answer = recommendation?.Value ?? new WidgetAnswer(
                    await answers.AnswerAsync(organizationId, question, budget.Token, history));
                return await store.AppendAsync(visitor, conversation, lines.LastOrDefault()?.Sequence ?? 0,
                    request, question, answer, CancellationToken.None);
            }, ct);
        }
        finally { await store.ReleaseAsync(visitor); }
    }
}
