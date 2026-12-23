using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Cortex.Application.Catalog;

public static partial class MerchantEndpoint
{
    public const string SimulatorOrigin = "https://localhost:7249";

    // Only globally routable unicast destinations are eligible. Check again after DNS resolution.
    private static readonly IPNetwork[] ReservedV4 =
    [
        IPNetwork.Parse("0.0.0.0/8"), IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"), IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"), IPNetwork.Parse("192.0.2.0/24"), IPNetwork.Parse("192.88.99.0/24"),
        IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("198.18.0.0/15"), IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"), IPNetwork.Parse("224.0.0.0/3"), IPNetwork.Parse("168.63.129.16/32")
    ];
    private static readonly IPNetwork UnicastV6 = IPNetwork.Parse("2000::/3");
    private static readonly IPNetwork[] ReservedV6 =
    [
        IPNetwork.Parse("2001::/23"), IPNetwork.Parse("2001:db8::/32"), IPNetwork.Parse("2002::/16"),
        IPNetwork.Parse("3fff::/20")
    ];

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetwork
            ? !ReservedV4.Any(network => network.Contains(address))
            : address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId == 0 &&
                UnicastV6.Contains(address) && !ReservedV6.Any(network => network.Contains(address));
    }

    public static bool TryOrigin(string? value, bool simulator, out string origin)
    {
        origin = "";
        if (value is not { Length: > 0 and <= 512 } || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) ||
            value.IndexOfAny(['\\', '@', '?', '#', '%']) >= 0 ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Port == 0 || uri.AbsolutePath != "/" || value.AsSpan(8).TrimEnd('/').Contains('/'))
            return false;

        if (simulator && value.TrimEnd('/') == SimulatorOrigin)
        {
            origin = SimulatorOrigin;
            return true;
        }

        var host = uri.IdnHost.ToLowerInvariant();
        if (IPAddress.TryParse(host, out var ip))
        {
            if (!IsPublic(ip)) return false;
        }
        else if (uri.HostNameType != UriHostNameType.Dns || !host.Contains('.') ||
                 host.EndsWith('.') || host.EndsWith(".localhost") || host.EndsWith(".local") ||
                 host.EndsWith(".internal") || host == "metadata.google" || host == "instance-data.ec2.internal")
            return false;

        origin = new UriBuilder(uri) { Host = host }.Uri.GetLeftPart(UriPartial.Authority);
        return true;
    }

    public static bool ValidPath(string? path, bool detail = false)
    {
        if (path is not { Length: > 0 and <= 1024 } || !path.StartsWith('/') || path.Contains("//")) return false;
        if (detail)
        {
            var index = path.IndexOf("{id}", StringComparison.Ordinal);
            if (index < 0) return false;
            path = path.Remove(index, 4).Insert(index, "id");
        }
        return path.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '-' or '_' or '~') &&
            !path.Split('/').Any(segment => segment is "." or "..");
    }

    public static bool ValidHeader(string? name) =>
        name is { Length: > 0 and <= 64 } && name.All(char.IsAscii) && KeyHeader().IsMatch(name);

    [GeneratedRegex(@"\A(?:api-?key|x-(?:[a-z0-9]+-)*(?:key|token|apikey|auth|secret))\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex KeyHeader();

    public static bool ValidParameter(string? name) =>
        name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        (!ReservedParameter().IsMatch(name) || PaginationToken().IsMatch(name));

    [GeneratedRegex(@"\A(?:page|next|next[_-]?page|continuation|cursor)[_-]?token\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex PaginationToken();

    [GeneratedRegex("auth|api[_-]?key|secret|token|password|cookie|method|redirect|callback|^key$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ReservedParameter();
}
