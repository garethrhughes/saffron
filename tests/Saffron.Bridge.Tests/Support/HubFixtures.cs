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
        lock (_gate)
        {
            _lines.Add($"{eventId.Id} {logLevel} {formatter(state, exception)} | {values}");
        }
    }

    /// <summary>Waits until a line with <paramref name="eventId"/> is logged.</summary>
    public async Task<string> WaitForAsync(int eventId)
    {
        using CancellationTokenSource timeout = new(McpSession.Patience);
        while (true)
        {
            string? line = Lines.FirstOrDefault(entry => entry.StartsWith(eventId + " ", StringComparison.Ordinal));
            if (line is not null)
            {
                return line;
            }

            await Task.Delay(10, timeout.Token);
        }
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

    public string Reply { get; set; } = """{"behavior":"allow"}""";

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

    public async ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _calls.Add(arguments.GetRawText());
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
