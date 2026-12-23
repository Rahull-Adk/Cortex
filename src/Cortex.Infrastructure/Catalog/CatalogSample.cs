using System.Text.Json;
using System.Text.RegularExpressions;
using Cortex.Application.Catalog.Contracts;

namespace Cortex.Infrastructure.Catalog;

internal static partial class CatalogSample
{
    [GeneratedRegex("auth|token|secret|pass(word)?|key|credential|cookie|session|email|phone|address|signature",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Sensitive();

    // Show the response shape, never arbitrary merchant text, headers or a full feed.
    public static CatalogConnectionTest Create(JsonElement root, string? credential)
    {
        var paths = new List<string>();
        var truncated = false;
        var budget = 80;

        object? Sample(JsonElement element, string path, int depth)
        {
            if (budget-- <= 0 || depth > 8 || path.Length > 256)
            {
                truncated = true;
                return null;
            }
            if (path.Length > 0) paths.Add(path);
            switch (element.ValueKind)
            {
                case JsonValueKind.Array:
                    if (element.GetArrayLength() > 1) truncated = true;
                    return element.GetArrayLength() == 0 ? Array.Empty<object>() :
                        new[] { Sample(element[0], path + "[0]", depth + 1) };
                case JsonValueKind.Object:
                    var result = new Dictionary<string, object?>();
                    foreach (var property in element.EnumerateObject())
                    {
                        if (budget <= 0) { truncated = true; break; }
                        var key = property.Name;
                        if (key.Length is < 1 or > 64 || Sensitive().IsMatch(key) ||
                            credential != null && key.Contains(credential, StringComparison.Ordinal) ||
                            !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
                        {
                            truncated = true;
                            continue;
                        }
                        result[key] = Sample(property.Value, path.Length == 0 ? key : path + "." + key, depth + 1);
                    }
                    return result;
                case JsonValueKind.String: return "[string]";
                case JsonValueKind.Number: return 0;
                case JsonValueKind.True or JsonValueKind.False: return false;
                default: return null;
            }
        }

        var sample = Sample(root, "", 0);
        return new(JsonSerializer.SerializeToElement(sample), paths, truncated);
    }

    public static bool ContainsCredential(JsonElement value, string secret)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                    if (ContainsCredential(property.Value, secret)) return true;
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                    if (ContainsCredential(item, secret)) return true;
                break;
            case JsonValueKind.String:
                return value.GetString()!.Contains(secret, StringComparison.Ordinal);
            case JsonValueKind.Number:
                return value.GetRawText() == secret;
        }
        return false;
    }
}
