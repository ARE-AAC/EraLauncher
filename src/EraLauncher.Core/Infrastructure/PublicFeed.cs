using System.Net;
using System.Net.Sockets;

namespace EraLauncher.Core.Infrastructure;

// Custom subscriptions are untrusted. Validate the very addresses passed to the socket.
internal static class PublicFeed
{
    internal static bool Allowed(Uri uri)
    {
        if (uri.Scheme != "https" || uri.UserInfo.Length > 0 || !uri.IsDefaultPort || uri.IsLoopback) return false;
        var host = uri.IdnHost.TrimEnd('.');
        if (IPAddress.TryParse(host, out var address)) return PublicAddress(address);
        return uri.HostNameType == UriHostNameType.Dns && host.Contains('.') &&
            !host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) &&
            !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool PublicAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length == 16)
        {
            return (b[0] & 0xe0) == 0x20 && ip.ScopeId == 0 &&
                !(b[0] == 0x20 && (b[1] == 2 || b[1] == 1 && (b[2] <= 1 || b[2] == 13 && b[3] == 184))) &&
                !(b[0] == 0x3f && (b[1] & 0xf0) == 0xf0);
        }
        return b[0] is not (0 or 10 or 127 or >= 224)
            && !(b[0] == 100 && b[1] is >= 64 and <= 127)
            && !(b[0] == 169 && b[1] == 254)
            && !(b[0] == 172 && b[1] is >= 16 and <= 31)
            && !(b[0] == 192 && (b[1] is 0 or 168 || b[1] == 88 && b[2] == 99))
            && !(b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100))
            && !(b[0] == 203 && b[1] == 0 && b[2] == 113);
    }

    internal static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var endpoint = context.DnsEndPoint;
        if (endpoint.Port != 443 || context.InitialRequestMessage.RequestUri is not { } uri ||
            !Allowed(uri) || !HttpClient.DefaultProxy.IsBypassed(uri) && HttpClient.DefaultProxy.GetProxy(uri) is { } proxy && proxy != uri)
            throw new HttpRequestException("Custom RSS requires a direct public connection.");
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct);
        if (addresses.Length == 0 || !addresses.All(PublicAddress))
            throw new HttpRequestException("Non-public RSS endpoint.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }
}
