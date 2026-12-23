using System.Net;
using System.Net.Sockets;
using Cortex.Application.Catalog;

namespace Cortex.Infrastructure.Catalog;

public static class MerchantTransport
{
    public static SocketsHttpHandler Create(CatalogOptions options) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ActivityHeadersPropagator = null,
        AutomaticDecompression = DecompressionMethods.None,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        MaxConnectionsPerServer = 8,
        MaxResponseHeadersLength = 32,
        ConnectCallback = (context, ct) => ConnectAsync(context.DnsEndPoint, options.DevelopmentSimulator, ct)
    };

    private static async ValueTask<Stream> ConnectAsync(DnsEndPoint endpoint, bool simulator, CancellationToken ct)
    {
        IPAddress[] addresses;
        if (simulator && endpoint.Host == "localhost" && endpoint.Port == 7249)
            addresses = [IPAddress.Loopback];
        else
        {
            addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct);
            if (addresses.Length == 0 || !addresses.All(MerchantEndpoint.IsPublic))
                throw new HttpRequestException("Merchant destination is not public.");
        }

        // Connect to the vetted addresses directly. TLS still verifies the original merchant hostname.
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
