using Cortex.Application.Interfaces;
using Cortex.Domain.Entities;
using Cortex.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cortex.Infrastructure.Repositories;

public sealed class ConversationStore(CortexDbContext db, TimeProvider clock) : IConversationStore
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private IQueryable<WidgetConversation> Active(Guid visitor)
    {
        var cutoff = Now.AddDays(-30);
        return db.Set<WidgetConversation>().Where(x => x.VisitorId == visitor && x.UpdatedAt > cutoff);
    }

    public async Task<WidgetVisitor?> ResolveAsync(Guid widgetId, string origin, string hash, bool create, CancellationToken ct)
    {
        var now = Now;
        if (create)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO widget_visitors (id, widget_id, origin, token_hash, created_at, last_seen_at)
                VALUES ({Guid.NewGuid()}, {widgetId}, {origin}, {hash}, {now}, {now})
                ON CONFLICT (token_hash) DO NOTHING
                """, ct);
        return await db.Set<WidgetVisitor>().AsNoTracking().SingleOrDefaultAsync(
            v => v.WidgetId == widgetId && v.Origin == origin && v.TokenHash == hash, ct);
    }

    // Serialize writes across tabs and API instances without holding a connection during generation.
    public async Task<bool> AcquireAsync(WidgetVisitor visitor, CancellationToken ct)
    {
        var now = Now;
        var lease = Guid.NewGuid();
        var until = now.AddMinutes(2);
        var changed = await db.Set<WidgetVisitor>()
            .Where(x => x.Id == visitor.Id && (x.LeaseUntil == null || x.LeaseUntil <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseId, lease)
                .SetProperty(x => x.LeaseUntil, until).SetProperty(x => x.LastSeenAt, now), ct);
        if (changed == 0) return false;
        visitor.LeaseId = lease;
        visitor.LeaseUntil = until;
        db.Attach(visitor);
        return true;
    }

    public async Task ReleaseAsync(WidgetVisitor visitor)
    {
        var lease = db.Entry(visitor).Property(x => x.LeaseId).OriginalValue;
        if (lease != null)
            await db.Set<WidgetVisitor>().Where(x => x.Id == visitor.Id && x.LeaseId == lease)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseId, (Guid?)null)
                    .SetProperty(x => x.LeaseUntil, (DateTime?)null), CancellationToken.None);
        db.Entry(visitor).State = EntityState.Detached;
    }

    public async Task<ChatPage<ChatSummary>> ListAsync(Guid visitor, Guid? before, CancellationToken ct)
    {
        var query = Active(visitor);
        if (before is Guid cursor)
        {
            var anchor = await query.SingleOrDefaultAsync(c => c.Id == cursor, ct);
            if (anchor == null) return new([], null);
            query = query.Where(c => c.UpdatedAt < anchor.UpdatedAt ||
                (c.UpdatedAt == anchor.UpdatedAt && c.Id.CompareTo(cursor) < 0));
        }
        var items = await query.OrderByDescending(x => x.UpdatedAt).ThenByDescending(x => x.Id)
            .Select(x => new ChatSummary(x.Id, x.Title, x.UpdatedAt)).Take(21).ToListAsync(ct);
        return new(items.Take(20).ToList(), items.Count > 20 ? items[19].Id.ToString() : null);
    }

    public Task<WidgetConversation?> FindAsync(Guid visitor, Guid id, CancellationToken ct) =>
        Active(visitor).SingleOrDefaultAsync(x => x.Id == id, ct);

    public async Task<ChatPage<ChatLine>> LinesAsync(Guid conversation, int? before, int count, CancellationToken ct)
    {
        var items = await db.Set<WidgetMessage>().Where(x => x.ConversationId == conversation &&
                (before == null || x.Sequence < before))
            .OrderByDescending(x => x.Sequence).Take(count + 1)
            .Select(x => new ChatLine(x.Id, x.Role, x.Content, x.Sequence, x.CreatedAt, null)).ToListAsync(ct);
        for (var i = 0; i < Math.Min(count, items.Count); i++)
        {
            var line = items[i];
            if (line.Role != "assistant") continue;
            var answer = StoredWidgetAnswer.Read(line.Content);
            items[i] = line with { Content = answer.Text, Recommendations = answer.Recommendations };
        }
        return new(items.Take(count).Reverse().ToList(), items.Count > count ? items[count-1].Sequence.ToString() : null);
    }

    public async Task<ChatReply?> ReplayAsync(Guid visitor, Guid request, CancellationToken ct)
    {
        var row = await (from c in Active(visitor)
         join m in db.Set<WidgetMessage>() on c.Id equals m.ConversationId
         where m.RequestId == request && m.Role == "assistant"
         select new { m.ConversationId, m.Id, m.Content }).SingleOrDefaultAsync(ct);
        if (row == null) return null;
        var answer = StoredWidgetAnswer.Read(row.Content);
        return new(row.ConversationId, row.Id, answer.Text, answer.Recommendations);
    }

    public async Task<ChatReply> AppendAsync(WidgetVisitor visitor, WidgetConversation? conversation,
        int sequence, Guid request, string question, WidgetAnswer answer, CancellationToken ct)
    {
        var now = Now;
        if (conversation == null)
        {
            var title = string.Concat(question.EnumerateRunes().Take(60));
            conversation = new WidgetConversation { VisitorId = visitor.Id, Title = title, CreatedAt = now };
            db.Add(conversation);
        }
        conversation.UpdatedAt = now;
        WidgetMessage Line(string role, string content) => new()
        {
            ConversationId = conversation.Id, Role = role, Content = content, RequestId = request,
            CreatedAt = now, Sequence = ++sequence
        };
        var user = Line("user", question);
        var reply = Line("assistant", StoredWidgetAnswer.Write(answer));
        db.AddRange(user, reply);
        // The lease concurrency token fences stale workers in the same transaction as both messages.
        visitor.LeaseId = null;
        visitor.LeaseUntil = null;
        await db.SaveChangesAsync(ct);
        return new(conversation.Id, reply.Id, answer.Text, answer.Recommendations);
    }

    public async Task<bool> DeleteAsync(Guid visitor, Guid conversation, CancellationToken ct) =>
        await Active(visitor).Where(c => c.Id == conversation).ExecuteDeleteAsync(ct) == 1;

    public async Task CleanupAsync(CancellationToken ct)
    {
        var cutoff = Now.AddDays(-30);
        await db.Set<WidgetConversation>().Where(c => c.UpdatedAt <= cutoff).ExecuteDeleteAsync(ct);
        await db.Set<WidgetVisitor>().Where(v => v.LastSeenAt <= cutoff &&
            !db.Set<WidgetConversation>().Any(c => c.VisitorId == v.Id)).ExecuteDeleteAsync(ct);
    }
}

internal sealed class ConversationCleanup(IServiceScopeFactory scopes, ILogger<ConversationCleanup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(12));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ConversationStore>().CleanupAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Conversation cleanup failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
