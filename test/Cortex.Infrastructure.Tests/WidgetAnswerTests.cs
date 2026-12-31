using System.Net;
using System.Text.Json;
using Cortex.Application.Interfaces;
using Cortex.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cortex.Infrastructure.Tests;

public class WidgetAnswerTests
{
    [Theory]
    [InlineData("[]", "That question is outside the lecture's scope.", "That question is outside the lecture's scope.")]
    [InlineData("[]", "Hi! How can I help?", "Hi! How can I help?")]
    [InlineData("[{\"n\":1}]", "We open at noon.", "We open at noon.")]
    [InlineData("[{\"n\":1}]", "We open at noon [1].", "We open at noon.")]
    [InlineData("[{\"n\":1},{\"n\":2}]", "Adders and counters. [1][2]", "Adders and counters.")]
    [InlineData("[{\"n\":1},{\"n\":2}]", "Adders [1, 2] and counters [2].", "Adders and counters.")]
    public async Task DisplaysServiceReplyWithoutCitationMarkers(string sources, string answer, string expected)
    {
        var tokens = string.Concat(answer.Chunk(2).Select(chunk =>
            $"event: token\ndata: {JsonSerializer.Serialize(new { text = new string(chunk) })}\n\n"));
        var events = $"event: sources\ndata: {sources}\n\n{tokens}event: done\ndata: {{}}\n\n";
        Assert.Equal(expected, await ReadAnswerAsync(events));
    }

    [Theory]
    [InlineData("event: token\ndata: {\"text\":\"partial\"}\n\n")]
    [InlineData("event: error\ndata: {}\n\n")]
    [InlineData("event: token\ndata: {\"text\":\" [1]\"}\n\nevent: done\ndata: {}\n\n")]
    public async Task RejectsIncompleteOrEmptyReplies(string events)
    {
        await Assert.ThrowsAsync<HttpRequestException>(() => ReadAnswerAsync(events));
    }

    [Theory]
    [InlineData(null, "https://ai.example/")]
    [InlineData("http://127.0.0.1:8000/", "http://127.0.0.1:8000/")]
    public void PolicyEndpointCanFollowTheDocumentWorkerWithoutMovingCatalogClients(string? policyUrl, string expected)
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Widget:AiBaseUrl"] = "https://ai.example",
            ["Widget:PolicyBaseUrl"] = policyUrl
        }).Build());
        using var provider = services.BuildServiceProvider();
        var clients = provider.GetRequiredService<IHttpClientFactory>();
        Assert.Equal(new Uri(expected), clients.CreateClient(nameof(IWidgetAnswerProvider)).BaseAddress);
        Assert.Equal(new Uri("https://ai.example/"), clients.CreateClient("RecommendationClient").BaseAddress);
        Assert.Equal(new Uri("https://ai.example/"), clients.CreateClient("IWebsiteClient").BaseAddress);
    }

    [Fact]
    public async Task PostsOrderedHistorySeparateFromCurrentQuestion()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        var handler = new Capture();
        services.AddHttpClient(nameof(IWidgetAnswerProvider)).ConfigurePrimaryHttpMessageHandler(() => handler);
        using var provider = services.BuildServiceProvider();
        var org = Guid.NewGuid();
        await provider.GetRequiredService<IWidgetAnswerProvider>().AnswerAsync(org, "Digital?", default,
            [new("user", "Refunds?"), new("assistant", "30 days")]);
        var body = handler.Body;
        Assert.Equal(org, body.GetProperty("organizationId").GetGuid());
        Assert.Equal("Digital?", body.GetProperty("question").GetString());
        Assert.Equal("user", body.GetProperty("history")[0].GetProperty("role").GetString());
        Assert.Equal("30 days", body.GetProperty("history")[1].GetProperty("content").GetString());
    }

    private sealed class Capture : HttpMessageHandler
    {
        public JsonElement Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("event: token\ndata: {\"text\":\"Yes\"}\n\nevent: done\ndata: {}\n\n")
            };
        }
    }

    private static async Task<string> ReadAnswerAsync(string events)
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        services.AddHttpClient(nameof(IWidgetAnswerProvider))
            .ConfigurePrimaryHttpMessageHandler(() => new AnswerStream(events));
        using var provider = services.BuildServiceProvider();
        return await provider.GetRequiredService<IWidgetAnswerProvider>()
            .AnswerAsync(Guid.NewGuid(), "What are your hours?", default);
    }

    private sealed class AnswerStream(string events) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(events) });
    }
}
