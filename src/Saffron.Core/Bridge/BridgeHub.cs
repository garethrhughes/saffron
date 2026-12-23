using System.Buffers.Text;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Saffron.Bridge.Protocol;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;

namespace Saffron.Core.Bridge;

/// <summary>
/// The in-app hub on Linux (ADR 0008; feature 0003, section 2.4): one user-only Unix socket per app instance, a fresh
/// capability per run, and the seven checks of the "Accepting a connection" table, in order, before anything reaches
/// a run's handler. The first failed check closes the connection, logs its code (1052) and decides nothing (AC-7).
/// </summary>
public sealed partial class BridgeHub : IBridgeHub, IAsyncDisposable
{
    /// <summary>What a call still waiting is answered with when its run is revoked.</summary>
    public const string RevokedCode = "hub_revoked";

    /// <summary>What a call is answered with when its handler failed.</summary>
    public const string HandlerFailedCode = "hub_error";

    /// <summary>What a call of a tool that is not the bridge's, nor one of the run's, or that the run's handler does not serve is answered with.</summary>
    public const string UnknownToolCode = "unknown_tool";

    private const UnixFileMode SocketMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly BridgeOptions _bridge;
    private readonly IPeerCredentialReader _peers;
    private readonly IProcessInspector _processes;
    private readonly IFileIdentityReader _files;
    private readonly ILogger<BridgeHub> _logger;
    private readonly string[] _imagePaths;
    private readonly Lock _gate = new();
    private readonly List<SocketBridgeRun> _runs = [];
    private readonly HashSet<Task> _connections = [];
    private readonly CancellationTokenSource _stopping = new();
    private Socket? _listener;
    private Task _accepting = Task.CompletedTask;
    private bool _started;
    private string? _failure;

