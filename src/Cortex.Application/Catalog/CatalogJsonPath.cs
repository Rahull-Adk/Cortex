using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cortex.Application.Catalog;

public static partial class CatalogJsonPath
{
    [GeneratedRegex(@"\A(?:[A-Za-z0-9_-]+(?:\[[0-9]{1,5}\])*|\[[0-9]{1,5}\])(?:\.[A-Za-z0-9_-]+(?:\[[0-9]{1,5}\])*)*\z",
        RegexOptions.NonBacktracking)]
    private static partial Regex Syntax();

    public static bool IsValid(string? path) =>
        path is { Length: > 0 and <= 256 } && Syntax().IsMatch(path);

    // Missing fields, out-of-bounds indices and incompatible intermediate types all resolve to Undefined.
    public static JsonElement Read(JsonElement root, string? path)
    {
        if (string.IsNullOrEmpty(path)) return default;

        var current = root;
        var remaining = path.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (remaining[0] == '[')
            {
                var close = remaining.IndexOf(']');
                if (current.ValueKind != JsonValueKind.Array || close < 2 ||
                    !int.TryParse(remaining[1..close], out var index) || index < 0 || index >= current.GetArrayLength())
                    return default;
                current = current[index];
                remaining = remaining[(close + 1)..];
            }
            else
            {
                var end = remaining.IndexOfAny('.', '[');
                if (end < 0) end = remaining.Length;
                if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(remaining[..end], out current))
                    return default;
                remaining = remaining[end..];
            }
            if (!remaining.IsEmpty && remaining[0] == '.') remaining = remaining[1..];
        }
        return current;
    }
}
