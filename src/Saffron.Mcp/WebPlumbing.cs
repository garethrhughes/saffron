using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace Saffron.Mcp;

/// <summary>
/// What a web server is reached with (feature 0042). The app has <see cref="OfSystem"/> and no other: the rest is for tests, which have no network and a
/// certificate of their own.
/// </summary>
/// <param name="LookUp">A name's addresses.</param>
/// <param name="Dial">A connection to one of them.</param>
/// <param name="ProxyFor">The proxy the user's settings have for an address, and what it is told of the user; null for none.</param>
/// <param name="Roots">Trusted in place of the system's; null for the system's own rules.</param>
internal sealed record WebPlumbing(
    Func<string, CancellationToken, Task<IPAddress[]>> LookUp, Func<IPEndPoint, CancellationToken, Task<Stream>> Dial, Func<Uri, (Uri Proxy, ICredentials? Credentials)?> ProxyFor, X509Certificate2Collection? Roots)
{
    public static WebPlumbing OfSystem { get; } = new(Dns.GetHostAddressesAsync, DialAsync, ProxyOfSystem, Roots: null);

    private static async Task<Stream> DialAsync(IPEndPoint place, CancellationToken cancellationToken)
    {
        Socket socket = new(place.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(place, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static (Uri Proxy, ICredentials? Credentials)? ProxyOfSystem(Uri site)
    {
        IWebProxy proxy = HttpClient.DefaultProxy;
        return !proxy.IsBypassed(site) && proxy.GetProxy(site) is Uri way && way != site ? (way, proxy.Credentials) : null;
    }
}
