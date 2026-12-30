using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using Saffron.Bridge.Protocol;
using Saffron.Bridge.Protocol.Mcp;
using Saffron.Core.Providers;

namespace Saffron.Core.Bridge;

/// <summary>
/// One run on <see cref="BridgeHub"/>: claimed at most once, then served on the claiming connection until it ends
/// (<see cref="BridgeRun.Lost"/>, Y-4) or the run is revoked (disposed), which answers every waiting call with
/// <see cref="BridgeHub.RevokedCode"/> and closes the connection.
/// </summary>
internal sealed class SocketBridgeRun : BridgeRun
{
    private const int NoParent = -1;
    private static readonly TimeSpan RevokeGrace = TimeSpan.FromSeconds(2);

    private readonly BridgeHub _hub;
    private readonly IBridgeHandler _handler;
    private readonly IReadOnlyList<OfferedTool> _tools;
    private readonly long _openedAt = Stopwatch.GetTimestamp();
    private readonly TaskCompletionSource _claimed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _revoked = new();
    private readonly ConcurrentDictionary<long, Call> _calls = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private int _expectedParent = NoParent;
    private int _claimFlag;
    private int _revokeFlag;

    public SocketBridgeRun(BridgeHub hub, RunId run, IBridgeHandler handler, IReadOnlyList<OfferedTool> tools)
        : base(run, hub.Endpoint.SocketPath)
    {
        _hub = hub;
        _handler = handler;
        _tools = tools;
    }

    public override Task Claimed => _claimed.Task;

    public override Task Lost => _lost.Task;

    public bool IsClaimed => Volatile.Read(ref _claimFlag) == 1;

    public int? ExpectedParent => Volatile.Read(ref _expectedParent) is var pid and not NoParent ? pid : null;

