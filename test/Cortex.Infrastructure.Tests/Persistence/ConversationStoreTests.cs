using Cortex.Domain.Entities;
using Cortex.Application.Interfaces;
using Cortex.Infrastructure.Persistence;
using Cortex.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Cortex.Infrastructure.Tests.Persistence;

public sealed class ConversationStoreTests
{
    [Fact]
    public async Task MigratesAndScopesHistoryOrdersPagesAndExpiresInactiveChats()
    {
        await using var postgres = new TestPostgres();
        await postgres.StartAsync();
        var connection = postgres.GetConnectionString();
        var options = new DbContextOptionsBuilder<CortexDbContext>().UseNpgsql(connection).Options;
        await using var db = new CortexDbContext(options);
        await db.Database.MigrateAsync();
        var owner = User.Create("Owner", "history@example.com");
        var organization = Organization.Create("Store", "history-store", owner.Id);
        const string origin = "https://store.test";
        var widget = Widget.Create(organization.Id, "Store", "Hello", "#000000", "right", [origin]);
        db.AddRange(owner, organization, widget);
        await db.SaveChangesAsync();
        var clock = new Clock();
        var store = new ConversationStore(db, clock);
        var ct = CancellationToken.None;
        var visitor = (await store.ResolveAsync(widget.Id, origin, "hash", true, ct))!;
        Assert.Null(await store.ResolveAsync(widget.Id, "https://other.test", "hash", false, ct));
        Assert.True(await store.AcquireAsync(visitor, ct));
        await using var other = new CortexDbContext(options);
        var concurrent = new ConversationStore(other, clock);
        Assert.False(await concurrent.AcquireAsync((await concurrent.ResolveAsync(widget.Id, origin, "hash", false, ct))!, ct));
        var request = Guid.NewGuid();
        var offer = new ChatRecommendation("Lunch", 10, "USD", "https://store.test/lunch", "https://store.test/lunch.jpg");
        var first = await store.AppendAsync(visitor, null, 0, request, "What time?", new("Noon", [offer]), ct);
        await store.ReleaseAsync(visitor);
        var replay = await store.ReplayAsync(visitor.Id, request, ct);
        Assert.Equal(first.MessageId, replay!.MessageId);
        Assert.Equal(first.Answer, replay.Answer);
        Assert.Equal(offer, Assert.Single(replay.Recommendations!));
        var lines = (await store.LinesAsync(first.ConversationId, null, 2, ct)).Items;
        Assert.Null(lines[0].Recommendations);
        Assert.Equal(offer, Assert.Single(lines[1].Recommendations!));
        Assert.Null(await store.ReplayAsync(Guid.NewGuid(), request, ct));
        Assert.Null(await store.FindAsync(Guid.NewGuid(), first.ConversationId, ct));
        Assert.False(await store.DeleteAsync(Guid.NewGuid(), first.ConversationId, ct));
        var chat = await store.FindAsync(visitor.Id, first.ConversationId, ct);
        Assert.NotNull(chat);
        for (int i = 1; i <= 25; i++)
        {
            Assert.True(await store.AcquireAsync(visitor, ct));
            await store.AppendAsync(visitor, chat, 2*i, Guid.NewGuid(), $"Q{i}", new($"A{i}"), ct);
            await store.ReleaseAsync(visitor);
        }
        var page = await store.LinesAsync(chat.Id, null, 50, ct);
        Assert.Equal("3", page.NextCursor);
        Assert.Equal("A25", page.Items.Last().Content);
        Assert.Equal("Noon", (await store.LinesAsync(chat.Id, 3, 50, ct)).Items.Last().Content);
        for (int i = 0; i < 20; i++)
        {
            Assert.True(await store.AcquireAsync(visitor, ct));
            await store.AppendAsync(visitor, null, 0, Guid.NewGuid(), "Question", new("Answer"), ct);
            await store.ReleaseAsync(visitor);
        }
        var recent = await store.ListAsync(visitor.Id, null, ct);
        Assert.Equal(20, recent.Items.Count);
        Assert.Single((await store.ListAsync(visitor.Id, Guid.Parse(recent.NextCursor!), ct)).Items);
        Assert.True(await store.DeleteAsync(visitor.Id, chat.Id, ct));
        Assert.Empty((await store.LinesAsync(chat.Id, null, 50, ct)).Items);
        clock.Now = clock.Now.AddDays(30);
        Assert.Empty((await store.ListAsync(visitor.Id, null, ct)).Items);
        await store.CleanupAsync(ct);
        Assert.False(await db.Set<WidgetMessage>().AnyAsync());
        Assert.False(await db.Set<WidgetVisitor>().AnyAsync());
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
