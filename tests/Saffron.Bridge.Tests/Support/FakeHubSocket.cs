using System.Net.Sockets;
using Saffron.Bridge.Protocol;

namespace Saffron.Bridge.Tests.Support;

/// <summary>
/// The hub's side of the socket, played by the test with the real frame codec, in a temporary 0700 folder. Accepts
/// one connection; the test reads and writes frames on it.
/// </summary>
internal sealed class FakeHubSocket : IAsyncDisposable
{
    private readonly Socket _listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly TempFolder _folder = new();
    private Socket? _accepted;
    private NetworkStream? _stream;

    public FakeHubSocket()
    {
        Endpoint = Path.Combine(_folder.Path, "hub.sock");
        _listener.Bind(new UnixDomainSocketEndPoint(Endpoint));
        _listener.Listen();
    }

    public string Endpoint { get; }

    public async Task AcceptAsync()
    {
        using CancellationTokenSource timeout = new(McpSession.Patience);
        _accepted = await _listener.AcceptAsync(timeout.Token);
        _stream = new NetworkStream(_accepted, ownsSocket: true);
    }

    public async Task<Frame?> ReadAsync()
    {
        using CancellationTokenSource timeout = new(McpSession.Patience);
        return await FrameCodec.ReadAsync(_stream!, FrameCodec.MaxFrameBytes, timeout.Token);
    }

    public async Task WriteAsync(Frame frame) => await FrameCodec.WriteAsync(_stream!, frame, CancellationToken.None);

    /// <summary>Closes the accepted connection: the bridge sees the hub go.</summary>
    public async Task CloseConnectionAsync()
    {
        if (_stream is not null)
        {
            await _stream.DisposeAsync();
            _stream = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseConnectionAsync();
        _listener.Dispose();
        _folder.Dispose();
    }
}

/// <summary>A temporary folder only this user can open, removed afterwards.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        // Short: a socket path must fit sun_path's 107 bytes.
        Path = Directory.CreateTempSubdirectory("sfb").FullName;
        File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a socket still bound is removed with the folder by the next clean-up of the temp folder.
        }
    }
}

/// <summary>A watchdog that records instead of killing anything.</summary>
internal sealed class RecordingWatchdog(bool ownsSessionGroup, Exception? killFails = null) : IGroupWatchdog
{
    private readonly TaskCompletionSource _fired = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Read by the bridge's watch only once it has found its input still open, as its last check before it fires.</summary>
    public bool OwnsSessionGroup
    {
        get
        {
            _asked.TrySetResult();
            return ownsSessionGroup;
        }
    }

    public Task Fired => _fired.Task;

    /// <summary>Completes when the watch has asked whether the group is its session (issue #19: a signal, not a pause).</summary>
    public Task Asked => _asked.Task;

    public bool HasFired => _fired.Task.IsCompleted;

    /// <summary>Records the kill; throws <c>killFails</c> after it when one was given.</summary>
    public void KillOwnGroup()
    {
        _fired.TrySetResult();
        if (killFails is not null)
        {
            throw killFails;
        }
    }
}