    public override void ExpectParent(int pid)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        Volatile.Write(ref _expectedParent, pid);
    }

    /// <summary>Claims the run for one connection from the verified <paramref name="peerPid"/>. False when it is revoked or another connection won.</summary>
    public bool TryClaim(int peerPid)
    {
        if (IsRevoked || Interlocked.CompareExchange(ref _claimFlag, 1, 0) != 0)
        {
            return false;
        }

        SetPeer(peerPid);
        return true;
    }

    /// <summary>The claimed bridge is gone (its connection ended, or a second bridge asked for the run). Not raised once revoked.</summary>
    public void RaiseLost()
    {
        if (!IsRevoked)
        {
            _lost.TrySetResult();
        }
    }

    /// <summary>Welcomes the claiming bridge, tells it the run's connection tools (feature 0039) and serves its calls until the connection ends or the run is revoked.</summary>
    public async Task ServeAsync(NetworkStream stream)
    {
        ToolsFrame offered = new([.. _tools.Select(tool => new ToolDefinition(tool.Name, tool.Description, tool.InputSchema))]) { ChangesFiles = _handler.ChangesFiles };
        if (!await TryWriteAsync(stream, new WelcomeFrame(FrameCodec.Version)).ConfigureAwait(false) || !await TryWriteAsync(stream, offered).ConfigureAwait(false))
        {
            RaiseLost();
            return;
        }

        _claimed.TrySetResult();
        _hub.Claimed(_openedAt);
        try
        {
            while (await FrameCodec.ReadAsync(stream, FrameCodec.MaxFrameBytes, _revoked.Token).ConfigureAwait(false) is Frame frame)
            {
                if (frame is CallFrame call)
                {
                    Start(stream, call);
                }
                else if (frame is CancelFrame cancel)
                {
                    if (_calls.TryGetValue(cancel.Id, out Call? waiting))
                    {
                        waiting.TryCancel();
                    }
                }
                else
                {
                    _hub.Refused(HubRefusals.Protocol);
                    break;
                }
            }
        }
        catch (BridgeProtocolException problem)
        {
            _hub.Refused(problem.Code == BridgeProtocolException.FrameTooLarge ? HubRefusals.FrameTooLarge : HubRefusals.Protocol);
        }
        catch (Exception problem) when (problem is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // Revoked, or the connection broke.
        }

        if (IsRevoked)
        {
            // Every waiting call's handler is cancelled and answers hub_revoked; give them a moment to be written.
            Task[] answering = [.. _calls.Values.Select(waiting => waiting.Answered)];
            await Task.WhenAll(answering).WaitAsync(RevokeGrace).ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
            return;
        }

        int waitingCount = _calls.Count;
        foreach (Call waiting in _calls.Values)
        {
            waiting.TryCancel();
        }

        _hub.Lost(waitingCount);
        RaiseLost();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _revokeFlag, 1) == 0)
        {
            base.Dispose(disposing);
            _revoked.Cancel();
            _claimed.TrySetCanceled();
            _hub.Forget(this);
            return;
        }

        base.Dispose(disposing);
    }

    private void Start(NetworkStream stream, CallFrame call)
    {
        CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(_revoked.Token);
        Call waiting = new(cancel);
        if (!_calls.TryAdd(call.Id, waiting))
        {
            cancel.Dispose();
            _ = TryWriteAsync(stream, new AnswerFrame(call.Id, null, HubRefusals.Protocol));
            return;
        }

        waiting.Answered = AnswerAsync(stream, call, waiting);
    }

    private async Task AnswerAsync(NetworkStream stream, CallFrame call, Call waiting)
    {
        await Task.Yield();
        AnswerFrame? answer;
        try
        {
            BridgeReply reply = IsOfThisRun(call.Tool)
                ? await _handler.HandleAsync(new BridgeCall(call.Tool, call.Arguments, call.Meta), waiting.Cancel.Token).ConfigureAwait(false)
                : BridgeReply.Error(BridgeHub.UnknownToolCode);
            answer = new AnswerFrame(call.Id, reply.Text, reply.Text is null ? reply.ErrorCode ?? BridgeHub.HandlerFailedCode : null, reply.Text is not null && reply.IsError);
        }
        catch (OperationCanceledException) when (waiting.Cancel.IsCancellationRequested)
        {
            // Cancelled by the bridge: nothing waits for an answer. Revoked: the bridge is told.
            answer = IsRevoked ? new AnswerFrame(call.Id, null, BridgeHub.RevokedCode) : null;
        }
#pragma warning disable CA1031 // A handler that throws must still answer its call, or the runtime waits for ever.
        catch (Exception)
#pragma warning restore CA1031
        {
            answer = new AnswerFrame(call.Id, null, BridgeHub.HandlerFailedCode);
        }

        if (answer is not null && !await TryWriteAsync(stream, answer).ConfigureAwait(false))
        {
            // Too large for a frame (issue #59): the runtime is told so, or it would wait. When the connection has gone, this fails as well.
            await TryWriteAsync(stream, new AnswerFrame(call.Id, null, BridgeHub.HandlerFailedCode)).ConfigureAwait(false);
        }

        // Removed only once answered: a revoke waits for every call it finds here before it closes the connection.
        _calls.TryRemove(call.Id, out _);
        waiting.Cancel.Dispose();
    }

    /// <summary>A tool of the bridge's own, or one this run's bridge was told of (feature 0039, AC-3).</summary>
    private bool IsOfThisRun(string name) => McpResults.IsTool(name) || _tools.Any(tool => string.Equals(tool.Name, name, StringComparison.Ordinal));

    private async Task<bool> TryWriteAsync(NetworkStream stream, Frame frame)
    {
        try
        {
            await _writeGate.WaitAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        try
        {
            await FrameCodec.WriteAsync(stream, frame, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception problem) when (problem is IOException or SocketException or ObjectDisposedException or BridgeProtocolException or System.Text.Json.JsonException or InvalidOperationException)
        {
            // Gone, too large, or (the tools' schemas) text that cannot be written: the bridge gets no such frame.
            return false;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private sealed class Call(CancellationTokenSource cancel)
    {
        public CancellationTokenSource Cancel { get; } = cancel;

        public Task Answered { get; set; } = Task.CompletedTask;

        /// <summary>Cancels the handler's call; harmless once the call has finished and its source is disposed.</summary>
        public void TryCancel()
        {
            try
            {
                Cancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already answered.
            }
        }
    }
}
