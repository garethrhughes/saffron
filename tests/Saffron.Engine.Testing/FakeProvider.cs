using System.Runtime.CompilerServices;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;

namespace Saffron.Engine.Testing;

/// <summary>A point in a scripted turn where the provider stops until the test lets it go on.</summary>
public sealed class TurnGate
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when the engine has taken every event before the gate and asked for the next.</summary>
    public Task Reached => _reached.Task;

    public void Release() => _released.TrySetResult();

    internal Task EnterAsync(CancellationToken cancellationToken)
    {
        _reached.TrySetResult();
        return _released.Task.WaitAsync(cancellationToken);
    }
}

/// <summary>One turn's script: provider events in order, with gates between them where a test needs to look.</summary>
public sealed class FakeTurn
{
    private readonly List<object> _steps = [];

    public IReadOnlyList<object> Steps => _steps;

    /// <summary>A whole reply: a session, the text as deltas, usage, and a completed turn.</summary>
    public static FakeTurn Reply(params string[] deltas)
    {
        FakeTurn turn = new FakeTurn().Session().Emit(new MessageStarted());
        foreach (string delta in deltas)
        {
            turn.Emit(new TextDelta(delta));
        }

        return turn.Emit(new MessageCompleted(string.Concat(deltas)))
            .Emit(new UsageReported(new TurnUsage(2, 81, 649, 3029, TimeSpan.FromMilliseconds(1528), TimeSpan.FromMilliseconds(1214))))
            .Emit(new TurnCompleted());
    }

    /// <summary>A whole reply that also returns <paramref name="json"/> as its structured result (feature 0008); null returns none.</summary>
    public static FakeTurn Returning(string? json, string text = "Done.")
    {
        FakeTurn turn = new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta(text)).Emit(new MessageCompleted(text));
        if (json is not null)
        {
            turn.Emit(new OutputReturned(json));
        }