    public BridgeHub(
        HubEndpoint endpoint, BridgeOptions bridge, IPeerCredentialReader peers, IProcessInspector processes, IFileIdentityReader files, ILogger<BridgeHub> logger)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(peers);
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(logger);
        Endpoint = endpoint;
        _bridge = bridge;
        _peers = peers;
        _processes = processes;
        _files = files;
        _logger = logger;
        _imagePaths = ImagePaths(bridge.ExecutablePath);
    }

    public HubEndpoint Endpoint { get; }

    /// <summary>How long a connection has to send its hello (section 2.4, check 2).</summary>
    public TimeSpan HelloTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Makes the 0700 folder and binds the 0600 socket, once. Null when listening; otherwise the code of why not
    /// (<see cref="HubRefusals"/>), and every run opened from then on fails closed.
    /// </summary>
    public string? Start()
    {
        lock (_gate)
        {
            if (_started)
            {
                return _failure;
            }

            _started = true;
            _failure = Listen();
            if (_failure is null)
            {
                LogListening(_logger, Endpoint.Kind);
                _accepting = AcceptAsync(_listener!, _stopping.Token);
            }
            else
            {
                LogCannotListen(_logger, _failure);
            }

            return _failure;
        }
    }

    public BridgeRun Open(RunId run, IBridgeHandler handler, IReadOnlyList<OfferedTool>? tools = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (Start() is string failure)
        {
            return new UnavailableBridgeRun(run, Endpoint.SocketPath, failure);
        }

        SocketBridgeRun opened = new(this, run, handler, tools ?? []);
        lock (_gate)
        {
            _runs.Add(opened);
        }

        return opened;
    }

    public async ValueTask DisposeAsync()
    {
        SocketBridgeRun[] runs;
        Task[] connections;
        lock (_gate)
        {
            if (_stopping.IsCancellationRequested)
            {
                return;
            }

            _stopping.Cancel();
            runs = [.. _runs];
            connections = [.. _connections];
        }

        _listener?.Dispose();
        foreach (SocketBridgeRun run in runs)
        {
            run.Dispose();
        }

        await _accepting.ConfigureAwait(false);
        await Task.WhenAll(connections).ConfigureAwait(false);
        if (_listener is not null)
        {
            TryDelete(Endpoint.SocketPath);
        }

        _stopping.Dispose();
    }

    internal void Forget(SocketBridgeRun run)
    {
        lock (_gate)
        {
            _runs.Remove(run);
        }
    }

    internal void Claimed(long openedAt)
    {
        long milliseconds = (long)Stopwatch.GetElapsedTime(openedAt).TotalMilliseconds;
        LogClaimed(_logger, milliseconds);
    }

    internal void Refused(string code) => LogRefused(_logger, code);

    internal void Lost(int callsWaiting) => LogLost(_logger, callsWaiting);

    private string? Listen()
    {
        // Windows gets a named pipe in slice 9; until then its head registers UnavailableBridgeHub (D-22).
        if (OperatingSystem.IsWindows())
        {
            return HubRefusals.Unavailable;
        }

        if (Endpoint.IsTooLong)
        {
            return HubRefusals.PathTooLong;
        }

        try
        {
            PrivateFiles.CreateDirectory(Endpoint.Directory);
            if (_files.Lookup(Endpoint.Directory).Identity is not { IsDirectory: true, IsLink: false } folder
                || folder.OwnerId != _files.CurrentUserId || (folder.Mode & 0b000_111_111) != 0)
            {
                return HubRefusals.EndpointTaken;
            }

            if (RemoveStaleSocket() is string taken)
            {
                return taken;
            }

            Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                // The folder is 0700, so the socket's mode before the chmod is not reachable by anyone else.
                listener.Bind(new UnixDomainSocketEndPoint(Endpoint.SocketPath));
                File.SetUnixFileMode(Endpoint.SocketPath, SocketMode);
                listener.Listen();
            }
            catch
            {
                listener.Dispose();
                throw;
            }

            _listener = listener;
            return null;
        }
        catch (Exception problem) when (problem is IOException or SocketException or UnauthorizedAccessException)
        {
            return HubRefusals.ListenFailed;
        }
    }

    /// <summary>
    /// A socket left by a Saffron that died is removed; one another Saffron still answers on is not (<c>hub_in_use</c>),
    /// and anything that is not a socket of this user's is not touched (<c>hub_endpoint_taken</c>).
    /// </summary>
    private string? RemoveStaleSocket()
    {
        FileLookup found = _files.Lookup(Endpoint.SocketPath);
        if (found.IsAbsent)
        {
            return null;
        }

        // FileIdentity names links, regular files and folders; a socket is none of them.
        if (found.Identity is not { IsLink: false, IsRegularFile: false, IsDirectory: false } socket || socket.OwnerId != _files.CurrentUserId)
        {
            return HubRefusals.EndpointTaken;
        }

        using (Socket probe = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            try
            {
                probe.Connect(new UnixDomainSocketEndPoint(Endpoint.SocketPath));
                return HubRefusals.InUse;
            }
            catch (SocketException)
            {
                // Nobody listens: stale.
            }
        }

        File.Delete(Endpoint.SocketPath);
        return null;
    }

    private async Task AcceptAsync(Socket listener, CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            Socket connection;
            try
            {
                connection = await listener.AcceptAsync(stopping).ConfigureAwait(false);
            }
            catch (Exception problem) when (problem is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            lock (_gate)
            {
                Task handled = HandleAsync(connection, stopping);
                _connections.Add(handled);
                _ = handled.ContinueWith(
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
    }

    private async Task HandleAsync(Socket connection, CancellationToken stopping)
    {
        await Task.Yield();
        NetworkStream stream = new(connection, ownsSocket: true);
        try
        {
            (SocketBridgeRun? run, string? refusal) = await VerifyAsync(connection, stream, stopping).ConfigureAwait(false);
            if (run is null)
            {
                Refused(refusal!);
                return;
            }

            await run.ServeAsync(stream).ConfigureAwait(false);
        }
        finally
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The seven checks of section 2.4, in order. The run is claimed only when every one passed.</summary>
    private async Task<(SocketBridgeRun? Run, string? Refusal)> VerifyAsync(Socket connection, NetworkStream stream, CancellationToken stopping)
    {
        // 1. Same user.
        if (_peers.Read(connection) is not PeerCredential peer || peer.UserId != _files.CurrentUserId)
        {
            return (null, HubRefusals.PeerUser);
        }

        // 2. A hello within the timeout, at most 1 KiB.
        Frame? frame;
        using (CancellationTokenSource helloWait = CancellationTokenSource.CreateLinkedTokenSource(stopping))
        {
            helloWait.CancelAfter(HelloTimeout);
            try
            {
                frame = await FrameCodec.ReadAsync(stream, FrameCodec.MaxHelloBytes, helloWait.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return (null, HubRefusals.HelloTimeout);
            }
            catch (Exception problem) when (problem is BridgeProtocolException or IOException or SocketException)
            {
                return (null, HubRefusals.Protocol);
            }
        }

        if (frame is not HelloFrame hello)
        {
            return (null, HubRefusals.Protocol);
        }

        // 3. The protocol version.
        if (hello.V != FrameCodec.Version)
        {
            return (null, HubRefusals.ProtocolVersion);
        }

        // 4. The capability of an open run, compared with every open run's in constant time.
        SocketBridgeRun? match = Match(hello.Capability);
        if (match is null)
        {
            return (null, HubRefusals.Capability);
        }

        // 6. The peer's parent is the run's runtime. Review fixes C (reviewer 6, F4): checked before check 5, so a peer
        // that only holds the capability (a command can read it from its environment, Y-5) cannot end a claimed run.
        if (match.ExpectedParent is not int parent || _processes.Read(peer.Pid)?.ParentPid != parent)
        {
            return (null, HubRefusals.PeerParent);
        }

        // 7. The running image is the bridge the build recorded, and nothing else it maps is the user's.
        if (!ImageIsTheBridge(peer.Pid))
        {
            return (null, HubRefusals.PeerImage);
        }

        // 5. Not claimed yet. A second verified bridge for a claimed run means the runtime restarted it: the first is gone (Y-4).
        if (match.IsClaimed)
        {
            match.RaiseLost();
            return (null, HubRefusals.AlreadyClaimed);
        }

        return match.TryClaim(peer.Pid) ? (match, null) : (null, HubRefusals.AlreadyClaimed);
    }

    private SocketBridgeRun? Match(string capability)
    {
        byte[] presented;
        try
        {
            presented = Base64Url.DecodeFromChars(capability);
        }
        catch (FormatException)
        {
            return null;
        }

        SocketBridgeRun[] open;
        lock (_gate)
        {
            open = [.. _runs];
        }

        // Every open run is compared, whichever matches, so the time taken does not say which one did.
        SocketBridgeRun? found = null;
        foreach (SocketBridgeRun run in open)
        {
            if (run.CapabilityEquals(presented))
            {
                found = run;
            }
        }

        CryptographicOperations.ZeroMemory(presented);
        return found;
    }

    private bool ImageIsTheBridge(int pid)
    {
        using (Stream? image = _processes.OpenImage(pid))
        {
            if (image is null)
            {
                return false;
            }

            string digest;
            try
            {
                digest = Convert.ToHexStringLower(SHA256.HashData(image));
            }
            catch (IOException)
            {
                return false;
            }

            if (!string.Equals(digest, _bridge.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (_processes.MappedFiles(pid) is not IReadOnlyList<string> mapped)
        {
            return false;
        }

        foreach (string path in mapped)
        {
            if (_imagePaths.Contains(path, StringComparer.Ordinal))
            {
                continue;
            }

            if (_files.Lookup(path).Identity is not { IsLink: false, OwnerId: 0 })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The bridge's path, and where it leads when it is a link: the kernel's maps name the file itself.</summary>
    private static string[] ImagePaths(string executable)
    {
        try
        {
            return File.ResolveLinkTarget(executable, returnFinalTarget: true) is FileSystemInfo target
                ? [executable, target.FullName]
                : [executable];
        }
        catch (IOException)
        {
            return [executable];
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Removed at the next start as a stale socket.
        }
    }

    [LoggerMessage(EventId = 1050, Level = LogLevel.Information, Message = "Hub listening: {Kind}")]
    private static partial void LogListening(ILogger logger, HubEndpointKind kind);

    [LoggerMessage(EventId = 1051, Level = LogLevel.Information, Message = "Bridge claimed {Milliseconds} ms after its run opened")]
    private static partial void LogClaimed(ILogger logger, long milliseconds);

    [LoggerMessage(EventId = 1052, Level = LogLevel.Warning, Message = "Hub connection refused: {Code}")]
    private static partial void LogRefused(ILogger logger, string code);

    [LoggerMessage(EventId = 1053, Level = LogLevel.Warning, Message = "Bridge lost with {Calls} calls waiting")]
    private static partial void LogLost(ILogger logger, int calls);

    [LoggerMessage(EventId = 1058, Level = LogLevel.Error, Message = "The hub cannot listen: {Code}; every turn fails closed")]
    private static partial void LogCannotListen(ILogger logger, string code);
}
