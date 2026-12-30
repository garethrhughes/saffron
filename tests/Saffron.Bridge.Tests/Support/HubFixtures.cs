using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Bridge.Protocol;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;

namespace Saffron.Bridge.Tests.Support;

/// <summary>Log lines as text: event id, level, message and every structured value.</summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];
    private readonly List<(int EventId, TaskCompletionSource<string> Logged)> _waiting = [];

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return [.. _lines];
            }
        }
    }

    public string All => string.Join('\n', Lines);

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        string values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(' ', pairs.Select(pair => $"{pair.Key}={pair.Value}")) : string.Empty;
        string line = $"{eventId.Id} {logLevel} {formatter(state, exception)} | {values}";
        List<TaskCompletionSource<string>> answered;
        lock (_gate)
        {
            _lines.Add(line);
            answered = [.. _waiting.Where(waiter => waiter.EventId == eventId.Id).Select(waiter => waiter.Logged)];
            _waiting.RemoveAll(waiter => waiter.EventId == eventId.Id);
        }

        foreach (TaskCompletionSource<string> logged in answered)
        {
            logged.TrySetResult(line);
        }
    }

    /// <summary>
    /// The first line with <paramref name="eventId"/>: at once when it has been logged, otherwise when it is (issue #19:
    /// the line itself is the signal, nothing looks again). The patience only turns a line never logged into a failure.
    /// </summary>
    public Task<string> WaitForAsync(int eventId)
    {
        TaskCompletionSource<string> logged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_lines.FirstOrDefault(entry => entry.StartsWith(eventId + " ", StringComparison.Ordinal)) is string line)
            {
                return Task.FromResult(line);
            }

            _waiting.Add((eventId, logged));
        }

        return logged.Task.WaitAsync(McpSession.Patience);
    }
}

/// <summary>A peer as the test says it is.</summary>
internal sealed class FakePeerCredentialReader : IPeerCredentialReader
{
    public PeerCredential? Peer { get; set; }

    public PeerCredential? Read(Socket connected) => Peer;
}

/// <summary>
/// Owners of the files a peer maps: root unless the test says otherwise. Paths under <paramref name="realRoot"/> (the
/// hub's own folder) are read from the disk by the real reader.
/// </summary>
internal sealed class FakeOwnerReader(IFileIdentityReader real, string realRoot) : IFileIdentityReader
{
    public Dictionary<string, uint> Owners { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, FileIdentity> Identities { get; } = new(StringComparer.Ordinal);

    public bool IsSupported => true;

    public uint CurrentUserId => real.CurrentUserId;

    public FileIdentity? Read(string path) => Lookup(path).Identity;

    public FileOpening OpenRegularFile(string root, string relative) => real.OpenRegularFile(root, relative);

    public FileOpening OpenWithoutLinks(string root, string relative) => real.OpenWithoutLinks(root, relative);

    public FileLookup Lookup(string path)
    {
        if (path.StartsWith(realRoot, StringComparison.Ordinal))
        {
            return real.Lookup(path);
        }

        if (Identities.TryGetValue(path, out FileIdentity? set))
        {
            return new FileLookup(set, IsAbsent: false);
        }

        uint owner = Owners.TryGetValue(path, out uint found) ? found : 0;
        return new FileLookup(new FileIdentity(false, true, false, owner, owner, 0b111_101_101, 1, 1, 10, 0), IsAbsent: false);
    }

    public bool IsPrivateGroup(uint groupId) => false;
}

/// <summary>Answers every call with a fixed text, recording what reached it.</summary>
internal sealed class RecordingHandler : IBridgeHandler
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private readonly List<(int Count, TaskCompletionSource Reached)> _waiting = [];

    public string Reply { get; set; } = """{"behavior":"allow"}""";

    public bool ChangesFiles { get; set; }

    /// <summary>When set, a call waits for it before answering.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>The names of the calls that reached it, in order.</summary>
    public List<string> Asked { get; } = [];

    public ValueTask<BridgeReply> HandleAsync(BridgeCall forwarded, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Asked.Add(forwarded.Tool);
        }

        return HandleAsync(forwarded.Arguments, cancellationToken);
    }

    public async ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        List<TaskCompletionSource> reached;
        lock (_gate)
        {
            _calls.Add(arguments.GetRawText());
            reached = [.. _waiting.Where(waiter => waiter.Count <= _calls.Count).Select(waiter => waiter.Reached)];
            _waiting.RemoveAll(waiter => waiter.Count <= _calls.Count);
        }

        foreach (TaskCompletionSource waiter in reached)
        {
            waiter.TrySetResult();
        }

        if (Gate is TaskCompletionSource gate)
        {
            try
            {
                await gate.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled.TrySetResult();
                throw;
            }
        }

        return BridgeReply.Answer(Reply);
    }

    /// <summary>Completes once <paramref name="count"/> calls have reached the handler (issue #19: a signal, not a look again).</summary>
    public Task CallsReachedAsync(int count)
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_calls.Count >= count)
            {
                return Task.CompletedTask;
            }

            _waiting.Add((count, reached));
        }

        return reached.Task.WaitAsync(McpSession.Patience);
    }
}

/// <summary>A bridge played by the test: one connection to the hub's socket.</summary>
internal sealed class TestBridgeConnection : IAsyncDisposable
{
    private readonly Socket _socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private NetworkStream? _stream;

    public static async Task<TestBridgeConnection> ConnectAsync(string endpoint)
    {
        TestBridgeConnection connection = new();
        await connection._socket.ConnectAsync(new UnixDomainSocketEndPoint(endpoint));
        connection._stream = new NetworkStream(connection._socket, ownsSocket: true);
        return connection;
    }

    public Stream Stream => _stream!;

    public Task WriteAsync(Frame frame) => FrameCodec.WriteAsync(_stream!, frame, CancellationToken.None).AsTask();

    public async Task WriteRawAsync(byte[] bytes)
    {
        await _stream!.WriteAsync(bytes);
        await _stream.FlushAsync();
    }

    /// <summary>The hub's next frame, or null when it closed the connection.</summary>
    public async Task<Frame?> ReadAsync()
    {
        using CancellationTokenSource timeout = new(McpSession.Patience);
        try
        {
            return await FrameCodec.ReadAsync(_stream!, FrameCodec.MaxFrameBytes, timeout.Token);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_stream is not null)
        {
            await _stream.DisposeAsync();
        }

        _socket.Dispose();
    }
}

internal static class Digest
{
    public static string Of(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