        return turn.Emit(new UsageReported(new TurnUsage(2, 81, 649, 3029, TimeSpan.FromMilliseconds(1528), TimeSpan.FromMilliseconds(1214))))
            .Emit(new TurnCompleted());
    }

    public static FakeTurn Fails(RunErrorKind kind, bool retryable = true, DateTimeOffset? retryAfter = null, string code = "fake_failure") =>
        new FakeTurn().Session().Emit(new TurnFailed(kind, retryable, retryAfter, code));

    /// <summary>The session the request asked for: the new id, or the handle it resumed.</summary>
    public FakeTurn Session()
    {
        _steps.Add(SessionMarker.Instance);
        return this;
    }

    public FakeTurn Emit(ProviderEvent providerEvent)
    {
        _steps.Add(providerEvent);
        return this;
    }

    public FakeTurn Wait(TurnGate gate)
    {
        _steps.Add(gate);
        return this;
    }

    /// <summary>Asks the host about calls before they run, as the adapter does through the bridge (feature 0003); several at once wait together.</summary>
    public FakeTurn Ask(params FakeAsk[] asks)
    {
        _steps.Add(asks);
        return this;
    }

    /// <summary>
    /// Calls the check of one of Saffron's own files as the adapter does (feature 0038): the call on the stream, the host's check,
    /// its reply as the call's result.
    /// </summary>
    public FakeTurn Check(string callId, string path, List<CommandReply> replies, ToolVerdict verdict = ToolVerdict.Allowed)
    {
        string input = "{\"path\":" + "\"" + System.Text.Json.JsonEncodedText.Encode(path) + "\"}";
        Emit(new ToolCallStarted(callId, ScratchpadPolicy.CheckTool, ToolEffect.Reads, path, input, verdict));
        Host(async (host, cancellationToken) =>
        {
            CommandReply reply = await host.CheckFileAsync(
                new PermissionRequest(callId, ScratchpadPolicy.CheckTool, ToolEffect.Reads, path, input, verdict, null, null, PermissionFlags.None), path, cancellationToken).ConfigureAwait(false);
            lock (replies)
            {
                replies.Add(reply);
            }
        });
        _steps.Add(new FromReply(callId, replies, _steps.OfType<FromReply>().Count()));
        return this;
    }

    /// <summary>Calls a connection's tool as the adapter does (feature 0039): the call on the stream, the host's answer, and it as the call's result.</summary>
    public FakeTurn CallConnection(string callId, string tool, string input, List<CommandReply> replies)
    {
        Emit(new ToolCallStarted(callId, tool, ToolEffect.Other, string.Empty, input, ToolVerdict.Allowed));
        Host(async (host, cancellationToken) =>
        {
            CommandReply reply = await host.CallConnectionToolAsync(
                new PermissionRequest(callId, tool, ToolEffect.Other, string.Empty, input, ToolVerdict.Allowed, null, null, PermissionFlags.None), cancellationToken).ConfigureAwait(false);
            lock (replies)
            {
                replies.Add(reply);
            }
        });
        _steps.Add(new FromReply(callId, replies, _steps.OfType<FromReply>().Count()));
        return this;
    }

    /// <summary>Runs a command as the adapter does: the call on the stream, the host's answer, and it as the call's result.</summary>
    public FakeTurn Run(PermissionRequest request, List<CommandReply> replies)
    {
        ArgumentNullException.ThrowIfNull(request);
        Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
        Host(async (host, cancellationToken) =>
        {
            CommandReply reply = await host.RunCommandAsync(request, timeout: null, cancellationToken).ConfigureAwait(false);
            lock (replies)
            {
                replies.Add(reply);
            }
        });
        _steps.Add(new FromReply(request.CallId, replies, _steps.OfType<FromReply>().Count()));
        return this;
    }

    /// <summary>The result of a check, from the reply it was given.</summary>
    internal sealed record FromReply(string CallId, List<CommandReply> Replies, int Index)
    {
        public ToolResult Result => new(CallId, !Replies[Index].IsError ? ToolOutcome.Succeeded : Replies[Index].Allowed ? ToolOutcome.Failed : ToolOutcome.Denied, Replies[Index].Text, 0);
    }

    /// <summary>Does something with the host at this point of the turn (records its process, forgets it).</summary>
    public FakeTurn Host(Func<ITurnHost, CancellationToken, Task> act)
    {
        _steps.Add(act);
        return this;
    }

    /// <summary>
    /// Emits <paramref name="providerEvent"/> even when the turn has been stopped by then: a real adapter can have read the
    /// CLI's last line already when a stop lands (review 0001, 3b n5).
    /// </summary>
    public FakeTurn EmitEvenIfStopped(ProviderEvent providerEvent)
    {
        _steps.Add(new EvenIfStopped(providerEvent));
        return this;
    }

    internal sealed record EvenIfStopped(ProviderEvent Event);

    internal sealed class SessionMarker
    {
        public static SessionMarker Instance { get; } = new();
    }
}

/// <summary>
/// One permission request a scripted turn makes of the host (feature 0003, section 8.3). <see cref="GiveUp"/> is the
/// runtime that stops waiting (<c>notifications/cancelled</c>).
/// </summary>
public sealed class FakeAsk(PermissionRequest request) : IDisposable
{
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<PermissionDecision> _decided = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _runtime = new();

    public PermissionRequest Request => request;

    /// <summary>Completes when the request has been handed to the host.</summary>
    public Task Asked => _asked.Task;

    /// <summary>The host's answer; cancelled when the runtime gave up or the turn was cancelled while it waited.</summary>
    public Task<PermissionDecision> Decided => _decided.Task;

    /// <summary>A command request: Bash, Runs, the command as its target and in its input.</summary>
    public static FakeAsk Command(string callId, string command, string? reason = null, PermissionFlags flags = PermissionFlags.None) =>
        new(new PermissionRequest(
            callId, "Bash", ToolEffect.Runs, command, "{\"command\":\"" + System.Text.Json.JsonEncodedText.Encode(command) + "\"}", ToolVerdict.Allowed, command, reason, flags));

    public void GiveUp() => _runtime.Cancel();

    public void Dispose() => _runtime.Dispose();

