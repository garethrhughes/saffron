using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Saffron.Core.Commands.Registry;

/// <summary>How the proxy reaches the internet: resolving a name and opening a TCP connection to one address. Swapped in tests.</summary>
public interface IRegistryNetwork
{
    /// <summary>Every address <paramref name="host"/> resolves to now; none when it does not resolve.</summary>
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);

    /// <summary>This computer's own addresses, each with the network it is directly on.</summary>
    IReadOnlyList<IPNetwork> OwnNetworks();

    /// <summary>A connected TCP socket to <paramref name="address"/> on <paramref name="port"/>; throws <see cref="SocketException"/> when it cannot connect.</summary>
    Task<Socket> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken);
}

/// <summary>The system's resolver and plain sockets: no HTTP client, no proxy of its own, no name looked up twice.</summary>
public sealed class SystemRegistryNetwork : IRegistryNetwork
{
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
        await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);

    public IReadOnlyList<IPNetwork> OwnNetworks() =>
        [
            .. NetworkInterface.GetAllNetworkInterfaces().SelectMany(card => card.GetIPProperties().UnicastAddresses).Select(own => NetworkOf(own.Address, own.PrefixLength)),
        ];

    /// <summary>A tunnel's address can say that everything is on its network: then it is the address alone.</summary>
    private static IPNetwork NetworkOf(IPAddress address, int prefix)
    {
        byte[] bytes = address.GetAddressBytes();
        int whole = bytes.Length * 8;
        int kept = prefix <= 0 || prefix > whole ? whole : prefix;
        for (int bit = kept; bit < whole; bit++)
        {
            bytes[bit / 8] &= (byte)~(0x80 >> (bit % 8));
        }

        return new IPNetwork(new IPAddress(bytes), kept);
    }

    public async Task<Socket> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        Socket socket = new(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

/// <summary>
/// Feature 0025, AC-5: per run, at most <paramref name="MostConnections"/> connections at once (tunnels and requests still being
/// read); <paramref name="ConnectTimeout"/> from a connection's arrival to its tunnel (the head, the name, the connect); a tunnel
/// with no bytes either way for <paramref name="IdleTimeout"/> is closed.
/// </summary>
public sealed record RegistryLimits(int MostConnections, TimeSpan ConnectTimeout, TimeSpan IdleTimeout)
{
    /// <summary>
    /// Feature 0056, AC-20a: how much a run that the approving agent allowed may send to each named site. TLS and the requests' headers count, what comes back doesn't.
    /// </summary>
    public const long MostSentToNamedSite = 1024 * 1024;

    public static RegistryLimits Default { get; } = new(64, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
}

/// <summary>Feature 0056, AC-20a: how many bytes went from the sandbox to one named site, all its connections together. <paramref name="Capped"/>: more were to go, and didn't.</summary>
public sealed record SiteSent(string Site, long Bytes, bool Capped);

/// <summary>
/// What one run's proxy did (AC-10, AC-11). <see cref="Reached"/> and <see cref="Refused"/> name each host once, in the order
/// first seen, for the user's row only (never logged); the counts are what the log keeps.
/// </summary>
/// <param name="Opened">Tunnels opened.</param>
/// <param name="RefusedCount">Requests refused: by method, port, host, address, size or the connection limit.</param>
/// <param name="Failed">Requests that could not be served: no answer for the name, no connection, a timeout.</param>
public sealed record RegistryTally(IReadOnlyList<string> Reached, IReadOnlyList<string> Refused, int Opened, int RefusedCount, int Failed, long BytesOut, long BytesIn)
{
    /// <summary>
    /// Feature 0056, AC-20a: what was sent from the sandbox to each site the command named, in the order they were named, one nothing was sent to included. A named site that is
    /// also on the user's list isn't here. Apart from <see cref="Reached"/>, which holds none of them.
    /// </summary>
    public IReadOnlyList<SiteSent> Named { get; init; } = [];

    public static RegistryTally None { get; } = new([], [], 0, 0, 0, 0, 0);

    /// <summary>What several runs did together; null when none had a proxy.</summary>
    public static RegistryTally? Joined(IReadOnlyList<RegistryTally> each)
    {
        ArgumentNullException.ThrowIfNull(each);
        return each.Count == 0 ? null : new(
            [.. each.SelectMany(one => one.Reached).Distinct(StringComparer.Ordinal)], [.. each.SelectMany(one => one.Refused).Distinct(StringComparer.Ordinal)],
            each.Sum(one => one.Opened), each.Sum(one => one.RefusedCount), each.Sum(one => one.Failed), each.Sum(one => one.BytesOut), each.Sum(one => one.BytesIn))
        {
            Named = [.. each.SelectMany(one => one.Named).GroupBy(sent => sent.Site, StringComparer.Ordinal).Select(site => new SiteSent(site.Key, site.Sum(sent => sent.Bytes), site.Any(sent => sent.Capped)))],
        };
    }
}

/// <summary>
/// Feature 0025 (ADR 0068, points 5 and 6): the proxy of one command run. It listens on a Unix socket Saffron makes for the run,
/// mode 0600, which the sandbox binds in; nothing listens on TCP. It accepts only <c>CONNECT host:443 HTTP/1.1</c> to a host on
/// the user's list (<see cref="RegistryRequest"/>), resolves the name itself, refuses if any address is not public
/// (<see cref="RegistryAddresses"/>), connects to a checked address, never by name again, answers 200 and copies bytes both
/// ways without looking at them: there is no TLS interception. Either side's end, the idle timeout or the end of the run
/// closes a tunnel. Logs counts only, never a host.
/// </summary>
public sealed partial class RegistryProxy : IAsyncDisposable
{
    private const int HttpsPort = 443;
    private const int CopyBuffer = 16 * 1024;

    /// <summary>How many distinct hosts each list keeps for the row; past this they are not named.</summary>
    private const int MostNamed = 4096;

    private static readonly UnixFileMode SocketMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly Socket _listener;
    private readonly RegistryList _list;
    private readonly IRegistryNetwork _network;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly RegistryLimits _limits;

    /// <summary>
    /// Feature 0046, AC-6a: the hosts of a command the checker let through, reached beside the user's list by this one run. Its addresses are then held to more:
    /// none may be this computer's or on a network it is directly on. The names are only in <see cref="RegistryTally.Named"/>, never among those reached or refused.
    /// </summary>
    private readonly RegistryList _named;

    /// <summary>Feature 0056, AC-20a: how much each named site may be sent; null for no limit.</summary>
    private readonly long? _mostSentToNamed;

    /// <summary>Under the lock: what each named site that isn't on the user's list has been sent; those alone are held to the limit.</summary>
    private readonly Dictionary<string, SiteSent> _sent;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private readonly HashSet<Task> _connections = [];
    private readonly List<string> _reached = [];
    private readonly List<string> _refused = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _accepting = Task.CompletedTask;
    private Task? _closing;
    private int _open;
    private int _opened;
    private int _refusedCount;
    private int _failed;
    private long _bytesOut;
    private long _bytesIn;

    private RegistryProxy(Socket listener, string socketPath, RegistryList list, IRegistryNetwork network, TimeProvider time, ILogger logger, RegistryLimits limits, RegistryList named, long? mostSentToNamed)
    {
        _listener = listener;
        SocketPath = socketPath;
        _list = list;
        _network = network;
        _time = time;
        _logger = logger;
        _limits = limits;
        _named = named;
        _mostSentToNamed = mostSentToNamed;
        _sent = named.Entries.Where(host => !list.Allows(host)).ToDictionary(host => host, host => new SiteSent(host, 0, Capped: false), StringComparer.Ordinal);
    }

    /// <summary>The run's socket on the host. Not secret; never logged.</summary>
    public string SocketPath { get; }

    /// <summary>
    /// Binds <paramref name="socketPath"/> (in a 0700 folder of Saffron's), narrows it to 0600 and starts accepting. Throws
    /// <see cref="SocketException"/> when it cannot be bound.
    /// </summary>
    public static RegistryProxy Listen(string socketPath, RegistryList list, IRegistryNetwork network, TimeProvider time, ILogger logger, RegistryLimits? limits = null, IReadOnlyList<string>? namedHosts = null, long? mostSentToNamed = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(socketPath);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        RegistryLimits chosen = limits ?? RegistryLimits.Default;
        Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            listener.Bind(new UnixDomainSocketEndPoint(socketPath));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(socketPath, SocketMode);
            }

            listener.Listen(chosen.MostConnections);
        }
        catch
        {
            listener.Dispose();
            throw;
        }

        RegistryProxy proxy = new(listener, socketPath, list, network, time, logger, chosen, new RegistryList((namedHosts ?? []).Where(host => !host.StartsWith('*'))), mostSentToNamed);
        proxy._accepting = proxy.AcceptAsync();
        return proxy;
    }

    /// <summary>What the proxy has done so far: the hosts reached and refused, and the counts.</summary>
    public RegistryTally Tally()
    {
        lock (_gate)
        {
            return new RegistryTally([.. _reached], [.. _refused], _opened, _refusedCount, _failed, Interlocked.Read(ref _bytesOut), Interlocked.Read(ref _bytesIn))
            {
                Named = [.. _named.Entries.Where(_sent.ContainsKey).Select(host => _sent[host])],
            };
        }
    }

    /// <summary>For tests: completes once at most <paramref name="count"/> connections are open, on the proxy's own signal.</summary>
    internal async Task ConnectionsAtMostAsync(int count, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                if (_open <= count)
                {
                    return;
                }

                changed = _changed.Task;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The end of the run (AC-5): no new connection, every tunnel and request closed, the socket removed, the counts logged.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _closing ??= CloseAsync();
            return new ValueTask(_closing);
        }
    }

    private async Task CloseAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        _listener.Dispose();
        await _accepting.ConfigureAwait(false);
        Task[] open;
        lock (_gate)
        {
            open = [.. _connections];
        }

        await Task.WhenAll(open).ConfigureAwait(false);
        try
        {
            File.Delete(SocketPath);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Left in Saffron's own 0700 folder; nothing listens on it.
        }

        RegistryTally tally = Tally();
        Closed(_logger, tally.Opened, tally.RefusedCount, tally.Failed, tally.BytesOut, tally.BytesIn);
        _stopping.Dispose();
    }

    private async Task AcceptAsync()
    {
        CancellationToken stop = _stopping.Token;
        while (!stop.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptAsync(stop).ConfigureAwait(false);
            }
            catch (Exception ended) when (ended is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            Task served = ServeAsync(client, stop);
            lock (_gate)
            {
                _connections.Add(served);
            }

            _ = served.ContinueWith(
                done =>
                {
                    lock (_gate)
                    {
                        _connections.Remove(done);
                    }
                },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private async Task ServeAsync(Socket client, CancellationToken stop)
    {
        using (client)
        {
            if (!Entered())
            {
                Count(ref _refusedCount);
                await ReplyAsync(client, 503).ConfigureAwait(false);
                return;
            }

            try
            {
                (Socket? upstream, string? host, ReadOnlyMemory<byte> early) = await OpenAsync(client, stop).ConfigureAwait(false);
                if (upstream is null)
                {
                    return;
                }

                using (upstream)
                {
                    await TunnelAsync(client, upstream, host!, early, stop).ConfigureAwait(false);
                }
            }
            catch (Exception ended) when (ended is OperationCanceledException or SocketException or IOException or ObjectDisposedException)
            {
                // The run ended, or either side went away: the connection closes.
            }
#pragma warning disable CA1031 // Infosec L-5: whatever the resolver or the upstream throws, the connection is counted as failed and closes, so the run's close always completes.
            catch (Exception)
            {
                Count(ref _failed);
            }
#pragma warning restore CA1031
            finally
            {
                Left();
            }
        }
    }

    /// <summary>
    /// Reads and checks the request, resolves and checks the name, connects; answers every refusal itself. The upstream socket,
    /// the host and the bytes that came after the head; no socket when it answered with a refusal or the run ended.
    /// </summary>
    private async Task<(Socket? Upstream, string? Host, ReadOnlyMemory<byte> Early)> OpenAsync(Socket client, CancellationToken stop)
    {
        using CancellationTokenSource deadline = new(_limits.ConnectTimeout, _time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(stop, deadline.Token);
        bool headRead = false;
        try
        {
            byte[] buffer = new byte[RegistryRequest.MostHeadBytes];
            int filled = 0;
            int searched = 0;
            int head;
            while ((head = RegistryRequest.HeadLength(buffer.AsSpan(0, filled), searched)) < 0)
            {
                searched = filled;
                if (filled == buffer.Length)
                {
                    return await RefusedAsync(client, 431, shown: null).ConfigureAwait(false);
                }

                int read = await client.ReceiveAsync(buffer.AsMemory(filled), either.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    return (null, null, default);
                }

                filled += read;
            }

            headRead = true;
            RegistryRequest request = RegistryRequest.Parse(buffer.AsSpan(0, head), host => _list.Allows(host) || _named.Allows(host));
            if (request.Status != RegistryRequest.Accepted || request.Host is not string host)
            {
                return await RefusedAsync(client, request.Status, request.Status == 403 ? request.Shown : null).ConfigureAwait(false);
            }

            if (IsCapped(host))
            {
                // Not named as refused: it is told as a site past its limit.
                return await RefusedAsync(client, 403, shown: null).ConfigureAwait(false);
            }

            IReadOnlyList<IPAddress> addresses;
            try
            {
                // Infosec L-2: as a full name, so the resolver never tries it under a search domain.
                addresses = await _network.ResolveAsync(IPAddress.TryParse(host, out _) ? host : host + ".", either.Token).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                addresses = [];
            }

            if (addresses.Count == 0)
            {
                return await FailedAsync(client, 502).ConfigureAwait(false);
            }

            // AC-4: any address that is not public refuses the name, whichever would have been tried first.
            if (!addresses.All(RegistryAddresses.IsReachable) || IsNearby(addresses))
            {
                return await RefusedAsync(client, 403, IsKept(host) ? host : null).ConfigureAwait(false);
            }

            foreach (IPAddress address in addresses)
            {
                try
                {
                    Socket upstream = await _network.ConnectAsync(address, HttpsPort, either.Token).ConfigureAwait(false);
                    return (upstream, host, buffer.AsMemory(head, filled - head));
                }
                catch (SocketException)
                {
                    // The next checked address.
                }
            }

            return await FailedAsync(client, 502).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            // AC-5: 30 seconds from the connection's arrival to its tunnel: a head that never came, or a name or connect that took too long.
            return await FailedAsync(client, headRead ? 504 : 408).ConfigureAwait(false);
        }
    }

    /// <summary>Only a run with hosts of a command's own is held to this; networks that can't be read count as all of them.</summary>
    private bool IsNearby(IReadOnlyList<IPAddress> addresses)
    {
        if (_named.Entries.Count == 0)
        {
            return false;
        }

        try
        {
            return RegistryAddresses.AnyOn(_network.OwnNetworks(), addresses);
        }
        catch (NetworkInformationException)
        {
            return true;
        }
    }

    /// <summary>Whether <paramref name="host"/> may be in the tally: one only the command named is not.</summary>
    private bool IsKept(string host) => _list.Allows(host) || !_named.Allows(host);

    private async Task<(Socket?, string?, ReadOnlyMemory<byte>)> FailedAsync(Socket client, int status)
    {
        Count(ref _failed);
        await ReplyAsync(client, status).ConfigureAwait(false);
        return (null, null, default);
    }

    private async Task<(Socket?, string?, ReadOnlyMemory<byte>)> RefusedAsync(Socket client, int status, string? shown)
    {
        lock (_gate)
        {
            _refusedCount++;
            if (shown is not null)
            {
                Name(_refused, shown);
            }
        }

        await ReplyAsync(client, status).ConfigureAwait(false);
        return (null, null, default);
    }

    /// <summary>Answers 200, sends what came after the head, and copies bytes both ways until either side ends, the tunnel idles or the run ends.</summary>
    private async Task TunnelAsync(Socket client, Socket upstream, string host, ReadOnlyMemory<byte> early, CancellationToken stop)
    {
        using CancellationTokenSource tunnel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using ITimer idle = _time.CreateTimer(static state => Cancel((CancellationTokenSource)state!), tunnel, _limits.IdleTimeout, Timeout.InfiniteTimeSpan);
        lock (_gate)
        {
            _opened++;
            if (IsKept(host))
            {
                Name(_reached, host);
            }
        }

        await client.SendAsync(Established, tunnel.Token).ConfigureAwait(false);
        if (!early.IsEmpty)
        {
            if (!MaySend(host, early.Length))
            {
                return;
            }

            await upstream.SendAsync(early, tunnel.Token).ConfigureAwait(false);
            Interlocked.Add(ref _bytesOut, early.Length);
        }

        // Review round 1, item 3: one side's end is passed on as a half-close and the other way keeps flowing; the tunnel ends
        // when both ways have ended, when a copy fails (which closes both), when it idles, or when the run ends.
        Task up = CopyAsync(client, upstream, idle, outwardTo: host, tunnel.Token);
        Task down = CopyAsync(upstream, client, idle, outwardTo: null, tunnel.Token);
        Task first = await Task.WhenAny(up, down).ConfigureAwait(false);
        if (!first.IsCompletedSuccessfully)
        {
            Cancel(tunnel);
        }

        try
        {
            await Task.WhenAll(up, down).ConfigureAwait(false);
        }
        catch (Exception ended) when (ended is OperationCanceledException or SocketException or IOException or ObjectDisposedException)
        {
            // A side failed, the tunnel idled or the run ended: both close.
        }
    }

    /// <summary>Copies until <paramref name="from"/> ends, then shuts <paramref name="to"/>'s sending side; every chunk restarts the idle timer.</summary>
    /// <param name="outwardTo">The site the bytes are for; null for those that come back.</param>
    /// <exception cref="IOException">The site has had its limit: nothing of the chunk is sent, and the tunnel closes.</exception>
    private async Task CopyAsync(Socket from, Socket to, ITimer idle, string? outwardTo, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[CopyBuffer];
        while (true)
        {
            int read = await from.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                try
                {
                    to.Shutdown(SocketShutdown.Send);
                }
                catch (SocketException)
                {
                    // The other side has gone already.
                }

                return;
            }

            if (outwardTo is not null && !MaySend(outwardTo, read))
            {
                throw new IOException("A named site has had its limit.");
            }

            idle.Change(_limits.IdleTimeout, Timeout.InfiniteTimeSpan);
            await to.SendAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref outwardTo is not null ? ref _bytesOut : ref _bytesIn, read);
        }
    }

    /// <summary>
    /// Feature 0056, AC-20a: counts <paramref name="bytes"/> as sent to <paramref name="host"/>, before they are, so that connections side by side can't go past the limit
    /// together; false when they would, and from then on. Always true for a host that is on the user's list.
    /// </summary>
    private bool MaySend(string host, int bytes)
    {
        lock (_gate)
        {
            if (!_sent.TryGetValue(host, out SiteSent? site))
            {
                return true;
            }

            bool fits = !site.Capped && !(site.Bytes + bytes > _mostSentToNamed);
            _sent[host] = fits ? site with { Bytes = site.Bytes + bytes } : site with { Capped = true };
            return fits;
        }
    }

    private bool IsCapped(string host)
    {
        lock (_gate)
        {
            return _sent.TryGetValue(host, out SiteSent? site) && site.Capped;
        }
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The tunnel has closed already.
        }
    }

    private static readonly byte[] Established = "HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray();

    /// <summary>A refusal's whole reply: its status line, no body, and the connection closes.</summary>
    private static async Task ReplyAsync(Socket client, int status)
    {
        string reason = status switch
        {
            400 => "400 Bad Request",
            403 => "403 Forbidden",
            405 => "405 Method Not Allowed",
            408 => "408 Request Timeout",
            431 => "431 Request Header Fields Too Large",
            502 => "502 Bad Gateway",
            503 => "503 Service Unavailable",
            504 => "504 Gateway Timeout",
            _ => "500 Internal Server Error",
        };
        try
        {
            await client.SendAsync(Encoding.ASCII.GetBytes("HTTP/1.1 " + reason + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception gone) when (gone is SocketException or ObjectDisposedException)
        {
            // The client went away first.
        }
    }

    /// <summary>Takes a place for a connection; false when <see cref="RegistryLimits.MostConnections"/> are open already.</summary>
    private bool Entered()
    {
        lock (_gate)
        {
            if (_open >= _limits.MostConnections)
            {
                return false;
            }

            _open++;
            return true;
        }
    }

    private void Left()
    {
        lock (_gate)
        {
            _open--;
            TaskCompletionSource changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            changed.TrySetResult();
        }
    }

    private void Count(ref int counter)
    {
        lock (_gate)
        {
            counter++;
        }
    }

    /// <summary>Under the lock: adds <paramref name="host"/> once, while fewer than <see cref="MostNamed"/> are kept.</summary>
    private static void Name(List<string> names, string host)
    {
        if (names.Count < MostNamed && !names.Contains(host, StringComparer.Ordinal))
        {
            names.Add(host);
        }
    }

    // AC-11: counts only. A host name can carry data, so none is ever logged.
    [LoggerMessage(EventId = 1130, Level = LogLevel.Information, Message = "Registry proxy for a command closed: {Opened} tunnels opened, {Refused} refused, {Failed} failed, {BytesOut} bytes out, {BytesIn} bytes in")]
    private static partial void Closed(ILogger logger, int opened, int refused, int failed, long bytesOut, long bytesIn);
}
