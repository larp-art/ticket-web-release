using System.Net;
using System.Net.Sockets;
using LarpArt.Localization;

namespace LarpArt.Api.Services;

// Aufrufe an Adressen, die Nutzer oder fremde Instanzen vorgeben (Location-Austausch): nur https und nur öffentliche
// Ziele, sonst ließe sich der Server auf interne Dienste richten (SSRF). Geprüft wird beim Verbindungsaufbau auf die
// tatsächlich aufgelöste Adresse (auch gegen DNS-Rebinding); Weiterleitungen folgt der Client nicht.
public static class OutboundUrl
{
    public const string ClientName = "outbound";
    public const int MaxResponseBytes = 25 * 1024 * 1024;

    public static Uri? Parse(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0
            ? uri : null;

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)   // Carrier-Grade-NAT
                || (b[0] == 169 && b[1] == 254)                 // Link-Local, Cloud-Metadaten
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 198 && b[1] >= 18 && b[1] <= 19));
        }
        var first = address.GetAddressBytes()[0];
        return !(IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6None) || address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal || address.IsIPv6Multicast || (first & 0xFE) == 0xFC);   // fc00::/7 Unique Local
    }

    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct);
        if (addresses.Length == 0 || !addresses.All(IsPublic))
            throw new HttpRequestException(L.T("auth.outbound.notPublic", ("host", host)));

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