    internal async Task RunAsync(ITurnHost host, CancellationToken turn)
    {
        _asked.TrySetResult();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(turn, _runtime.Token);
        try
        {
            _decided.TrySetResult(await host.RequestPermissionAsync(request, linked.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!turn.IsCancellationRequested)
        {
            _decided.TrySetCanceled(turn);
        }
        catch (OperationCanceledException)
        {
            _decided.TrySetCanceled(turn);
            throw;
        }
    }
}

/// <summary>
/// The provider the engine's tests run against (ADR 0014): it plays a script of provider events and records
/// what it was asked. Like a real adapter it reads the credential through the host at the start of a turn,
/// writes a file where its runtime would, and removes those files when told to delete a thread's data.
/// </summary>
public sealed class FakeProvider : IProvider
{
    public const string TranscriptFileName = "transcript.jsonl";

    /// <summary>Where the fake runtime is "found" on PATH; under <see cref="HomeDirectory"/>, so the card shows it with <c>~</c>.</summary>
    public const string FoundPath = "/home/someone/.local/bin/fake";

    /// <summary>The file the found path links to.</summary>
    public const string TargetPath = "/home/someone/.local/share/fake/versions/1.0.0";

    /// <summary>The home folder a head would hand the engine; a made-up one.</summary>
    public const string HomeDirectory = "/home/someone";

    public const string TestedVersion = "1.0.0";

    /// <summary>The fake's words for the project files a Blocked version would load (DQ-56).</summary>
    public const string ProjectFilesWords = "fake files (FAKE.md, settings)";

    /// <summary>The one preflight code the fake says no check again can pass (DQ-56).</summary>
    public const string BlockingPreflightCode = "preflight_fake_blocked";

    /// <summary>The one preflight code the fake says means only that its run left a file it doesn't expect (feature 0017).</summary>
    public const string UnexpectedFileCode = "preflight_fake_unexpected_file";

    private readonly Lock _gate = new();
    private readonly Queue<FakeTurn> _turns = new();
    private readonly List<TurnRequest> _requests = [];
    private readonly List<(int Count, TaskCompletionSource Reached)> _requestWaiters = [];
    private readonly List<int> _runningAtDeletion = [];
    private readonly List<SessionDataRef> _deleted = [];
    private readonly List<SessionDataRef> _tidied = [];
    private readonly FakeCredentialScheme _scheme = new();
    private readonly List<RuntimePin> _preflights = [];
    private int _running;
    private int _resolveCalls;
    private int _checkCalls;

    public ProviderId Id { get; } = new("fake");

    public string DisplayName => "Fake Provider";

    public ProviderCapabilities Capabilities { get; } = new(ExecutesTools: false, StructuredOutput: true, Resume: true, StreamsToolOutput: false, ReportsExitCodes: false, StreamsThinkingText: false);

    public ICredentialScheme Credentials => _scheme;

    public CredentialKind CredentialKind => _scheme.Kinds[0];

    public string RuntimeName => "Fake Runtime";

    public string AccountName => "Fake Account";

    /// <summary>The tool names it knows; by default all Core may grant.</summary>
    public IReadOnlyCollection<string> KnownToolNames { get; set; } = [.. ScratchpadPolicy.Tools, ScratchpadPolicy.CheckTool];

    /// <summary>What the next "Check again" (or the first start) finds. Defaults to a tested pin.</summary>
    public RuntimeResolution Resolution { get; set; } = Resolved(Pin());

    /// <summary>What CheckRuntime answers: null when the pinned file is as it was, or a refusal code.</summary>
    public string? CheckResult { get; set; }

    /// <summary>Called as the pinned file is checked again, before the answer; one that waits holds back what the answer changes.</summary>
    public Action? CheckStarted { get; set; }

    /// <summary>What the next preflight answers: by default a pass that included the worktree canary run.</summary>
    public PreflightResult PreflightResult { get; set; } = new(Passed: true, Code: null, WorktreeIsolationChecked: true);

    /// <summary>Called as each preflight starts, before it answers.</summary>
    public Action? PreflightStarted { get; set; }

    /// <summary>Set to make a preflight wait until the test lets it go on.</summary>
    public TurnGate? PreflightGate { get; set; }

    /// <summary>The versions IsTestedVersion accepts.</summary>
    public ISet<string> TestedVersions { get; } = new HashSet<string>(StringComparer.Ordinal) { TestedVersion };

    public int RuntimeContractVersion { get; set; } = 2;

    string? IProvider.TestedVersion => TestedVersion;

    string? IProvider.RuntimeProjectFiles => ProjectFilesWords;

    /// <summary>Set to make the fake also call its unexpected-file code blocking (reviewer Minor, feature 0017).</summary>
    public bool UnexpectedFileBlocks { get; set; }

    bool IProvider.PreflightBlocks(string code) => code == BlockingPreflightCode || (UnexpectedFileBlocks && code == UnexpectedFileCode);

    bool IProvider.PreflightLeftUnexpectedFile(string code) => code == UnexpectedFileCode;

    /// <summary>PATH searches, each with its one version run.</summary>
    public int ResolveCalls => Volatile.Read(ref _resolveCalls);

    /// <summary>Re-reads of the pinned file's identity. They start nothing.</summary>
    public int CheckCalls => Volatile.Read(ref _checkCalls);

    /// <summary>The pin each preflight ran against, in order.</summary>
    public IReadOnlyList<RuntimePin> Preflights
    {
        get
        {
            lock (_gate)
            {
                return [.. _preflights];
            }
        }
    }

    /// <summary>Every process a real adapter would have started: the version run of each resolution, each preflight, each turn (AC-5).</summary>
    public int Spawns
    {
        get
        {
            lock (_gate)
            {
                return _resolveCalls + _preflights.Count + _requests.Count;
            }
        }
    }

    /// <summary>A folder standing in for the runtime's temp root, where a real one writes outside its state folder.</summary>
    public string? TempRoot { get; set; }

    /// <summary>Set to make deletion of the runtime's files do nothing, to prove a test notices.</summary>
    public bool SkipsDeletion { get; set; }

    /// <summary>
    /// When set, a cancelled turn does not end until this completes, as an adapter stopping its process waits for it
    /// (feature 0014: held by the test, not a length of time). <see cref="RunningTurns"/> counts the turn until then, and
    /// <see cref="StopReached"/> completes when the stop has started waiting.
    /// </summary>
    public Task? StopHold { get; set; }

    /// <summary>Completes when a cancelled turn has reached <see cref="StopHold"/> and waits there.</summary>
    public TaskCompletionSource StopReached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What a cancelled turn ends with in place of the cancellation, as the adapter does after a breach seen while it stopped.</summary>
    public Exception? StopException { get; set; }

    /// <summary>Set to make deletion of the runtime's files fail with this, as a file still held by a dying process would.</summary>
    public Exception? DeletionFailure { get; set; }

    /// <summary>Set to make deletion of the runtime's files stop before it removes anything, until the gate is released.</summary>
    public TurnGate? DeletionGate { get; set; }

    public IReadOnlyList<TurnRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    public IReadOnlyList<SessionDataRef> Deleted
    {
        get
        {
            lock (_gate)
            {
                return [.. _deleted];
            }
        }
    }

    /// <summary>Every thread the provider was asked to tidy before a caught-up snapshot (feature 0005, section 6.2), in order.</summary>
    public IReadOnlyList<SessionDataRef> Tidied
    {
        get
        {
            lock (_gate)
            {
                return [.. _tidied];
            }
        }
    }

    /// <summary>What a tidy-up does to the folder, standing for the adapter removing its runtime's leftovers; or what it throws.</summary>
    public Action<SessionDataRef>? OnTidy { get; set; }

    public Task TidyAsync(SessionDataRef data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_gate)
        {
            _tidied.Add(data);
        }

        OnTidy?.Invoke(data);
        return Task.CompletedTask;
    }

    /// <summary>For each call to delete a thread's files, how many turns had not finished stopping when it was made. A thread's files must not go while its process may still be writing them.</summary>
    public IReadOnlyList<int> TurnsRunningAtDeletion
    {
        get
        {
            lock (_gate)
            {
                return [.. _runningAtDeletion];
            }
        }
    }

    /// <summary>Turns whose stream is open now. Zero once a cancelled turn's enumerator has ended.</summary>
    public int RunningTurns => Volatile.Read(ref _running);

    /// <summary>Completes when the provider has been asked for its <paramref name="count"/>th turn. A test waits on this, not on a clock.</summary>
    public Task RequestedAsync(int count)
    {
        lock (_gate)
        {
            if (_requests.Count >= count)
            {
                return Task.CompletedTask;
            }

            TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _requestWaiters.Add((count, reached));
            return reached.Task;
        }
    }

    public void Enqueue(FakeTurn turn)
    {
        lock (_gate)
        {
            _turns.Enqueue(turn);
        }
    }

    /// <summary>The small model a call such as the commit message draft runs on (feature 0020, AC-4).</summary>
    public string? SmallModelAlias { get; set; } = "fake-small";

    private readonly List<TitleRequest> _titleRequests = [];

    /// <summary>
    /// What a title call does (feature 0029): given the request, the host and the call's token, its reply. Null, the default: the
    /// fake has no title operation, as a provider without one, and every thread keeps its first-line title. A handler that awaits
    /// the token stands for a call still running; one that throws for the adapter's own failure.
    /// </summary>
    public Func<TitleRequest, ITurnHost, CancellationToken, Task<TitleReply?>>? Titles { get; set; }

    /// <summary>Every title call made while <see cref="Titles"/> was set, in order.</summary>
    public IReadOnlyList<TitleRequest> TitleRequests
    {
        get
        {
            lock (_gate)
            {
                return [.. _titleRequests];
            }
        }
    }

    public Task<TitleReply?> TitleAsync(TitleRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Titles is not { } titles)
        {
            return Task.FromResult<TitleReply?>(null);
        }

        lock (_gate)
        {
            _titleRequests.Add(request);
        }

        // As the adapter does, it makes the folders it is named and writes there what its runtime would.
        Directory.CreateDirectory(request.WorkingDirectory);
        Directory.CreateDirectory(request.ProviderStateDirectory);
        File.AppendAllText(Path.Combine(request.ProviderStateDirectory, TranscriptFileName), request.Message + "\n");
        return titles(request, host, cancellationToken);
    }

