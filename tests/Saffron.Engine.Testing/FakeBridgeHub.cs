using System.Text.Json;
using Saffron.Core.Bridge;
using Saffron.Core.Providers;

namespace Saffron.Engine.Testing;

/// <summary>
/// The hub in memory, with no socket (feature 0003, section 8.3): a test opens runs through it as the adapter does,
/// then plays the bridge's part on a run with <see cref="FakeBridgeRun.Claim"/>, <see cref="FakeBridgeRun.CallAsync"/>
/// and <see cref="FakeBridgeRun.LoseBridge"/>.
/// </summary>
public sealed class FakeBridgeHub : IBridgeHub
{
    public const string Endpoint = "/run/user/1000/saffron/hub.sock";

    private readonly Lock _gate = new();
    private readonly List<FakeBridgeRun> _runs = [];

    /// <summary>Every run opened, oldest first.</summary>
    public IReadOnlyList<FakeBridgeRun> Runs
    {
        get
        {
            lock (_gate)
            {
                return [.. _runs];
            }
        }
    }

    public BridgeRun Open(RunId run, IBridgeHandler handler, IReadOnlyList<OfferedTool>? tools = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        FakeBridgeRun opened = new(run, handler, tools ?? []);
        lock (_gate)
        {
            _runs.Add(opened);
        }

        return opened;
    }

    /// <summary>The newest run opened for <paramref name="run"/>.</summary>
    public FakeBridgeRun RunOf(RunId run)
    {
        lock (_gate)
        {
            return _runs.Last(opened => opened.Run == run);
        }
    }
}

/// <summary>One run of <see cref="FakeBridgeHub"/>. Claim, calls and loss are the test's to play; revoking answers every later call with an error.</summary>
public sealed class FakeBridgeRun : BridgeRun
{
    /// <summary>The error code a call gets once the run is revoked, as the real hub answers it.</summary>
    public const string RevokedCode = "hub_revoked";

    private readonly TaskCompletionSource _claimed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _revoked = new();

    internal FakeBridgeRun(RunId run, IBridgeHandler handler, IReadOnlyList<OfferedTool> tools)
        : base(run, FakeBridgeHub.Endpoint)
    {
        Handler = handler;
        Tools = tools;
    }

    public IBridgeHandler Handler { get; }

    /// <summary>The connection tools its bridge would list (feature 0039).</summary>
    public IReadOnlyList<OfferedTool> Tools { get; }

    /// <summary>The pid the adapter said the bridge's parent must be, or null before it said.</summary>
    public int? ExpectedParent { get; private set; }

    public override Task Claimed => _claimed.Task;

    public override Task Lost => _lost.Task;

    public override void ExpectParent(int pid) => ExpectedParent = pid;

    /// <summary>A verified bridge claims the run, as the real hub's checks would let it; with <paramref name="peerPid"/>, as that process.</summary>
    public void Claim(int? peerPid = null)
    {
        ObjectDisposedException.ThrowIf(IsRevoked, this);
        if (peerPid is int pid)
        {
            SetPeer(pid);
        }

        _claimed.TrySetResult();
    }

    /// <summary>The claimed bridge's connection ended (Y-4).</summary>
    public void LoseBridge() => _lost.TrySetResult();

    /// <summary>
    /// A call the bridge forwards: the handler's reply, or <see cref="RevokedCode"/> once the run is revoked. Cancelling
    /// <paramref name="cancellationToken"/> is the runtime's <c>notifications/cancelled</c>.
    /// </summary>
    /// <summary>A call of one of the bridge's tools by name (slice 2e), with the request's <c>_meta</c> as the bridge forwards it.</summary>
    public async Task<BridgeReply> CallAsync(string tool, string argumentsJson, string? metaJson, CancellationToken cancellationToken)
    {
        if (IsRevoked)
        {
            return BridgeReply.Error(RevokedCode);
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _revoked.Token);
        try
        {
            BridgeCall call = new(tool, JsonElement.Parse(argumentsJson), metaJson is null ? null : JsonElement.Parse(metaJson));
            return await Handler.HandleAsync(call, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_revoked.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return BridgeReply.Error(RevokedCode);
        }
    }

    public async Task<BridgeReply> CallAsync(string argumentsJson, CancellationToken cancellationToken)
    {
        if (IsRevoked)
        {
            return BridgeReply.Error(RevokedCode);
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _revoked.Token);
        try
        {
            return await Handler.HandleAsync(JsonElement.Parse(argumentsJson), linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_revoked.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return BridgeReply.Error(RevokedCode);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsRevoked)
        {
            _revoked.Cancel();
        }

        base.Dispose(disposing);
    }
}
