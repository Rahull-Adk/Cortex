using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cortex.Application.Interfaces;

namespace Cortex.Infrastructure.Widgets;

internal sealed class WidgetAnswerProvider(HttpClient client) : IWidgetAnswerProvider
{
    public async Task<string> AnswerAsync(Guid organizationId, string question, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync("policy/stream", new { organizationId, question }, ct);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        var sources = new HashSet<int>();
        var answer = new StringBuilder();
        string? eventName = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("event:")) eventName = line[6..].Trim();
            else if (line.StartsWith("data:") && eventName == "sources")
            {
                using var payload = JsonDocument.Parse(line[5..]);
                foreach (var source in payload.RootElement.EnumerateArray())
                    sources.Add(source.GetProperty("n").GetInt32());
            }
            else if (line.StartsWith("data:") && eventName == "token")
            {
                using var token = JsonDocument.Parse(line[5..]);
                answer.Append(token.RootElement.GetProperty("text").GetString());
            }
            else if (line.Length == 0)
            {
                if (eventName == "done" && answer.Length > 0)
                {
                    var text = answer.ToString();
                    var citations = Regex.Matches(text, @"\[(\d+)\]");
                    if (citations.Count > 0 && citations.All(citation =>
                        int.TryParse(citation.Groups[1].Value, out var number) && sources.Contains(number)))
                        return text;

                    return "I couldn't find an answer to that question in this business's documents.";
                }
                if (eventName == "error") break;
                eventName = null;
            }
        }
        throw new HttpRequestException("The answer service did not complete the answer.");
    }
}