    private readonly List<CheckRequest> _checkRequests = [];

    /// <summary>What it says of its check call (feature 0046); null, the default, for a provider that can't answer approvals.</summary>
    public CheckerSupport? Checker { get; set; }

    /// <summary>What a check does, as <see cref="Titles"/> for a title call; null has no such operation.</summary>
    public Func<CheckRequest, ITurnHost, CancellationToken, Task<CheckReply?>>? Checks { get; set; }

    /// <summary>Every check made while <see cref="Checks"/> was set, in order.</summary>
    public IReadOnlyList<CheckRequest> CheckRequests
    {
        get
        {
            lock (_gate)
            {
                return [.. _checkRequests];
            }
        }
    }

    public Task<CheckReply?> CheckAsync(CheckRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Checks is not { } checks)
        {
            return Task.FromResult<CheckReply?>(null);
        }

        lock (_gate)
        {
            _checkRequests.Add(request);
        }

        // As the adapter does, it makes the folders it is named and writes there what its runtime would.
        Directory.CreateDirectory(request.WorkingDirectory);
        Directory.CreateDirectory(request.ProviderStateDirectory);
        File.AppendAllText(Path.Combine(request.ProviderStateDirectory, TranscriptFileName), request.Message + "\n");
        return checks(request, host, cancellationToken);
    }

    /// <summary>The models it lists.</summary>
    public IReadOnlyList<ModelInfo> Models { get; set; } = [new ModelInfo("fake-large", IsDefault: false), new ModelInfo("fake-default", IsDefault: true)];

    /// <summary>When set, <see cref="ModelsAsync"/> throws it: the CLI missing, not yet checked, or a script refused.</summary>
    public Exception? ModelsFailure { get; set; }

    /// <summary>How many times the model list was read.</summary>
    public int ModelsReads => Volatile.Read(ref _modelsReads);

    private int _modelsReads;

    /// <summary>
    /// Set to make a read of the model list wait there: an agent that names a model is held as it is loaded. It answers a
    /// cancelled read only once released, as a read stuck on a disk would.
    /// </summary>
    public TurnGate? ModelsGate { get; set; }

    public async Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _modelsReads);
        if (ModelsGate is TurnGate gate)
        {
            await gate.EnterAsync(CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }

        return ModelsFailure is Exception failure
            ? throw failure
            : Models;
    }

    /// <summary>A pin as a resolution would make it; <paramref name="inode"/> tells two pins apart.</summary>
    public static RuntimePin Pin(string version = TestedVersion, ulong inode = 4242, string foundPath = FoundPath, string targetPath = TargetPath) =>
        new(foundPath, targetPath, Device: 2049, inode, Size: 1_000_000, ModifiedUnixMs: 1_760_000_000_000, version, ResolvedAt: 1_760_000_000_000);

    public static RuntimeResolution Resolved(RuntimePin pin) => new(pin, RefusedCode: null, pin.FoundPath, pin.ResolvedPath, pin.Version);

    public static RuntimeResolution Refused(string code, string? version = null) =>
        new(Pin: null, code, code == "runtime_missing" ? null : FoundPath, code == "runtime_missing" ? null : TargetPath, version);

    public bool IsTestedVersion(string version) => TestedVersions.Contains(version);

    public Task<RuntimeResolution> ResolveRuntimeAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _resolveCalls);
        return Task.FromResult(Resolution);
    }

    public string? CheckRuntime(RuntimePin pin)
    {
        Interlocked.Increment(ref _checkCalls);
        CheckStarted?.Invoke();
        return CheckResult;
    }

    public async Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _preflights.Add(pin);
        }

        PreflightStarted?.Invoke();
        if (PreflightGate is TurnGate gate)
        {
            await gate.EnterAsync(cancellationToken).ConfigureAwait(false);
        }

        return PreflightResult;
    }

    public IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        if (!request.GrantedTools.All(tool => tool == ScratchpadPolicy.CheckTool || ScratchpadPolicy.Tools.Contains(tool, StringComparer.Ordinal)) || request.GrantedTools.Distinct(StringComparer.Ordinal).Count() != request.GrantedTools.Count)
        {
            // As the adapter does from spawn contract 10 (feature 0007, section 4): any subset of Core's tools, each once.
            throw new NotSupportedException("The fake provider accepts only a subset of Core's tools.");
        }

        return StopException is null ? PlayAsync(request, host, cancellationToken) : EndsStoppedWithAsync(PlayAsync(request, host, cancellationToken), StopException, cancellationToken);
    }

    /// <summary>The turn, whose cancellation ends with <paramref name="stopped"/> instead, as the adapter's after a breach while it stopped.</summary>
    private static async IAsyncEnumerable<ProviderEvent> EndsStoppedWithAsync(IAsyncEnumerable<ProviderEvent> turn, Exception stopped, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using IAsyncEnumerator<ProviderEvent> events = turn.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            bool more;
            try
            {
                more = await events.MoveNextAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw stopped;
            }

            if (!more)
            {
                yield break;
            }

            yield return events.Current;
        }
    }

    public async Task DeleteSessionDataAsync(SessionDataRef data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_gate)
        {
            _deleted.Add(data);
            _runningAtDeletion.Add(RunningTurns);
        }

        if (DeletionGate is TurnGate gate)
        {
            await gate.EnterAsync(cancellationToken).ConfigureAwait(false);
        }

        if (DeletionFailure is Exception failure)
        {
            throw failure;
        }

        if (SkipsDeletion)
        {
            return;
        }

        if (Directory.Exists(data.ProviderStateDirectory))
        {
            Directory.Delete(data.ProviderStateDirectory, recursive: true);
        }

        if (TempRoot is not null && Directory.Exists(TempRoot))
        {
            foreach (string folder in Directory.EnumerateDirectories(TempRoot).Where(folder => Path.GetFileName(folder).Contains(data.ThreadKey, StringComparison.Ordinal)))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private async IAsyncEnumerable<ProviderEvent> PlayAsync(TurnRequest request, ITurnHost host, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        FakeTurn? turn;
        lock (_gate)
        {
            _requests.Add(request);
            _turns.TryDequeue(out turn);
            for (int index = _requestWaiters.Count - 1; index >= 0; index--)
            {
                if (_requests.Count >= _requestWaiters[index].Count)
                {
                    _requestWaiters[index].Reached.TrySetResult();
                    _requestWaiters.RemoveAt(index);
                }
            }
        }

        Interlocked.Increment(ref _running);
        try
        {
            SecretReadResult credential = await host.ReadCredentialAsync(request.Credential, cancellationToken).ConfigureAwait(false);
            if (credential is not SecretFound found)
            {
                yield return credential is SecretNotFound
                    ? new TurnFailed(RunErrorKind.CredentialMissing, Retryable: false, RetryAfter: null, "credential_missing")
                    : new TurnFailed(RunErrorKind.SecretStoreUnavailable, Retryable: false, RetryAfter: null, "secret_store_unavailable");
                yield break;
            }

            WriteRuntimeFiles(request, found.Value);
            foreach (object step in (turn ?? FakeTurn.Reply("ok")).Steps)
            {
                switch (step)
                {
                    case TurnGate gate:
                        await gate.EnterAsync(cancellationToken).ConfigureAwait(false);
                        break;
                    case FakeAsk[] asks:
                        await Task.WhenAll(asks.Select(ask => ask.RunAsync(host, cancellationToken))).ConfigureAwait(false);
                        break;
                    case Func<ITurnHost, CancellationToken, Task> act:
                        await act(host, cancellationToken).ConfigureAwait(false);
                        break;
                    case FakeTurn.EvenIfStopped late:
                        yield return late.Event;
                        break;
                    case FakeTurn.FromReply answered:
                        yield return answered.Result;
                        break;
                    case FakeTurn.SessionMarker:
                        yield return new SessionStarted(request.Session is ResumeSession resumed ? resumed.Handle : ((NewSession)request.Session).Id.ToString(), request.Runtime?.Version ?? string.Empty);
                        break;
                    default:
                        cancellationToken.ThrowIfCancellationRequested();
                        yield return (ProviderEvent)step;
                        break;
                }
            }
        }
        finally
        {
            // A real adapter does not end the moment it is cancelled: it asks its process to stop and waits
            // for it. A fake that ended at once hid a turn being reported as over while that was still going on.
            if (cancellationToken.IsCancellationRequested && StopHold is { } stopping)
            {
                StopReached.TrySetResult();
                await stopping.ConfigureAwait(false);
            }

            Interlocked.Decrement(ref _running);
        }
    }

    /// <summary>What a runtime leaves behind: a transcript holding the user's text in its state folder, and a folder under the temp root.</summary>
    private void WriteRuntimeFiles(TurnRequest request, SecretText credential)
    {
        _ = credential;
        Directory.CreateDirectory(request.ProviderStateDirectory);
        File.AppendAllText(Path.Combine(request.ProviderStateDirectory, TranscriptFileName), request.UserMessage + "\n");
        if (TempRoot is not null)
        {
            string folder = Path.Combine(TempRoot, "-" + Path.GetFileName(request.WorkingDirectory) + "-tasks");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "task.output"), request.UserMessage + "\n");
        }
    }

    private sealed class FakeCredentialScheme : ICredentialScheme
    {
        public IReadOnlyList<CredentialKind> Kinds { get; } = [new CredentialKind("fake-token", "Fake token", "Paste the fake token", new SecretKey("fake-token", "default"), "fake setup")];

        public CredentialShape Check(CredentialKind kind, SecretText value) =>
            value.IsEmpty ? CredentialShape.Empty : value.Reveal().Contains(' ', StringComparison.Ordinal) ? CredentialShape.Malformed : CredentialShape.Ok;
    }
}
