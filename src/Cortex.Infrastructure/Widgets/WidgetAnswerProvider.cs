using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cortex.Application.Interfaces;

namespace Cortex.Infrastructure.Widgets;

internal sealed class WidgetAnswerProvider(HttpClient client) : IWidgetAnswerProvider
{
    public async Task<string> AnswerAsync(Guid organizationId, string question, CancellationToken ct, IReadOnlyList<ChatTurn>? history = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "policy/stream")
        {
            Content = JsonContent.Create(new { organizationId, question, history = history ?? [] })
        };
        request.Headers.Add("X-Tenant-Id", organizationId.ToString());
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        var answer = new StringBuilder();
        string? eventName = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("event:")) eventName = line[6..].Trim();
            else if (line.StartsWith("data:") && eventName == "token")
            {
                using var token = JsonDocument.Parse(line[5..]);
                answer.Append(token.RootElement.GetProperty("text").GetString());
            }
            else if (line.Length == 0)
            {
                if (eventName == "done")
                {
                    // The AI service decides whether to answer or decline. Strip display
                    // markers only after assembling all tokens, including split citations.
                    var text = Regex.Replace(answer.ToString(), @"[ \t]*\[\d+(?:,\s*\d+)*\]", "").Trim();
                    if (text.Length > 0) return text;
                    break;
                }
                if (eventName == "error") break;
                eventName = null;
            }
        }
        throw new HttpRequestException("The answer service did not complete the answer.");
    }
}
