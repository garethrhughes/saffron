using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text.Json;
using Saffron.Bridge.Protocol;
using Saffron.Bridge.Protocol.Mcp;
using McpToolNames = Saffron.Bridge.Protocol.Mcp.McpResults;

namespace Saffron.Bridge;

/// <summary>The outcome of reaching the hub: a claimed connection, or the code of why not.</summary>
public readonly record struct HubConnection(HubClient? Client, string? FailureCode);

/// <summary>
/// The bridge's end of the hub socket (feature 0003, section 2.4): a <c>hello</c> with the run's capability,
/// answered by the welcome and the run's connection tools, then
/// <c>call</c> and <c>cancel</c> out and <c>answer</c> back, concurrently, on the one connection.
/// </summary>
public sealed class HubClient : IHubLink, IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<HubAnswer>> _waiting = new();
    private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _reading;
    private long _nextId;

    private HubClient(Socket socket, NetworkStream stream, ToolsFrame offered)
    {
        Tools = offered.Tools;
        ChangesFiles = offered.ChangesFiles;
        _socket = socket;
        _stream = stream;
        _reading = ReadAsync();
    }

    public IReadOnlyList<ToolDefinition> Tools { get; }

    public bool ChangesFiles { get; }

    /// <summary>Completes when the hub's connection has ended, for whatever reason, after which every call fails <c>hub_lost</c>.</summary>
    public Task Gone => _gone.Task;

    /// <summary>Connects and says hello. Never throws for a hub that is absent or refuses: the code says which.</summary>
    public static async Task<HubConnection> ConnectAsync(BridgeSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrEmpty(settings.Endpoint) || string.IsNullOrEmpty(settings.Capability))
        {
            return new HubConnection(null, BridgeCodes.HubUnreachable);
        }

        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(settings.Endpoint), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception problem) when (problem is SocketException or ArgumentException or IOException)
        {
            socket.Dispose();
            return new HubConnection(null, BridgeCodes.HubUnreachable);
        }

        NetworkStream stream = new(socket, ownsSocket: true);
        try
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(settings.HelloTimeout);
            await FrameCodec.WriteAsync(stream, new HelloFrame(FrameCodec.Version, settings.Capability), timeout.Token).ConfigureAwait(false);
            Frame? reply = await FrameCodec.ReadAsync(stream, FrameCodec.MaxHelloBytes, timeout.Token).ConfigureAwait(false);
            if (reply is WelcomeFrame { V: FrameCodec.Version }
                && await FrameCodec.ReadAsync(stream, FrameCodec.MaxFrameBytes, timeout.Token).ConfigureAwait(false) is ToolsFrame { Tools: not null } offered)
            {
                return new HubConnection(new HubClient(socket, stream, offered), null);
            }
        }
        catch (Exception problem) when (problem is IOException or SocketException or BridgeProtocolException or OperationCanceledException)
        {
            // Closed, garbled or silent: the hub did not let us in.
        }

        await stream.DisposeAsync().ConfigureAwait(false);
        return new HubConnection(null, BridgeCodes.HubRefused);
    }

    public Task<HubAnswer> CallAsync(JsonElement arguments, CancellationToken cancellationToken) => CallAsync(McpToolNames.ApproveTool, arguments, meta: null, cancellationToken);

    public async Task<HubAnswer> CallAsync(string tool, JsonElement arguments, JsonElement? meta, CancellationToken cancellationToken)
    {
        long id = Interlocked.Increment(ref _nextId);
        TaskCompletionSource<HubAnswer> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = answer;
        try
        {
            if (_gone.Task.IsCompleted)
            {
                throw new HubUnavailableException(BridgeCodes.HubLost);
            }

            await WriteAsync(new CallFrame(id, arguments, tool, meta)).ConfigureAwait(false);
            try
            {
                return await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await TryWriteAsync(new CancelFrame(id)).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _waiting.TryRemove(id, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        _socket.Shutdown(SocketShutdown.Both);
        await _stream.DisposeAsync().ConfigureAwait(false);
        await _reading.ConfigureAwait(false);
        _closing.Dispose();
        _writeGate.Dispose();
    }

    private async Task WriteAsync(Frame frame)
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteAsync(_stream, frame, CancellationToken.None).ConfigureAwait(false);
        }
        catch (BridgeProtocolException problem) when (problem.Code == BridgeProtocolException.FrameTooLarge)
        {
            throw new HubUnavailableException(BridgeCodes.FrameTooLarge, problem);
        }
        catch (Exception problem) when (problem is IOException or ObjectDisposedException or SocketException)
        {
            throw new HubUnavailableException(BridgeCodes.HubLost, problem);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task TryWriteAsync(Frame frame)
    {
        try
        {
            await WriteAsync(frame).ConfigureAwait(false);
        }
        catch (HubUnavailableException)
        {
            // The hub is gone; nothing waits for the cancel.
        }
    }

    private async Task ReadAsync()
    {
        // Let the constructor return before the first read.
        await Task.Yield();
        try
        {
            while (await FrameCodec.ReadAsync(_stream, FrameCodec.MaxFrameBytes, _closing.Token).ConfigureAwait(false) is AnswerFrame answer)
            {
                if (_waiting.TryGetValue(answer.Id, out TaskCompletionSource<HubAnswer>? waiting))
                {
                    waiting.TrySetResult(new HubAnswer(answer.Text, answer.Text is null ? answer.Error ?? BridgeCodes.HubLost : null, answer.Text is not null && answer.IsError));
                }
            }
        }
        catch (Exception problem) when (problem is IOException or SocketException or ObjectDisposedException or BridgeProtocolException or OperationCanceledException)
        {
            // The connection ended; anything but an answer is the hub breaking the protocol, which ends it too.
        }

        _gone.TrySetResult();
        foreach (TaskCompletionSource<HubAnswer> waiting in _waiting.Values)
        {
            waiting.TrySetException(new HubUnavailableException(BridgeCodes.HubLost));
        }
    }
}
