using System.Text.Json;
using Cortex.Application.Interfaces;

namespace Cortex.Infrastructure.Repositories;

// Keep the exact offers shown with their message, even if the merchant changes the catalog.
// Existing text rows remain readable. Escape plain answers beginning with the reserved marker.
internal static class StoredWidgetAnswer
{
    private const string Prefix = "\u001eCortex:1:";

    public static string Write(WidgetAnswer answer) =>
        answer.Recommendations is null && !answer.Text.StartsWith(Prefix, StringComparison.Ordinal)
            ? answer.Text
            : Prefix + JsonSerializer.Serialize(answer);

    public static WidgetAnswer Read(string content)
    {
        if (content.StartsWith(Prefix, StringComparison.Ordinal))
        {
            try
            {
                if (JsonSerializer.Deserialize<WidgetAnswer>(content.AsSpan(Prefix.Length)) is { Text: not null } answer)
                    return answer;
            }
            catch (JsonException) { /* A legacy text message can contain the marker. */ }
        }
        return new(content);
    }
}
