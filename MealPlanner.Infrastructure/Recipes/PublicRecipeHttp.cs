using System.Net;
using System.Net.Sockets;

namespace MealPlanner.Infrastructure.Recipes;

public static class PublicRecipeHttp
{
    private static readonly System.Net.IPNetwork[] Reserved = new[] {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12",
        "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15",
        "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4",
        "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20"
    }.Select(System.Net.IPNetwork.Parse).ToArray();
    private static readonly System.Net.IPNetwork GlobalV6 = System.Net.IPNetwork.Parse("2000::/3");

    internal static bool IsPublic(IPAddress address) =>
        (address.AddressFamily == AddressFamily.InterNetwork || GlobalV6.Contains(address)) &&
        !Reserved.Any(block => block.Contains(address));

    public static SocketsHttpHandler Handler() => new() {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = async (context, ct) => {
            var endpoint = context.DnsEndPoint;
            var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct);
            var allowed = addresses.Where(IsPublic).ToArray();
            if (endpoint.Port != 443 || allowed.Length == 0) throw new HttpRequestException("Recipe source needs a public HTTPS address.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, endpoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }
    };
}
