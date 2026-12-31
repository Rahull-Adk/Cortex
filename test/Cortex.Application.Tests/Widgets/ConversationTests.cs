using Cortex.Application.Interfaces;
using Cortex.Application.Catalog;
using Cortex.Application.Tests.Support;
using Cortex.Application.Widgets;
using Cortex.Domain.Entities;
using Moq;

namespace Cortex.Application.Tests.Widgets;

public class ConversationTests
{
    private readonly SubscriptionFixture fx = new();
    private readonly Mock<IConversationStore> store = new();
    private readonly Mock<IWidgetAnswerProvider> ai = new();
    private readonly Mock<IWidgetRecommendations> recommendations = new();
    private readonly WidgetVisitor visitor = new() { WidgetId = Guid.NewGuid(), Origin = "https://shop.test", TokenHash = "hash" };
    private readonly Guid org;
    private readonly WidgetChatService service;
    private readonly CancellationToken ct = CancellationToken.None;

    public ConversationTests()
    {
        var organization = fx.HasOrganization(TestData.VerifiedUser("owner@example.com", "Owner"));
        fx.HasSubscription(organization, fx.Starter);
        org = organization.Id;
        store.Setup(s => s.AcquireAsync(visitor, ct)).ReturnsAsync(true);
        service = new WidgetChatService(store.Object, fx.EntitlementService, ai.Object, recommendations.Object);
    }

    private Task<int> Used() => fx.Usage.GetAiAnswersUsedAsync(org, fx.Now.AddDays(-10));

    [Fact]
    public async Task FollowUpUsesStoredPairsAndRetryDoesNotChargeAgain()
    {
        var chat = new WidgetConversation { VisitorId = visitor.Id, Title = "Refunds" };
        var request = Guid.NewGuid();
        var reply = new ChatReply(chat.Id, Guid.NewGuid(), "Yes");
        var lines = Enumerable.Range(7, 6).Select(i => new ChatLine(Guid.NewGuid(),
            i % 2 == 0 ? "assistant" : "user", $"line{i}", i, fx.Now)).ToList();
        store.Setup(s => s.FindAsync(visitor.Id, chat.Id, ct)).ReturnsAsync(chat);
        store.Setup(s => s.LinesAsync(chat.Id, null, 6, ct)).ReturnsAsync(new ChatPage<ChatLine>(lines, "7"));
        ai.Setup(a => a.AnswerAsync(org, "Digital?", It.IsAny<CancellationToken>(), It.Is<IReadOnlyList<ChatTurn>>(h =>
            h.SequenceEqual(lines.Select(l => new ChatTurn(l.Role, l.Content)))))).ReturnsAsync("Yes");
        store.Setup(s => s.AppendAsync(visitor, chat, 12, request, "Digital?", new WidgetAnswer("Yes", null), ct)).ReturnsAsync(reply);
        Assert.Equal(reply, (await service.AnswerAsync(org, visitor, chat.Id, request, "Digital?", ct)).Value);
        store.Setup(s => s.ReplayAsync(visitor.Id, request, ct)).ReturnsAsync(reply);
        Assert.Equal(reply, (await service.AnswerAsync(org, visitor, chat.Id, request, "Digital?", ct)).Value);
        Assert.Equal(1, await Used());
        Assert.Single(ai.Invocations);
    }

    [Fact]
    public async Task RecommendationUsesOneAnswerAndReplaysWithoutRequerying()
    {
        var request = Guid.NewGuid();
        var answer = new WidgetAnswer("Running shoes",
            [new("Running shoes", 95, "USD", "https://shop.example/shoes", "https://shop.example/photo.jpg")]);
        var reply = new ChatReply(Guid.NewGuid(), Guid.NewGuid(), answer.Text, answer.Recommendations);
        recommendations.Setup(r => r.TryAnswerAsync(org, "Shoes?", It.IsAny<IReadOnlyList<ChatTurn>>(),
            It.IsAny<CancellationToken>(), visitor.Origin)).ReturnsAsync(Cortex.Application.Common.Result<WidgetAnswer>.Success(answer));
        store.Setup(s => s.AppendAsync(visitor, null, 0, request, "Shoes?", answer, ct)).ReturnsAsync(reply);
        Assert.Equal(reply, (await service.AnswerAsync(org, visitor, null, request, "Shoes?", ct)).Value);
        store.Setup(s => s.ReplayAsync(visitor.Id, request, ct)).ReturnsAsync(reply);
        Assert.Equal(reply, (await service.AnswerAsync(org, visitor, null, request, "Shoes?", ct)).Value);
        Assert.Equal(1, await Used());
        Assert.Single(recommendations.Invocations);
        Assert.Empty(ai.Invocations);
    }

    [Fact]
    public async Task UnavailableRecommendationsRefundWithoutSavingOrUsingPolicy()
    {
        recommendations.Setup(r => r.TryAnswerAsync(org, "Shoes?", It.IsAny<IReadOnlyList<ChatTurn>>(),
            It.IsAny<CancellationToken>(), visitor.Origin)).ReturnsAsync(CatalogRecommendationService.Unavailable);
        var result = await service.AnswerAsync(org, visitor, null, Guid.NewGuid(), "Shoes?", ct);
        Assert.Equal(CatalogRecommendationService.Unavailable, result.Error);
        Assert.Equal(0, await Used());
        Assert.DoesNotContain(store.Invocations, i => i.Method.Name == "AppendAsync");
        Assert.Empty(ai.Invocations);
    }

    [Fact]
    public async Task MissingConversationNeverChargesOrCallsAi()
    {
        Assert.True((await service.AnswerAsync(org, visitor, Guid.NewGuid(), Guid.NewGuid(), "Hi", ct)).IsFailure);
        Assert.Empty(ai.Invocations);
        Assert.Equal(0, await Used());
    }

    [Fact]
    public async Task NewChatHasEmptyContextAndFailureRefundsWithoutPersistence()
    {
        ai.Setup(a => a.AnswerAsync(org, "Hi", It.IsAny<CancellationToken>(), It.Is<IReadOnlyList<ChatTurn>>(x => x.Count == 0)))
            .ThrowsAsync(new HttpRequestException());
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.AnswerAsync(org, visitor, null, Guid.NewGuid(), "Hi", ct));
        Assert.Equal(0, await Used());
        Assert.DoesNotContain(store.Invocations, i => i.Method.Name == "AppendAsync");
        store.Verify(s => s.ReleaseAsync(visitor), Times.Once);
    }
}
