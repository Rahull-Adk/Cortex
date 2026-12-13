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
    [InlineData("[]", "Neptune has strong gravity.", false)]
    [InlineData("[{\"n\":1}]", "Neptune has strong gravity.", false)]
    [InlineData("[{\"n\":1}]", "We open at noon [2].", false)]
    [InlineData("[{\"n\":1}]", "We open at noon [1].", true)]
    public async Task OnlyForwardsAnswersWithRetrievedCitations(string sources, string answer, bool supported)
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        var token = JsonSerializer.Serialize(new { text = answer });
        var events = $"event: sources\ndata: {sources}\n\nevent: token\ndata: {token}\n\nevent: done\ndata: {{}}\n\n";
        services.AddHttpClient(nameof(IWidgetAnswerProvider))
            .ConfigurePrimaryHttpMessageHandler(() => new AnswerStream(events));
        using var provider = services.BuildServiceProvider();
        var result = await provider.GetRequiredService<IWidgetAnswerProvider>()
            .AnswerAsync(Guid.NewGuid(), "What are your hours?", default);
        Assert.Equal(supported ? answer : "I couldn't find an answer to that question in this business's documents.", result);
    }

    private sealed class AnswerStream(string events) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(events) });
    }
}
