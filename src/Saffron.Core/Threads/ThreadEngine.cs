using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Bridge;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Notifications;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Text;
using Saffron.Core.Timing;
using Saffron.Core.Workflows;
using Saffron.Core.Workspace;

namespace Saffron.Core.Threads;

/// <summary>
/// The thread service (feature brief 0001, sections 1 to 3): creates a thread with its first message, runs
/// one turn at a time against the provider, writes the events, checkpoints streaming text, and tells each
/// observer what changed. A thread's state changes only on its own turn task or under its lock.
/// </summary>
internal sealed partial class ThreadEngine(
    IAppPaths paths, IThreadStore store, BlobStore blobs, IProvider provider, ISecretStore secrets, ProviderSettingsService settings,
    ThreadCatalog catalog, EngineLifecycle lifecycle, TimeProvider time, IBridgeHub hub, IProcessInspector processes, IUserNotifier notifier,
    Projects.ProjectService projects, Git.IGitTool git, Changes.SnapshotRecorder recorder, Changes.ChangesOptions changes, Commands.CommandRunner commands, string? homeDirectory,
    Hosting.MachineNotices notices, Definitions.IYamlReader yaml, ILogger<ThreadEngine> logger) : IThreadService
{
    public const string ScratchpadLabel = "Scratchpad";

    /// <summary>Where a turn says it has begun to wait, for tests (feature 0014).</summary>
    public Hosting.EngineSignals Signals { get; init; } = new();

    /// <summary>Reads replies as Markdown (feature 0041).</summary>
    private ReplyReader Replies => field ??= new ReplyReader(NewSplitter, type => ReplyShownAsText(logger, type));

    /// <summary>What cuts a reply into blocks: <see cref="Hosting.EngineOptions.NewSplitter"/>.</summary>
    public Func<IBlockSplitter> NewSplitter { get; init; } = static () => new BlockSplitter();

    /// <summary>Which threads work and which wait (feature 0037): every thread's state keeps it.</summary>
    public required RunSlots Slots { get; init; }

    /// <summary>Looks at a worktree's folder without following a link, before a step in it (feature 0037, infosec L-1).</summary>
    public required IFileIdentityReader Files { get; init; }

    /// <summary>The running cap, whose change may start queued threads (feature 0037, AC-8).</summary>
    public required RunSettingsService SavedRunSettings { get; init; }

    /// <summary>How long a workflow's run step may run (feature 0016, section 6): <see cref="Hosting.EngineOptions.RunStepTimeout"/>.</summary>
    public TimeSpan RunStepTimeout { get; init; } = Commands.CommandRunner.LongestTimeout;

    private const string AgentName = "assistant";
    private const string AgentChipId = "agent";
    private const string ModelChipId = "model";
    private const string PermissionsChipId = ComposerChipIds.Permissions;
    private const int TitleLength = 60;

    /// <summary>X-5: what a Retry sends when the thread has a session and the user gave no note.</summary>
    public const string RetryText = "Continue from where you stopped. Your last tool call may already have run: check before repeating a change.";

    /// <summary>The most tool calls of one step read back at start; far past what one turn makes.</summary>
    private const int MaxCallsInAStep = 10_000;

    private const int UserMessagePage = 50;

    /// <summary>Kinds the failure card never offers Retry for (section 5.2): it offers Open Providers.</summary>
    private static readonly HashSet<RunErrorKind> NotRetryable =
        [RunErrorKind.CredentialRejected, RunErrorKind.RuntimeIncompatible, RunErrorKind.RuntimeNotTrusted, RunErrorKind.ModelUnavailable, RunErrorKind.FolderUnsafe, RunErrorKind.RuntimeManaged,
         RunErrorKind.SandboxUnavailable, RunErrorKind.WorkspaceMissing, RunErrorKind.SandboxCheckoutGit, RunErrorKind.AgentCopyUnreadable,
         RunErrorKind.WorkflowCopyUnreadable];

    /// <summary>The error event's code when a thread's copy of its agent cannot be read (review 0001, 3a M-1).</summary>
    private const string AgentCopyUnreadableCode = "agent_copy_unreadable";

    private static readonly DeletionPrompt NoWorktree = new(HasWorktree: false, Branch: null, UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true, BaseBranch: null);

    /// <summary>A checkpoint of streaming text at most this long after text arrived; with the store's batch window it is the 250 ms of ADR 0011.</summary>
    private static readonly TimeSpan CheckpointInterval = TimeSpan.FromMilliseconds(200);

    private abstract record TurnEnd;

    /// <param name="Output">The provider's structured result, raw, when it sent one (feature 0008).</param>
    /// <param name="Returned">The result once checked against the agent's declaration, its fields in declaration order.</param>
    private sealed record Completed(string? Output = null, JsonElement? Returned = null) : TurnEnd
    {
        /// <summary>Feature 0035, AC-3: the step Saffron began was passed over, with this reason (<see cref="SkipReasons"/>); null when it ran.</summary>
        public string? Skipped { get; init; }
    }

    /// <summary>
    /// Feature 0035, AC-1: a <c>publish</c> step that has something to publish holds the thread at <c>needs_you</c>
    /// (<c>held_publish</c>) with its step open; the user's answer in the Commit panel ends it.
    /// </summary>
    private sealed record HeldAtPublish : TurnEnd;

    private sealed record Stopped : TurnEnd;

    /// <param name="ForgetSession">The provider's session must not be resumed: its handle is cleared in the same transaction as the failure.</param>
    /// <param name="Problems">For <see cref="RunErrorKind.OutputInvalid"/>: why the second reply did not match (feature 0008, AC-4).</param>
    private sealed record Failed(RunErrorKind Kind, bool Retryable, DateTimeOffset? RetryAfter, string Code, bool ForgetSession = false, IReadOnlyList<string>? Problems = null) : TurnEnd;

    /// <summary>Loads the threads, and ends as failed and retryable whatever was running when the app last died (section 3.3).</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        // A preview of a package or a clone held when the app last stopped is gone with it (feature 0012, section 1).
        DropEveryScratch();
        IReadOnlyList<ThreadRecord> records = await store.ReadThreadsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<InFlightMessage> inFlight = await store.ReadInFlightAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<string, long> highest = await store.ReadHighestSeqAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<string, PullRequestRecord> pullRequests = (await store.ReadPullRequestsAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(row => row.ThreadId, StringComparer.Ordinal);
        List<(ThreadEntry Entry, DateTimeOffset UpdatedAt)> entries = [];
        int recovered = 0;
        foreach (ThreadRecord record in records)
        {
            long last = highest.GetValueOrDefault(record.Id);
            ThreadEntry entry = new(record.Id, record.Title, record.CreatedAt, Slots)
            {
                ProjectId = record.ProjectId,
                Workspace = record.ProjectId is null ? null : await store.ReadWorkspaceAsync(record.Id, cancellationToken).ConfigureAwait(false),
                State = record.State,
                Reason = record.Reason,
                ModelAlias = record.ModelAlias,
                ProviderId = record.ProviderId,
                Session = record.ProviderSession,
                TitleSource = record.TitleSource,
                Notification = Notifications.NotificationSlots.EarlierRun,
                NextSeq = last + 1,
                LastEventSeq = last,
                LastAnswerSeq = last,
                LatestActivity = record.UpdatedAt,
            };
            // Feature 0034, AC-4 (feature 0023, infosec L-3): the commands it took when it started, never the project's as they are now.
            WorkflowThreadRecord? workflow = await store.ReadWorkflowThreadAsync(record.Id, cancellationToken).ConfigureAwait(false);
            entry.CommandSet = await StoredCommandSetAsync(record, workflow, cancellationToken).ConfigureAwait(false);

            // Feature 0013, section 3: a thread with a workflow row is a workflow thread whatever else it has, and never the assistant.
            if (workflow is not null)
            {
                await ApplyWorkflowAsync(entry, workflow, cancellationToken).ConfigureAwait(false);
            }
            else if (await store.ReadThreadCopyAsync(record.Id, cancellationToken).ConfigureAwait(false) is ThreadCopyRecord copy)
            {
                ApplyCopy(entry, copy);
            }
            else
            {
                entry.AssistantSkills = AssistantSkillsFrom(record.Id, await store.ReadAssistantSkillsAsync(record.Id, cancellationToken).ConfigureAwait(false));
            }

            // Feature 0036: its pull request, the line its last wait ended with, and why its watch kept everything.
            if (pullRequests.TryGetValue(record.Id, out PullRequestRecord? pullRequest))
            {
                await LoadPullRequestAsync(entry, pullRequest, cancellationToken).ConfigureAwait(false);
            }

            // Feature 0031, AC-6: the allowances the user gave it and has not withdrawn.
            entry.Allowances.UnionWith(await store.ReadAllowancesAsync(record.Id, cancellationToken).ConfigureAwait(false));

            // Feature 0046, AC-1: whether the user turned the checker on in it, and with which model.
            entry.Checker = await CheckerAtLoadAsync(record.Id, cancellationToken).ConfigureAwait(false);

            // Feature 0039, AC-8 and AC-18: the connections' tools it allows, and the calls of them that were cut off.
            foreach ((ConnectionToolKey key, string definition) in await store.ReadConnectionAllowancesAsync(record.Id, cancellationToken).ConfigureAwait(false))
            {
                entry.ConnectionAllowances[key] = definition;
            }

            foreach ((long callSeq, ConnectionToolKey key) in await store.ReadConnectionCallsAsync(record.Id, cancellationToken).ConfigureAwait(false))
            {
                entry.CutOffConnectionCalls[callSeq] = key;
            }

            List<InFlightMessage> cutOff = [.. inFlight.Where(message => message.ThreadId == record.Id)];
            // Feature 0016, section 4: a loop whose rounds ran out waits for its answer across a restart; nothing was running.
            // Infosec L-1 of streams A and B: its card is rebuilt only from the request an answer names, as a gate's is.
            bool awaitsRounds = record is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.RoundsExhausted } && entry.Workflow is { AwaitsRounds: true } && cutOff.Count == 0
                && await LoadRoundsAsync(entry, cancellationToken).ConfigureAwait(false);

            // Feature 0034, AC-7: the acceptance card waits for its answer across a restart, with its card again.
            bool awaitsCommands = record is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.Gate } && cutOff.Count == 0
                && await LoadCommandsQuestionAsync(entry, cancellationToken).ConfigureAwait(false);

            // Section 5: a gate waits for its answer across a restart too, with its card again.
            bool awaitsGate = !awaitsCommands && record is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.Gate } && cutOff.Count == 0
                && await LoadGateAsync(entry, cancellationToken).ConfigureAwait(false);

            // Feature 0035, AC-2: a publish step holds the thread across a restart; its open step is read again from the store.
            bool awaitsPublish = record is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.HeldPublish } && cutOff.Count == 0
                && await LoadPublishAsync(entry, cancellationToken).ConfigureAwait(false);
            if (cutOff.Count > 0 || record.State is ThreadState.Working || (record.State is ThreadState.NeedsYou && !awaitsRounds && !awaitsGate && !awaitsCommands && !awaitsPublish))
            {
                await RecoverAsync(entry, cutOff, cancellationToken).ConfigureAwait(false);
                recovered++;
            }
            else if (record.State == ThreadState.Failed)
            {
                // The card is a projection of the events, so it is there again after a restart (section 5.2).
                entry.Failure = await FailureFromStoreAsync(entry.Id, entry.Agent, cancellationToken).ConfigureAwait(false);
                if (entry.Failure is { Kind: RunErrorKind.WorkflowCopyUnreadable } && FailedAt(entry) != QuestionPlace.None)
                {
                    // Issue #76: an earlier build could not read the copy, and this one can.
                    entry.Failure = entry.Failure with { CanRetry = true };
                }
            }

            else if (record is { State: ThreadState.Stopped, Reason: ThreadStateReason.None })
            {
                entry.StoppedByUser = await StoppedByUserAsync(record.Id, cancellationToken).ConfigureAwait(false);
            }

            // After the recovery, whose step_finished is the end a snapshot may still be owed for (feature 0005, section 6.1).
            await LoadSnapshotsAsync(entry, cancellationToken).ConfigureAwait(false);

            // Feature 0034, AC-7: a thread held by the card at its start has not run: its first turn's snapshot is still the baseline.
            // Feature 0037, AC-2: nor has one that is queued.
            entry.AwaitsBaseline = (awaitsCommands || record.State == ThreadState.Queued) && entry.Snapshots.Count == 0;
            entries.Add((entry, record.UpdatedAt));
        }

        // Newest first: a Scratchpad thread by its latest activity (DQ-19), a project's by when it was made.
        entries.Reverse();
        catalog.Load(entries.OrderByDescending(loaded => loaded.Entry.ProjectId is null ? loaded.UpdatedAt : loaded.Entry.CreatedAt).Select(loaded => loaded.Entry));

        // The owner, 2026-12-22 (AC-18): what was queued when Saffron last closed waits for the user. Worked out from the store at each
        // launch, with nothing kept of its own, so it is the same after a crash, and again if Saffron is closed without a Resume.
        if (Slots.PauseQueued() is > 0 and int paused)
        {
            QueuePaused(logger, paused);
        }

        await ForgetGoneConnectionsAsync(cancellationToken).ConfigureAwait(false);
        settings.Changed += OnSettingsChanged;
        if (Registries is not null)
        {
            Registries.Changed += OnRegistriesChanged;
        }

        Slots.Changed += OnSlotsChanged;
        Slots.Freed += WakeQueue;
        SavedRunSettings.CapChanged += OnCapChanged;
        SavedRunSettings.NotificationsTurnedOff += WithdrawNotifications;
        if (recovered > 0)
        {
            Recovered(logger, recovered);
        }
    }

    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, CancellationToken cancellationToken) =>
        StartAsAssistantAsync(source, text, placement: null, checker: null, cancellationToken);

    /// <summary>
    /// Feature 0004, sections 4.1 and 4.2: a project thread in a new worktree or in the project folder. A Scratchpad
    /// placement is only for the Scratchpad, and a project placement only for a project.
    /// </summary>
    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement placement, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(placement);
        return StartAsAssistantAsync(source, text, placement, checker: null, cancellationToken);
    }

    private Task<StartThreadResult> StartAsAssistantAsync(ThreadSource source, string text, Placement? placement, CheckerChoice? checker, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return (source, placement?.Kind) switch
        {
            (ScratchpadSource, WorkspaceKind.Scratchpad or null) => Task.Run(() => StartCoreAsync(source, text, agent: null, cancellationToken, checker: checker), cancellationToken),
            (ProjectSource project, WorkspaceKind.Worktree or WorkspaceKind.Checkout or null) =>
                Task.Run(() => StartProjectOrCancelAsync(project, text, placement, agent: null, cancellationToken, checker: checker), CancellationToken.None),
            _ => throw new ArgumentException("A Scratchpad thread runs in the Scratchpad, and a project thread in a worktree or the project folder.", nameof(placement)),
        };
    }

    public Task<SendBlock> SendAsync(ThreadId thread, string text, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return SendAsync(thread, new UserWords(text, []), cancellationToken);
    }

    public async Task PauseAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ThreadEntry? entry = catalog.Find(thread);
        if (entry is null)
        {
            return;
        }

        ActiveTurn? turn;
        using (entry.Enter())
        {
            turn = entry.Turn;
        }

        if (turn is not null)
        {
            turn.Stop(StopReason.Pause);
            await new Hosting.SignalledAwait(turn.Completion.WaitAsync(cancellationToken), Signals.TurnEndAwaited);
        }
    }

    public Task<SendBlock> RetryAsync(ThreadId thread, string? note, CancellationToken cancellationToken) => RetryAsync(thread, new UserWords(note, []), cancellationToken);

    public Task StopAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ThreadEntry? entry = catalog.Find(thread);
        return entry is null ? Task.CompletedTask : Task.Run(() => StopCoreAsync(entry), cancellationToken);
    }

    /// <summary>Keeps a worktree (feature 0004, section 4.5): a caller that did not ask removes nothing of the user's repository.</summary>
    public Task<DeletionResult> DeleteAsync(ThreadId thread, CancellationToken cancellationToken) => DeleteAsync(thread, WorkspaceRemoval.Keep, cancellationToken);

    /// <summary>Feature 0004, section 4.5: what the delete prompt says. Only a worktree thread has anything to offer.</summary>
    public async Task<DeletionPrompt> DescribeDeletionAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (catalog.Find(thread)?.Workspace is not { Kind: WorkspaceKind.Worktree } workspace)
        {
            return NoWorktree;
        }

        Git.WorktreeFacts facts = await git.InspectAsync(WorktreeOf(workspace), cancellationToken).ConfigureAwait(false);
        return new DeletionPrompt(HasWorktree: true, workspace.Branch, facts.UncommittedChanges, facts.CommitsAhead, facts.RepositoryReachable, workspace.BaseRef, ChangesUnknown: !facts.ChangesChecked, facts.RemovalRefused) { CommitsOnNoBranch = facts.CommitsOnNoBranch, CommitsAheadUnknown = facts.CommitsAheadUnknown, SettingsInProject = facts.SettingsInProject, RefusedSetting = facts.RefusedSetting };
    }

    public Task<DeletionResult> DeleteAsync(ThreadId thread, WorkspaceRemoval removal, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ThreadEntry? entry = catalog.Find(thread);
        return entry is null ? Task.FromResult(DeletionResult.Done) : Task.Run(() => DeleteCoreAsync(entry, removal), cancellationToken);
    }

    public IAsyncEnumerable<ThreadDeltaBatch> ObserveAsync(ThreadId thread, int newestItems, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentOutOfRangeException.ThrowIfNegative(newestItems);
        return ObserveCoreAsync(catalog.Find(thread), newestItems, cancellationToken);
    }

    /// <summary>The most lines of a kept output that are opened: 4 MiB of line ends alone would be 4 million of them.</summary>
    internal const int MostOutputLines = 100_000;

    public async Task<ToolOutput?> ReadToolOutputAsync(ThreadId thread, long callSeq, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return null;
        }

        // Feature 0022, AC-3 and AC-6: only a command call opens; its kept output is its result's, inline or in its blob.
        IReadOnlyList<StoredEvent> calls = await store.ReadEventsAsync(entry.Id, callSeq + 1, 1, [EventKinds.ToolCall], cancellationToken).ConfigureAwait(false);
        if (calls.Count == 0 || calls[0].Seq != callSeq
            || ReadPayload(calls[0].PayloadJson, EventJson.Default.ToolCallPayload) is not ToolCallPayload call)
        {
            return null;
        }

        ToolKind kind = EventProjection.KindOf(call);
        if (kind != ToolKind.Command)
        {
            // Feature 0039, AC-19: a call of a connection's tool opens too.
            return kind == ToolKind.Connection ? await ReadConnectionCallAsync(entry.Id, calls[0], call, cancellationToken).ConfigureAwait(false) : null;
        }

        // Feature 0044: a tab reads its output as soon as its row says the command ended, which is a moment before that is committed.
        await store.FlushAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<StoredEvent> results = await store.ReadByRefAsync(entry.Id, callSeq, callSeq, EventKinds.ToolResult, cancellationToken).ConfigureAwait(false);
        if (results.Count == 0 || ReadPayload(results[^1].PayloadJson, EventJson.Default.ToolResultPayload) is not ToolResultPayload result)
        {
            return null;
        }

        string? text = result.Output ?? (results[^1].BlobRef is string hash ? await blobs.ReadAsync(entry.Id, hash, cancellationToken).ConfigureAwait(false) : null);
        if (text is null)
        {
            return null;
        }

        // Feature 0044, AC-10: read whole, by the reader the live lines came from, so each has the number it had live.
        Commands.StyledOutput output = new(int.MaxValue, MostOutputLines);
        output.Append(text);
        IReadOnlyList<StyledLine> lines = output.Read(complete: true).Lines;
        return new ToolOutput(new Commands.LineTexts(lines), result.OutputTruncated || output.IsCut) { Styled = lines };
    }

    public async Task<ThreadPage> ReadOlderAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return new ThreadPage([], HasOlder: false);
        }

        IReadOnlyList<StoredEvent> stored = await store.ReadEventsAsync(entry.Id, beforeSeq, count + 1, EventKinds.Items, cancellationToken).ConfigureAwait(false);
        bool hasOlder = stored.Count > count;
        List<StoredEvent> page = [.. stored.Skip(hasOlder ? 1 : 0)];
        List<ThreadItem> items = await ItemsAsync(entry.Id, page, beforeSeq - 1, cancellationToken).ConfigureAwait(false);
        lock (entry.Gate)
        {
            ShowOpenRows(items, OpenRows(entry));
        }

        return new ThreadPage(items, hasOlder);
    }

    public async Task<IReadOnlyList<AnsweredRequest>> ReadAnswersAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return [];
        }

        // An answer is shown as it is given, which is a moment before it is committed.
        await store.FlushAsync(cancellationToken).ConfigureAwait(false);
        return AnsweredRequests.Of(await store.ReadEventsAsync(entry.Id, long.MaxValue, int.MaxValue, AnsweredRequests.Kinds, cancellationToken).ConfigureAwait(false));
    }

    public IAsyncEnumerable<EventLogBatch> ObserveEventLogAsync(ThreadId thread, int newestRows, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentOutOfRangeException.ThrowIfNegative(newestRows);
        return ObserveEventLogCoreAsync(catalog.Find(thread), newestRows, cancellationToken);
    }

    public async Task<EventLogPage> ReadOlderEventsAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return new EventLogPage([], HasOlder: false);
        }

        IReadOnlyList<StoredEvent> stored = await store.ReadEventsAsync(entry.Id, beforeSeq, count + 1, [], cancellationToken).ConfigureAwait(false);
        bool hasOlder = stored.Count > count;
        return new EventLogPage([.. stored.Skip(hasOlder ? 1 : 0).Select(EventProjection.ToRow)], hasOlder);
    }

    public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return new ValueTask<SecretReadResult>(secrets.GetAsync(kind.Key, SecretPrompt.Never, cancellationToken));
    }

    /// <summary>A clean quit: every working thread is paused, so nothing is left running and nothing reads as a crash (decision A-11).</summary>
    public async Task PauseAllAsync()
    {
        // Again until nothing is running: a turn that was being started while the first ones were stopping is
        // stopped too. The engine is already marked stopped, so no new call gets in.
        while (true)
        {
            List<Task> stopping = [];
            foreach (ThreadEntry entry in catalog.All())
            {
                using (entry.Enter())
                {
                    // A turn whose task ended without taking itself off the thread (it threw past its end) is not
                    // running: waiting on it again would loop here for ever (re-review of 4a, item 2). It is stopped all
                    // the same, without being waited on, so anything still tied to its cancellation is cancelled on quit
                    // (infosec I-A). No test sees that: such a turn's provider stream has already ended, and nothing the
                    // engine shows reads a turn's token once it has ended.
                    if (entry.Turn is ActiveTurn turn)
                    {
                        turn.Stop(StopReason.Quit);
                        if (!turn.Completion.IsCompleted)
                        {
                            stopping.Add(turn.Completion);
                        }
                    }
                }
            }

            if (stopping.Count == 0)
            {
                break;
            }

            await new Hosting.SignalledAwait(Task.WhenAll(stopping), Signals.TurnEndAwaited);
        }

        // Feature 0029: a title call still out is stopped, and its folders are gone before the store closes.
        await Task.WhenAll(catalog.All().Select(StopNamingAsync)).ConfigureAwait(false);
        await Task.WhenAll(catalog.All().Select(StopCheckingAsync)).ConfigureAwait(false);
    }

    /// <summary>Hands a write to the store. Called under the thread's lock, so writes reach the store in the order their sequence numbers were given, and an observer that takes the lock afterwards and then flushes is behind every one of them. The caller awaits the result after it has let go of the lock.</summary>
    private ValueTask Queue(WriteCommand command) => store.WriteAsync(command, CancellationToken.None);

    /// <summary>
    /// The same, for a caller that must handle a write that fails in one place: what the store throws as it is given the command fails the
    /// write, as what it throws later does. Not for a caller that puts its change back under the lock when the command is refused.
    /// </summary>
    private ValueTask QueueOrFail(WriteCommand command)
    {
#pragma warning disable CA1031 // Nothing is swallowed: whoever awaits the write is thrown it.
        try
        {
            return Queue(command);
        }
        catch (Exception failure)
        {
            return ValueTask.FromException(failure);
        }
#pragma warning restore CA1031
    }

    /// <summary>The store could not write something a run depends on: that run stops as failed (section 3.3).</summary>
    public void OnStoreWriteFailed(StoreWriteFailure failure)
    {
        StoreWriteFailed(logger, failure.ResultCode);
        if (failure.ThreadId is not null && catalog.Find(new ThreadId(failure.ThreadId)) is ThreadEntry entry)
        {
            using (entry.Enter())
            {
                entry.Turn?.Stop(StopReason.StorageFailed);
            }
        }
    }

    public void CompleteObservers()
    {
        foreach (ThreadEntry entry in catalog.All())
        {
            using (entry.Enter())
            {
                foreach (ThreadSubscription subscriber in entry.Subscribers)
                {
                    subscriber.Complete();
                }
            }

            entry.LogRows.CompleteAll();
            entry.StageEvents.CompleteAll();
            entry.ChangeTicks.CompleteAll();
        }
    }

    public ComposerState NewThreadComposer() => new(settings.Block, Chips(AgentName, settings.DefaultModelAlias, agentMenu: true)) { Checker = CheckerSwitchOf(entry: null) };

    private static string TitleOf(string text)
    {
        string firstLine = text.AsSpan().Trim().ToString().Split('\n', 2)[0].Trim();
        return ThreadTitles.Shown(firstLine.Length <= TitleLength ? firstLine : firstLine[..TitleLength]);
    }

    /// <param name="agentMenu">A new thread's chip opens the agent menu (feature 0007, section 5); a started thread's does not.</param>
    private static List<ComposerChip> Chips(string agent, string modelAlias, bool agentMenu) =>
    [
        new ComposerChip(AgentChipId, agent, IsLiteral: false, HasMenu: agentMenu),
        new ComposerChip(ModelChipId, modelAlias, IsLiteral: true, HasMenu: false),

        // DQ-20: every command asks first (feature 0003); there is no other mode to choose yet.
        new ComposerChip(PermissionsChipId, PermissionModes.AskBeforeCommands, IsLiteral: false, HasMenu: false),
    ];

    private ThreadHeader Header(ThreadEntry entry) => new(
        new ThreadId(entry.Id), entry.ShownTitle, Location(entry), entry.State, entry.Reason,
        // Review of stream B, Minor 4: a workflow's own question has no turn to pause; nor has a publish step's hold (feature 0035).
        CanPause: entry.State is ThreadState.Working
            || (entry.State is ThreadState.NeedsYou && entry.Reason is not (ThreadStateReason.Gate or ThreadStateReason.RoundsExhausted or ThreadStateReason.HeldPublish)))
    {
        PublishStep = HeldPublishStep(entry)?.StepId,
        StoppedByUser = entry.StoppedByUser,
    };

    private ComposerState Composer(ThreadEntry entry) => new(
        entry.State switch
        {
            ThreadState.NeedsYou => SendBlock.AwaitingApproval,
            ThreadState.Queued => SendBlock.Queued,
            ThreadState.Working => SendBlock.ThreadBusy,
            // Review of 2720aa5, Major: a run or report step does not need the provider, but it does need its folder.
            _ when OwnStepBlock(entry) is var own && own != SendBlock.None => WorkspaceBlock(entry) is var workspace && workspace != SendBlock.None ? workspace : own,
            _ => settings.Block != SendBlock.None ? settings.Block : WorkspaceBlock(entry),
        },
        Chips(entry.Workflow?.Definition.Name ?? AgentNameOf(entry), entry.ModelAlias, agentMenu: false), QueueBlockOf(entry))
    {
        RetriesOwnStep = OwnStepBlock(entry) != SendBlock.None,

        // Feature 0031, AC-6: what the thread allows, in a fixed order.
        Allowances = [.. Enum.GetValues<ThreadAllowance>().Where(entry.Allowances.Contains)],
        AllowancesNotSaved = [.. Enum.GetValues<ThreadAllowance>().Where(entry.AllowancesNotSaved.Contains)],

        // Feature 0039, AC-8: in the order given.
        ConnectionAllowances = [.. entry.ConnectionAllowances.Keys.Select(ShownAllowance)],
        ConnectionAllowancesNotSaved = [.. entry.ConnectionAllowancesNotSaved.Select(ShownAllowance)],
        Checker = CheckerSwitchOf(entry),
    };

    /// <summary>The failure card; a reply that missed its declared fields twice names the agent, for Open the agent (DQ-86).</summary>
    /// <param name="code">The error's code: a first miss with no session was not asked again (review 0001, 3b n6).</param>
    private static FailureCard Card(RunErrorKind kind, bool retryable, DateTimeOffset? retryAfter, int finished, ThreadAgent? agent, string code) =>
        new(kind, retryable && !NotRetryable.Contains(kind), retryAfter, finished, kind == RunErrorKind.OutputInvalid ? AgentRefOf(agent) : null,
            AskedAgain: code != OutputInvalidNotAskedAgainCode);

    /// <summary>Leaving Failed, for any reason, takes the card away. Called under the thread's lock.</summary>
    private static void ClearFailure(ThreadEntry entry)
    {
        if (entry.Failure is not null)
        {
            entry.Failure = null;
            Post(entry, new FailureChanged(null));
        }
    }

    private static string Snake(string name) => JsonNamingPolicy.SnakeCaseLower.ConvertName(name);

    private static string Outcome(ToolOutcome outcome) => outcome switch
    {
        ToolOutcome.Succeeded => ToolOutcomes.Succeeded,
        ToolOutcome.Denied => ToolOutcomes.Denied,
        _ => ToolOutcomes.Failed,
    };

    /// <summary>The cleaned end of a finished command's output, enough for its tail: past 64 Ki characters, from the first whole line in them.</summary>
    private static string CleanedEnd(string text)
    {
        if (text.Length <= Commands.LiveOutput.Characters)
        {
            return Commands.OutputText.Clean(text, complete: true);
        }

        string end = text[^Commands.LiveOutput.Characters..];
        int lineEnd = end.IndexOf('\n', StringComparison.Ordinal);
        return Commands.OutputText.Clean(lineEnd < 0 ? end : end[(lineEnd + 1)..], complete: true);
    }

    /// <summary>Queues a change for the thread's observers. Everything queued inside one <see cref="ThreadEntry.Enter"/> reaches them together.</summary>
    private static void Post(ThreadEntry entry, ThreadDelta delta) => entry.Outbox.Add(delta);

    /// <summary>A page of item events as rows, with one more read for the results of its calls, wherever they fall (section 4.5, AC-11).</summary>
    /// <param name="lastSeq">The highest seq the page stands for: an agent's returned block after its last item is still the page's.</param>
    private async Task<List<ThreadItem>> ItemsAsync(string threadId, List<StoredEvent> page, long lastSeq, CancellationToken cancellationToken)
    {
        if (page.Count == 0)
        {
            return [];
        }

        IReadOnlyList<StoredEvent> results = page.Any(stored => stored.Kind == EventKinds.ToolCall)
            ? await store.ReadByRefAsync(threadId, page[0].Seq, lastSeq, EventKinds.ToolResult, cancellationToken).ConfigureAwait(false)
            : [];
        List<ThreadItem> items = EventProjection.ToItems(page, results, Replies);
        await FillCommandRunsAsync(threadId, page, items, cancellationToken).ConfigureAwait(false);

        // Feature 0008: a step's returned block is drawn from its step_finished, which is not a paged kind (a step with
        // nothing returned would leave a page short). Each step begins with a message, so a page holds at most one more
        // step end than it has items.
        IReadOnlyList<StoredEvent> ends = await store.ReadEventsAsync(threadId, lastSeq + 1, page.Count + 1, [EventKinds.StepFinished], cancellationToken).ConfigureAwait(false);
        List<ThreadItem> returned = [.. ends.Where(end => end.Seq >= page[0].Seq).Select(EventProjection.ToItem).OfType<ReturnedItem>()];

        // DQ-75: a turn's end whose changes were not recorded is drawn from its snapshot, not a paged kind either. A turn
        // brackets at most two snapshots and the thread's baseline adds two more, and each turn begins with a message.
        IReadOnlyList<StoredEvent> snapshots = await store.ReadEventsAsync(threadId, lastSeq + 1, (2 * page.Count) + 2, [EventKinds.Snapshot], cancellationToken).ConfigureAwait(false);
        returned.AddRange(snapshots.Where(snapshot => snapshot.Seq >= page[0].Seq).Select(EventProjection.ToItem).OfType<ChangesNotRecordedItem>());

        // Feature 0013, section 6: a workflow step's header, from its first step_started, with its outcome.
        returned.AddRange(await HeadersAsync(threadId, page[0].Seq, lastSeq, cancellationToken).ConfigureAwait(false));
        return returned.Count == 0 ? items : [.. items.Concat(returned).OrderBy(item => item.Seq)];
    }

    /// <summary>
    /// Feature 0044: what the page's events alone do not say of its commands: who ran each, from the start of its step, and the whole command when it is in a
    /// blob. A page can begin inside a step, so the last start before it is read too.
    /// </summary>
    private async Task FillCommandRunsAsync(string threadId, List<StoredEvent> page, List<ThreadItem> items, CancellationToken cancellationToken)
    {
        if (!items.Any(item => item is ToolCallItem { Run: not null }))
        {
            return;
        }

        List<StoredEvent> starts = await StepStartsAsync(threadId, page[0].Seq, page[^1].Seq, cancellationToken).ConfigureAwait(false);
        starts.AddRange(await store.ReadEventsAsync(threadId, page[0].Seq, 1, [EventKinds.StepStarted], cancellationToken).ConfigureAwait(false));
        Dictionary<string, StepStartedPayload> byStep = new(StringComparer.Ordinal);
        foreach (StoredEvent start in starts)
        {
            if (start.StepExecutionId is string id && ReadPayload(start.PayloadJson, EventJson.Default.StepStartedPayload) is StepStartedPayload started)
            {
                byStep[id] = started;
            }
        }

        Dictionary<long, StoredEvent> calls = page.Where(stored => stored.Kind == EventKinds.ToolCall).ToDictionary(stored => stored.Seq);
        for (int index = 0; index < items.Count; index++)
        {
            if (items[index] is not ToolCallItem { Run: CommandRun run } call || !calls.TryGetValue(call.Seq, out StoredEvent? stored))
            {
                continue;
            }

            if (stored.BlobRef is string hash && await blobs.ReadAsync(threadId, hash, cancellationToken).ConfigureAwait(false) is string input)
            {
                bool isCut = ReadPayload(stored.PayloadJson, EventJson.Default.ToolCallPayload) is not { InputTruncated: false };
                CommandRun asked = CommandRuns.Asked(input, run.Text, run.Actor, run.ActorName, isCut);
                run = run with { Text = asked.Text, IsWhole = asked.IsWhole, HoldsCodes = asked.HoldsCodes };
            }

            if (stored.StepExecutionId is string step && byStep.TryGetValue(step, out StepStartedPayload? ranIn))
            {
                (CommandActor actor, string? name) = CommandRuns.ActorOf(ranIn);
                run = run with { Actor = actor, ActorName = name };
            }

            items[index] = call with { Run = run };
        }
    }

    /// <summary>Shows an open call's row, and keeps it for whoever opens the thread before the call ends. Under the thread's lock.</summary>
    private static void PostOpenRow(ThreadEntry entry, OpenToolCall open, ToolCallItem row)
    {
        bool isNew = open.Shown is null;
        row = row with { Checker = CheckerNoteOf(entry, open) };
        entry.OpenCalls[open.CallId] = open with { Shown = row };
        Post(entry, isNew ? new ItemsAppended([row]) : new ItemReplaced(row));
    }

    /// <summary>The row of each open call as its observers have it, by its seq. Under the thread's lock.</summary>
    private static Dictionary<long, ToolCallItem> OpenRows(ThreadEntry entry) =>
        entry.OpenCalls.Values.Where(call => call.Shown is not null).ToDictionary(call => call.Seq, call => call.Shown!);

    /// <summary>Puts <paramref name="open"/> in place of the rows with no result yet; one that ended since has it from the store.</summary>
    private static void ShowOpenRows(List<ThreadItem> items, Dictionary<long, ToolCallItem> open)
    {
        for (int index = 0; index < items.Count; index++)
        {
            if (items[index] is ToolCallItem { Status: ToolCallStatus.Running } call && open.TryGetValue(call.Seq, out ToolCallItem? row))
            {
                items[index] = row;
            }
        }
    }

    private void OnSettingsChanged()
    {
        PostComposers(catalog.All());
        catalog.AllRowsChanged.Publish(null);

        // Not a pass owed: the loop looks at whether the change could let a held queue go (feature 0037, AC-4).
        _queueWakes.Writer.TryWrite(true);
    }

    /// <summary>What the checker's switch says a command reaches, in each thread and in a new one's form.</summary>
    private void OnRegistriesChanged()
    {
        PostComposers(catalog.All());
        catalog.WorkingChanged.Publish(true);
    }

    private void PostComposers(IEnumerable<ThreadEntry> threads)
    {
        foreach (ThreadEntry entry in threads)
        {
            using (entry.Enter())
            {
                Post(entry, new ComposerChanged(Composer(entry)));
            }
        }
    }

    /// <summary>An event with the thread's next sequence number. Called under the thread's lock.</summary>
    private StoredEvent NewEvent(ThreadEntry entry, string kind, string payloadJson, string? stepExecutionId, string? blobRef = null, long? refSeq = null)
    {
        StoredEvent stored = new(entry.Id, entry.NextSeq++, stepExecutionId, kind, time.GetUtcNow(), payloadJson, blobRef, refSeq);
        Note(entry, stored);
        if (UnaskedHistory.Counts(stored))
        {
            entry.LastAnswerSeq = stored.Seq;
        }

        return stored;
    }

    private static void Note(ThreadEntry entry, StoredEvent stored)
    {
        entry.LastEventSeq = Math.Max(entry.LastEventSeq, stored.Seq);
        entry.LatestActivity = stored.At;
        entry.LogRows.Publish(EventProjection.ToRow(stored));
        entry.StageEvents.Publish(stored);
    }

    private static string StateChanged(ThreadState from, ThreadState to, ThreadStateReason reason = ThreadStateReason.None) =>
        JsonSerializer.Serialize(new StateChangedPayload(ThreadStateNames.Of(from), ThreadStateNames.Of(to), ThreadStateNames.Of(reason)), EventJson.Default.StateChangedPayload);

    private static string Error(RunErrorKind kind, bool retryable, DateTimeOffset? retryAfter, string code) =>
        JsonSerializer.Serialize(new ErrorPayload(RunErrorNames.Of(kind), retryable, retryAfter?.ToUnixTimeMilliseconds(), code), EventJson.Default.ErrorPayload);

    private static string StepFinished(string outcome) => JsonSerializer.Serialize(new StepFinishedPayload(outcome), EventJson.Default.StepFinishedPayload);

    private async Task RecoverAsync(ThreadEntry entry, List<InFlightMessage> cutOff, CancellationToken cancellationToken)
    {
        StepTools tools = await ReadLastStepToolsAsync(entry.Id, cancellationToken).ConfigureAwait(false);
        List<WriteOp> ops = [];
        string? stepExecutionId = null;
        foreach (InFlightMessage message in cutOff)
        {
            stepExecutionId = message.StepExecutionId;
            string payload = JsonSerializer.Serialize(new MessagePayload(MessageRoles.Agent, message.Text, Interrupted: true), EventJson.Default.MessagePayload);
            ops.Add(new CloseInFlight(new StoredEvent(entry.Id, message.Seq, message.StepExecutionId, EventKinds.Message, time.GetUtcNow(), payload)));
        }

        // A request the user was never given an answer for is decided app_closed (feature 0003, section 9), and the
        // thread fails as closed while waiting (DQ-42).
        List<(StoredEvent Request, string CallId)> unanswered = await UnansweredRequestsAsync(entry.Id, cancellationToken).ConfigureAwait(false);
        RunErrorKind kind = unanswered.Count > 0 ? RunErrorKind.ClosedWhileWaiting : RunErrorKind.Interrupted;
        foreach ((StoredEvent request, string callId) in unanswered)
        {
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Decision, Decision(callId, request.Seq, Deny, Permissions.PermissionBy.AppClosed, null, null, null), request.StepExecutionId, refSeq: request.RefSeq)));
        }

        // Feature 0044: a command that was not let through never started. Nothing records whether one that was had its turn at the folder, so it is unknown.
        IReadOnlyList<StoredEvent> decisions = tools.Open.Count == 0
            ? []
            : await store.ReadByRefAsync(entry.Id, tools.Open.Min(call => call.Seq), tools.Open.Max(call => call.Seq), EventKinds.Decision, cancellationToken).ConfigureAwait(false);
        Dictionary<long, DecisionPayload> allowed = [];
        foreach (StoredEvent stored in decisions)
        {
            if (ReadPayload(stored.PayloadJson, EventJson.Default.DecisionPayload) is { Outcome: Allow } decision)
            {
                allowed[stored.RefSeq ?? 0] = decision;
            }
        }

        // A call that was open when the app died is closed as interrupted, in the same transaction (section 4.2).
        foreach (StoredEvent call in tools.Open)
        {
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.ToolResult, InterruptedResult(call, entry.CutOffConnectionCalls.ContainsKey(call.Seq) ? CutOffTail : null, allowed.GetValueOrDefault(call.Seq)), call.StepExecutionId, refSeq: call.Seq)));
        }

        entry.Failure = Card(kind, retryable: true, retryAfter: null, tools.Finished, entry.Agent, "app_exited");

        ops.Add(new AppendEvent(NewEvent(
            entry, EventKinds.StepFinished, JsonSerializer.Serialize(WithStep(entry, new StepFinishedPayload(StepOutcomes.Interrupted)), EventJson.Default.StepFinishedPayload), stepExecutionId)));
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Error, Error(kind, retryable: true, retryAfter: null, "app_exited"), stepExecutionId)));
        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(entry.State, ThreadState.Failed), stepExecutionId: null)));
        ops.Add(new UpdateThreadState(entry.Id, ThreadState.Failed, ThreadStateReason.None, time.GetUtcNow()));
        entry.State = ThreadState.Failed;
        entry.Reason = ThreadStateReason.None;
        await store.WriteAsync(new WriteCommand(ops, Flush: true), cancellationToken).ConfigureAwait(false);
    }

    private async Task<StartThreadResult> StartCoreAsync(ThreadSource source, string text, Definitions.LoadedAgent? agent, CancellationToken cancellationToken, Definitions.LoadedWorkflow? workflow = null, CheckerChoice? checker = null)
    {
        RuntimeApproval approval = await settings.RecheckAsync(cancellationToken).ConfigureAwait(false);
        if (approval.Block != SendBlock.None)
        {
            return new ThreadRefused(approval.Block);
        }

        DateTimeOffset now = time.GetUtcNow();
        string id = Guid.CreateVersion7(now).ToString("N");
        PrivateFiles.CreateDirectory(paths.ScratchDirectory(id));
        return await CreateThreadAsync(new NewThread(source, text, approval, id, now, ProjectId: null, Workspace: null, [], agent, workflow, checker), () =>
        {
            // Nothing was created: the folder made for it goes too, and the caller keeps the draft.
            PrivateFiles.DeleteDirectory(paths.ScratchDirectory(id));
            return Task.CompletedTask;
        }).ConfigureAwait(false);
    }

    /// <summary>What a new thread is made with: its first message, and for a project thread its workspace and the ops that go with it.</summary>
    /// <param name="Agent">The agent to copy with the thread (feature 0007, section 3), or null for the built-in assistant.</param>
    /// <param name="Workflow">The workflow to copy with the thread and run (feature 0013, section 3), in place of an agent.</param>
    /// <param name="Checker">The user turned the checker on in the form (feature 0046, AC-1); null for off, as every new thread otherwise is.</param>
    private sealed record NewThread(
        ThreadSource Source, string Text, RuntimeApproval Approval, string Id, DateTimeOffset At, string? ProjectId, WorkspaceRecord? Workspace, IReadOnlyList<WriteOp> ExtraOps,
        Definitions.LoadedAgent? Agent = null, Definitions.LoadedWorkflow? Workflow = null, CheckerChoice? Checker = null);

    /// <summary>
    /// One flushed transaction: the thread, its workspace, its first message and the draft cleared; then
    /// the turn. When the write fails, <paramref name="undo"/> removes what was made for it and the caller keeps the draft.
    /// </summary>
    private async Task<StartThreadResult> CreateThreadAsync(NewThread made, Func<Task> undo)
    {
        (ThreadSource source, string text, RuntimeApproval approval, string id, DateTimeOffset now, string? projectId, WorkspaceRecord? workspace, _, _, _, _) = made;

        // Feature 0013, section 3: a workflow runs from its copy, read here as it will be read after a restart.
        WorkflowCopyRecord? workflowCopy = made.Workflow is Definitions.LoadedWorkflow loadedWorkflow ? WorkflowCopyOf(id, loadedWorkflow) : null;
        ThreadWorkflow? workflow = workflowCopy is null ? null : WorkflowFrom(workflowCopy, text, WorkflowCommands(made.Workflow!), starting: true, findCommands: made.Workflow!.FindsCommands);
        if (made.Workflow is not null && workflow is not { Start.Stop: Workflows.WalkStop.Step })
        {
            // Infosec, review of 4a, I-6: the start already read this copy; what was made for the thread goes all the same.
            // A workflow with no copy (two agents' skills of one name) would otherwise start as the assistant. Neither is
            // reachable through StartAsync, whose CopyProblem refuses the same copy first; kept so this method never fails open.
            await undo().ConfigureAwait(false);
            throw new InvalidOperationException("The workflow's copy could not be read as it was made.");
        }

        // Feature 0034, AC-4 (feature 0023, infosec L-3): the thread takes the project's commands now, with their sources, and keeps them.
        (Projects.ProjectCommandSet commandSet, LoadedCommands? commandsFile) = await CommandSetAtStartAsync(projectId, made.Workflow, CancellationToken.None).ConfigureAwait(false);

        if (workspace is not null)
        {
            commandSet = await WithAbsentAsync(commandSet, workspace.WorkingDirectory, CancellationToken.None).ConfigureAwait(false);
        }

        // Feature 0034, AC-7: commands not yet accepted are asked about first; nothing is sent and no step begins until answered.
        bool asks = projectId is not null && AsksToAccept(commandSet, made.Workflow);
        ThreadEntry entry = new(id, TitleOf(text), now, Slots)
        {
            Workflow = workflow,
            CommandSet = commandSet,
            ModelAlias = made.Agent?.Agent.Model ?? settings.DefaultModelAlias,
            ProviderId = provider.Id.Value,
            ProjectId = projectId,
            Workspace = workspace,
            AwaitsBaseline = true,
        };
        await (made.Checker is not null && CheckerModels is not null ? CheckerModels.RefreshAsync(CancellationToken.None) : Task.CompletedTask).ConfigureAwait(false);
        entry.Checker = made.Checker is CheckerChoice choice ? Agreed(entry, choice).Checker : null;
        ActiveTurn? turn = null;
        List<WriteOp> stepOps = [];
        PrepareStep(entry, begins: true, stepOps);
        List<WriteOp> ops = [];
        if (entry.Checker is ThreadCheckerRecord checker)
        {
            ops.AddRange(TurnOnOps(entry, checker));
        }

        if (made.Agent is Definitions.LoadedAgent loaded)
        {
            // Feature 0007, section 3: the copy goes in the thread's own transaction, and the thread runs from it.
            ThreadCopyRecord copy = CopyOf(id, loaded);
            ops.Add(new InsertThreadCopy(copy));
            entry.Agent = new ThreadAgent(
                loaded.Agent.Name, loaded.Hash, loaded.Agent.Tools, loaded.Agent.Instructions, copy, [.. loaded.Skills.Select(skill => skill.Skill)], loaded.Agent.Returns,
                loaded.Agent.Model);
        }
        else if (workflow is null && await AssistantSkillCopiesAsync(CancellationToken.None).ConfigureAwait(false) is { Count: > 0 } skills)
        {
            ops.Add(new InsertAssistantSkills(id, skills));
            entry.AssistantSkills = AssistantSkillsFrom(id, skills);
        }

        if (commandsFile is not null && workflowCopy?.Commands is null)
        {
            ops.Add(new InsertThreadCommands(id, new DefinitionFileCopy(CommandsFile.FileName, commandsFile.Hash, commandsFile.Bytes)));
        }

        if (projectId is not null)
        {
            ops.Add(new InsertThreadProjectCommands(id, commandSet.All) { Parts = commandSet.Parts });
        }

        if (workflowCopy is not null)
        {
            // Feature 0016, section 2: the cursor as the walk from the first block left it.
            ops.Add(new InsertWorkflowCopy(workflowCopy with { CursorJson = workflow!.CursorJson() }));
            ops.AddRange(stepOps);
        }

        if (workspace is not null)
        {
            ops.Add(new InsertWorkspace(workspace));
            WorkspacePayload payload = workspace.Kind == WorkspaceKind.Worktree
                ? new WorkspacePayload("worktree", workspace.Branch, workspace.BaseRef, workspace.BaseCommit)
                : new WorkspacePayload("checkout");
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Workspace, JsonSerializer.Serialize(payload, EventJson.Default.WorkspacePayload), stepExecutionId: null)));
        }

        ops.AddRange(made.ExtraOps);

        // Section 4.2: the first step is sent its composed message; only the task is stored, as the user's message.
        // Feature 0016: a workflow that starts with a run or report step sends nothing; Saffron runs the step.
        string sent = workflow is null ? text : workflow.Running is null ? string.Empty : workflow.Compose();
        string stepExecutionId = string.Empty;
        RunId runId = default;
        if (!asks && Signals.BeforeSlotClaim is Func<Task> hold)
        {
            await hold().ConfigureAwait(false);
        }

        bool queued;
        try
        {
            // Feature 0037, AC-1: a thread that asks first takes no slot. Any other takes one, or its place in the queue, now, before
            // the store is asked for anything, so a start beside it cannot take the same one.
            entry.State = asks ? ThreadState.NeedsYou : Slots.Claim(entry) ? ThreadState.Working : ThreadState.Queued;
            entry.Reason = asks ? ThreadStateReason.Gate : ThreadStateReason.None;
            queued = entry.State == ThreadState.Queued;
            if (asks)
            {
                HoldForCommands(entry, text, workflow, ops);
            }
            else if (queued)
            {
                HoldForASlot(entry, text, workflow, ops);
            }
            else
            {
                turn = new ActiveTurn(new CancellationTokenSource()) { Approval = approval };
                entry.Turn = turn;
                (stepExecutionId, runId, _) = BeginTurn(entry, text, ThreadState.Draft, ops, given: workflow?.Running is null ? null : sent.Length, walked: workflow?.Start);
            }

            // First of all: every other row names it.
            ops.Insert(0, new InsertThread(new ThreadRecord(id, projectId, entry.Title, entry.State, entry.Reason, provider.Id.Value, entry.ModelAlias, ProviderSession: null, now, now)));
            ops.Add(new SetDraft(DraftScopes.Of(source), string.Empty, now));

            // Not cancellable: once the write is handed over it may commit, and a caller that gave up at that
            // moment would otherwise be told nothing was made while a row for it exists.
            await store.WriteAsync(new WriteCommand(ops, Flush: true), CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // The slot or the place it took is another thread's now.
            Slots.Remove(entry);
            await undo().ConfigureAwait(false);
            turn?.Dispose();
            throw;
        }

        // Feature 0037, AC-14: a thread that waits on a card at once notifies; reserved before the thread is shared.
        OwedNotification owed = turn is null ? OweNotification(entry) : default;
        catalog.AddAndSelect(entry);
        projects.Publish(projectId);
        if (!lifecycle.IsReady)
        {
            // The app began to quit while the thread was being made: its turn ends as any other does then.
            turn?.Stop(StopReason.Quit);
        }
        else
        {
            // Feature 0029: its title is asked for now, in the background; the turn never waits on it. Before the turn is queued
            // below: deletion and quit wait for the call through the thread, so it is recorded before either can reach the turn.
            StartNaming(entry, text, approval);
        }

        if (queued)
        {
            // A pass that came by before the thread was written stopped at it; one that comes by now may have begun it already.
            ThreadQueued(logger, id);
            WakeQueue();
            return new ThreadStarted(new ThreadId(id));
        }

        if (turn is null)
        {
            // Feature 0034, AC-7: the card waits; its notification goes once the store holds it.
            await NotifyAsync(entry, owed).ConfigureAwait(false);
            return new ThreadStarted(new ThreadId(id));
        }

        _ = Task.Run(() => RunTurnAsync(entry, turn, sent, stepExecutionId, runId), CancellationToken.None);
        return new ThreadStarted(new ThreadId(id));
    }

    /// <remarks>In a workflow thread the step at the cursor continues (feature 0013, section 4.4); after the end, the last step's agent (AC-10).</remarks>
    /// <remarks>Feature 0016, section 4: in a thread whose loop ran out of rounds, at rest Failed or Stopped, a message runs one more round.</remarks>
    /// <remarks>Issue #81: a step that has not begun, or whose session never had what it is given, is sent that, then the words.</remarks>
    private async Task<SendBlock> SendCoreAsync(ThreadEntry entry, UserWords words, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (RoundsRanOut(entry))
            {
                return await ResumeRoundsAsync(entry, RoundsAnswer.OneMoreRound, RoundsCaller.Message, requestSeq: null, words, origin: null, cancellationToken).ConfigureAwait(false);
            }

            int turns;
            bool look;
            lock (entry.Gate)
            {
                turns = entry.TurnsBegun;
                look = entry.Turn is null && HasStepSession(entry);
            }

            bool givenNeverHad = look && (await WaitingAsync(entry.Id, QuestionPlace.None, workflow: true, cancellationToken).ConfigureAwait(false)).GivenNeverHad;
            bool moved = false;
            SendBlock sent = await ContinueAsync(
                entry,
                (current, block) =>
                {
                    if (OwnStepBlock(current) is var own && own != SendBlock.None)
                    {
                        // Owner, 2026-12-08: no agent would read a message at a run or report step; it is refused, and nothing is stored.
                        return new NextTurn(own);
                    }

                    // A turn ended since the look above, or was running then: whether the session has the step's round is looked at again.
                    moved = HasStepSession(current) && (!look || current.TurnsBegun != turns);
                    return moved ? new NextTurn(SendBlock.ThreadBusy) : new NextTurn(block, words.Words, StepText(current, words.ToSend(), givenNeverHad), words.ToSend());
                },
                origin: null,
                words,
                cancellationToken).ConfigureAwait(false);
            if (!moved)
            {
                return sent;
            }
        }
    }

    /// <summary>The agent step at the cursor has begun, and there is a session it would go on in. Under the thread's lock.</summary>
    private static bool HasStepSession(ThreadEntry entry) => entry is { Session: not null, Workflow: { Running: not null, RunningBegun: true } };

    /// <summary>
    /// Section 5.3: only a Failed thread whose error can be retried; a usage limit's Retry does not wait for its reset
    /// (delta 2026-12-01, DQ-18): a limit still in force fails the turn again. With a
    /// session, the turn resumes it with the note or the fixed text; without one, a new session gets the last
    /// message the user typed (and the note after it). Either is stored as a user message with origin retry.
    /// </summary>
    private async Task<SendBlock> RetryCoreAsync(ThreadEntry entry, UserWords note, CancellationToken cancellationToken)
    {
        QuestionPlace at;
        FailureCard? failure;
        lock (entry.Gate)
        {
            (at, failure) = (FailedPlace(entry), entry.Failure);
        }

        // ADR 0069, amendment 6: Retry repeats what failed: the user's messages that wait at the question, or the question itself.
        Waiting waiting = await WaitingAsync(entry.Id, at, entry.Workflow is not null, cancellationToken).ConfigureAwait(false);
        if (at is QuestionPlace.Gate or QuestionPlace.Rounds && waiting.Newest is null)
        {
            return await AskAgainAsync(entry, note, cancellationToken).ConfigureAwait(false);
        }

        if (at is QuestionPlace.Rounds or QuestionPlace.FailingLoop)
        {
            // Feature 0016, section 4: on_exhausted fail; Retry runs one more round. Only the note is stored.
            return await ResumeRoundsAsync(
                entry, RoundsAnswer.OneMoreRound, RoundsCaller.Retry, requestSeq: null, note, MessageOrigins.Retry, cancellationToken, waiting.Words, failure).ConfigureAwait(false);
        }

        // Issue #36: while notes wait, the session has not had the message that was to take them either.
        long lastNote = entry.Workflow is { NotesWaitForMessage: true } noting ? noting.Notes[^1].Seq : 0;
        WaitingWords? typed = at == QuestionPlace.Gate ? waiting.Newest
            : at == QuestionPlace.None && (entry.Session is null || lastNote > 0) ? await LastTypedMessageAsync(entry.Id, cancellationToken).ConfigureAwait(false)
            : null;
        IReadOnlyList<string>? problems = entry.Session is null ? null : await LastProblemsAsync(entry.Id, cancellationToken).ConfigureAwait(false);
        string? own = note.IsEmpty ? null : note.ToSend();
        return await ContinueAsync(
            entry,
            (current, block) =>
            {
                if (FailedPlace(current) != at || !ReferenceEquals(current.Failure, failure))
                {
                    // The thread moved, or its push ended, since the look above: what was read there no longer says what to repeat.
                    return new NextTurn(SendBlock.ThreadBusy);
                }

                // Owner, 2026-12-08 (DQ-183): a run or report step that was stopped is run again by Run it again, as a failed one is by Retry.
                bool stoppedOwnStep = OwnStepBlock(current) == SendBlock.RunOwnStepAgain;
                if (!stoppedOwnStep && (current.State != ThreadState.Failed || current.Failure is not { CanRetry: true }))
                {
                    return new NextTurn(SendBlock.ThreadBusy);
                }

                if (current.Workflow is { Current: not null, Running: null })
                {
                    // Feature 0016: a run or report step runs again; nothing is sent to an agent, and only the note is stored.
                    // What stands in its way, such as a folder that is gone, is said first (feature 0044, infosec L-1).
                    if (block == SendBlock.None && note.AttachmentCount > 0)
                    {
                        throw new ArgumentException("A step Saffron runs itself takes no attachments.", nameof(note));
                    }

                    return new NextTurn(block, note.Words);
                }

                // Issue #80: what no session has had is sent again, oldest first. The workflow's own notes go with what a step is sent.
                bool begun = current.Session is not null;
                List<WaitingWords> unsent = [.. waiting.Words.Where(words => current.Workflow?.Notes.Any(noted => noted.Seq == words.Seq) != true)];
                if (current.Workflow is { NotesWaitForMessage: true })
                {
                    // Issue #36: what was sent after the notes, if anything was, and then this Retry's own note.
                    AddTyped(after: lastNote);
                    return new NextTurn(block, note.Words, StepText(current, Paragraphs([.. unsent.Select(words => words.Said.ToSend()), own])));
                }

                if (StepText(current, Paragraphs([.. unsent.Select(words => words.Said.ToSend()), own]), waiting.GivenNeverHad) is string step)
                {
                    // Feature 0013, section 4.4: a workflow step is sent what it is given again; only the note is stored.
                    return new NextTurn(block, note.Words, step);
                }

                if (!begun)
                {
                    AddTyped(after: 0);
                    if (unsent.Count == 0)
                    {
                        return new NextTurn(SendBlock.ThreadBusy);
                    }
                }

                // The session is told to go on from what it had last, unless there are words it never had: they are newer.
                bool goesOn = begun && unsent.Count == 0;
                string? fixedText = !goesOn ? null
                    : current.Failure?.Kind == RunErrorKind.OutputInvalid && problems is not null ? AskAgainText(problems) // Feature 0008, AC-4: as a new step.
                    : note.Words.Length > 0 ? null
                    : RetryText;

                // Feature 0044, AC-16: what is stored is words alone; what was attached is kept beside its own message.
                return new NextTurn(
                    block,
                    Paragraphs([.. unsent.Select(words => WordsOrNull(words.Said)), fixedText, WordsOrNull(note)]),
                    Sent: Paragraphs([.. unsent.Select(words => words.Said.ToSend()), fixedText, own]));

                static string? WordsOrNull(UserWords said) => said.Words.Length == 0 ? null : said.Words;

                // The newest message goes too when it is not known whether it was had: there is no session that could have it.
                void AddTyped(long after)
                {
                    if (typed is not null && typed.Seq > after && !unsent.Any(words => words.Seq == typed.Seq))
                    {
                        unsent.Add(typed);
                        unsent.Sort((one, other) => one.Seq.CompareTo(other.Seq));
                    }
                }
            },
            MessageOrigins.Retry,
            note,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What a <c>step_finished</c> records of the session (issue #80): false when it never began, else nothing.</summary>
    private static bool? NeverBegan(ActiveTurn turn) => turn.SessionBegan is false ? false : null;

    private static string Paragraphs(IReadOnlyList<string?> parts) => string.Join("\n\n", parts.Where(part => part is not null));

    /// <summary>The newest user message that was typed, not sent by a Retry; null for none.</summary>
    private async Task<WaitingWords?> LastTypedMessageAsync(string threadId, CancellationToken cancellationToken)
    {
        long before = long.MaxValue;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAsync(threadId, before, UserMessagePage, [EventKinds.Message], cancellationToken).ConfigureAwait(false);
            for (int index = page.Count - 1; index >= 0; index--)
            {
                MessagePayload? message = ReadPayload(page[index].PayloadJson, EventJson.Default.MessagePayload);
                if (message is { Role: MessageRoles.User, Origin: null })
                {
                    return new WaitingWords(page[index].Seq, message.Said());
                }
            }

            if (page.Count < UserMessagePage)
            {
                return null;
            }

            before = page[0].Seq;
        }
    }

    private static T? ReadPayload<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Stop the thread (D-11): Failed to Stopped with reason none. The card goes; the error row stays.</summary>
    private async Task StopCoreAsync(ThreadEntry entry)
    {
        ValueTask written;
        string? notification;
        using (entry.Enter())
        {
            if (entry.Deleted || entry.State != ThreadState.Failed || entry.Turn is not null)
            {
                return;
            }

            List<WriteOp> ops =
            [
                new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(ThreadState.Failed, ThreadState.Stopped), stepExecutionId: null)),
                new UpdateThreadState(entry.Id, ThreadState.Stopped, ThreadStateReason.None, time.GetUtcNow()),
            ];
            entry.State = ThreadState.Stopped;
            entry.Reason = ThreadStateReason.None;
            entry.StoppedByUser = true;
            notification = TakeNotification(entry);
            ClearFailure(entry);
            Post(entry, new HeaderChanged(Header(entry)));
            Post(entry, new ComposerChanged(Composer(entry)));
            written = Queue(new WriteCommand(ops, Flush: true));
        }

        Withdraw(entry, notification);
        catalog.RowChanged(entry);
        await written.ConfigureAwait(false);
    }

    /// <summary>What a message or a Retry begins, or why it doesn't.</summary>
    /// <param name="Text">What is stored as the message's text: words alone, never what was attached (feature 0044, AC-16).</param>
    /// <param name="Step">A workflow step's composed message, which is sent and never stored (feature 0013, section 4.2); null when only words are sent.</param>
    /// <param name="Sent">With no <paramref name="Step"/>: what is sent, when that isn't <paramref name="Text"/>.</param>
    private readonly record struct NextTurn(SendBlock Refusal, string Text = "", string? Step = null, string? Sent = null)
    {
        public string ToSend => Step ?? Sent ?? Text;

        /// <summary>Its name alone: a log or an exception must never hold the user's words.</summary>
        public override string ToString() => nameof(NextTurn);
    }

    /// <param name="decide">Under the thread's lock, given the provider's block.</param>
    /// <param name="said">What the user said now: a message, or a Retry's note (DQ-33), which may be empty.</param>
    private async Task<SendBlock> ContinueAsync(
        ThreadEntry entry, Func<ThreadEntry, SendBlock, NextTurn> decide, string? origin, UserWords said, CancellationToken cancellationToken)
    {
        // Re-review of stream C, Minor (DQ-183): a run or report step never uses the provider, so running it again does not
        // check it, as the composer does not; the handoff to the agent step after it does (infosec I-3). The folder is still
        // checked (review of 2720aa5, Major). Whether the step is the thread's own is decided under the same lock that
        // starts it; only the provider's check, which is awaited, is made outside it, before a second look.
        (RuntimeApproval Approval, SendBlock Block)? provider = null;
        NextTurn next;
        ActiveTurn turn;
        List<WriteOp> ops = [];
        string stepExecutionId;
        RunId runId;
        ValueTask written;
        string? notification;
        bool needsProvider = false;
        while (true)
        {
            if (needsProvider)
            {
                provider = await TurnBlockAsync(entry, cancellationToken).ConfigureAwait(false);
            }

            using (entry.Enter())
            {
                if (entry.Deleted)
                {
                    return SendBlock.None;
                }

                if (entry.State == ThreadState.NeedsYou)
                {
                    return SendBlock.AwaitingApproval;
                }

                // Feature 0037, AC-7: it has not begun; its own message is what it will be sent.
                if (entry.State == ThreadState.Queued)
                {
                    return SendBlock.Queued;
                }

                // Infosec over feature 0035, L-1: no turn while the thread's push runs; a turn could rewrite what the push runs.
                if (entry.State == ThreadState.Working || entry.Turn is not null || PushRunning(entry))
                {
                    return SendBlock.ThreadBusy;
                }

                bool ownStep = OwnStepBlock(entry) != SendBlock.None;
                if (!ownStep && provider is null)
                {
                    // An agent's turn: the provider is checked outside the lock, and everything is looked at again after it.
                    needsProvider = true;
                    continue;
                }

                RuntimeApproval? approval = ownStep ? null : provider!.Value.Approval;
                SendBlock block = ownStep ? WorkspaceBlock(entry) : provider!.Value.Block;
                next = decide(entry, block);
                if (next.Refusal != SendBlock.None)
                {
                    return next.Refusal;
                }

                CommandsUndo undo = new(entry);
                try
                {
                    turn = new ActiveTurn(new CancellationTokenSource()) { Approval = approval };
                    entry.Turn = turn;
                    ThreadState from = entry.State;
                    entry.State = ThreadState.Working;
                    entry.Reason = ThreadStateReason.None;
                    notification = TakeNotification(entry);
                    ClearFailure(entry);
                    long userSeq = entry.NextSeq;

                    // Feature 0013, review of 4a, item 6 and infosec I-3: a step handed off to while the thread stopped begins now.
                    bool begins = entry.Workflow is { RunningBegun: false };
                    bool retried = origin == MessageOrigins.Retry;
                    (stepExecutionId, runId, DateTimeOffset sentAt) = BeginTurn(
                        entry, next.Text, from, ops, origin, note: retried ? said.Words : null, given: begins ? next.ToSend.Length : null,
                        resumed: begins && next.Step is not null ? null : next.Step is null, attachments: said.Kept());
                    ops.Add(new UpdateThreadState(entry.Id, ThreadState.Working, ThreadStateReason.None, time.GetUtcNow()));
                    if (entry.Workflow?.Running is not null && !begins)
                    {
                        // Section 6: the step runs again; its header shows nothing until it ends.
                        MarkHeader(entry, StepOutcome.None);
                    }

                    Post(entry, new ItemsAppended([EventProjection.UserItem(userSeq, said, retried ? sentAt : null)]));
                    if (begins && entry.Workflow?.Header is StepHeaderItem header)
                    {
                        Post(entry, new ItemsAppended([header]));
                    }

                    Post(entry, new HeaderChanged(Header(entry)));
                    Post(entry, new ComposerChanged(Composer(entry)));
                    written = Queue(new WriteCommand(ops, Flush: true));
                }
#pragma warning disable CA1031 // As in HeldStepWrittenAsync: whatever was thrown, the thread rests as it did, and the message is the user's to send again (issue #56).
                catch (Exception failure)
#pragma warning restore CA1031
                {
                    // Nothing of the turn was handed to the store, so nothing of it is shown.
                    entry.Outbox.Clear();
                    PutBackHeldStep(entry, undo.Apply, entry.Turn, failure);
                    return SendBlock.NotSaved;
                }

                if (!lifecycle.IsReady)
                {
                    turn.Stop(StopReason.Quit);
                }
            }

            break;
        }

        Withdraw(entry, notification);
        catalog.RowChanged(entry);
        _ = Task.Run(
            async () =>
            {
                try
                {
                    await written.ConfigureAwait(false);
                }
#pragma warning disable CA1031 // Issue #56: a turn that never ran would leave the thread working for ever; it runs to its end as failed, which can be retried.
                catch (Exception failure)
#pragma warning restore CA1031
                {
                    if (failure is StoreWriteException)
                    {
                        turn.RefusedStart = ops;
                    }
                    else
                    {
                        // The store tells the engine of its own refusals; nothing else has logged this one.
                        HeldStepThrew(logger, failure.GetType().Name);
                    }

                    turn.Stop(StopReason.StorageFailed);
                }

                await RunTurnAsync(entry, turn, next.ToSend, stepExecutionId, runId).ConfigureAwait(false);
            },
            CancellationToken.None);
        return SendBlock.None;
    }

    /// <summary>The user's message, the change to working and the step start, in that order (AC-3). Called under the thread's lock, or before the thread is shared.</summary>
    /// <param name="text">The user's message; null for a step a workflow begins with no message (feature 0016, section 4).</param>
    /// <param name="given">For a workflow step that begins (feature 0013, section 4.2): the size of what it is sent.</param>
    /// <param name="resumed">For an agent step that starts again, or begins with no more than words: whether it is sent only words, in its session (ADR 0065, point 4).</param>
    /// <param name="walked">Feature 0016: the walk that led to the step, whose conditions and skips go just before it starts.</param>
    /// <param name="attachments">What the message had attached, as its event keeps it (feature 0044, AC-16).</param>
    /// <returns>The step and run ids, and when the user's message was written.</returns>
    private (string StepExecutionId, RunId RunId, DateTimeOffset SentAt) BeginTurn(
        ThreadEntry entry, string? text, ThreadState from, List<WriteOp> ops, string? origin = null, string? note = null, int? given = null, Workflows.Walk? walked = null,
        bool? resumed = null, JsonElement? attachments = null)
    {
        string stepExecutionId = Guid.CreateVersion7(time.GetUtcNow()).ToString("N");
        RunId runId = new(Guid.CreateVersion7(time.GetUtcNow()).ToString("N"));
        entry.TurnsBegun++;
        entry.FinishedCalls = 0;
        entry.OpenCalls.Clear();
        entry.ConnectionCalls.Clear();
        entry.ConnectionStarts.Clear();
        entry.ConnectionCallIds.Clear();
        entry.ReplyStarted = false;
        entry.CommandDirectory = null;
        entry.CommandResults.Clear();
        entry.RunningCommands.Clear();
        DateTimeOffset sentAt = time.GetUtcNow();
        if (text is not null)
        {
            StoredEvent sent = NewEvent(entry, EventKinds.Message, JsonSerializer.Serialize(new MessagePayload(MessageRoles.User, text, Origin: origin, Note: note) { Attachments = attachments }, EventJson.Default.MessagePayload), stepExecutionId: null);
            ops.Add(new AppendEvent(sent));
            sentAt = sent.At;
        }

        ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(from, ThreadState.Working), stepExecutionId: null)));
        if (walked is not null)
        {
            AppendWalk(entry, walked, stepExecutionId: null, ops);
        }

        StoredEvent started = NewEvent(entry, EventKinds.StepStarted, StepStartedJson(entry, runId, given: given, resumed: resumed), stepExecutionId);
        ops.Add(new AppendEvent(started));
        if (given is not null && entry.Workflow is ThreadWorkflow workflow)
        {
            // A new thread's observers read the header from the store; a thread that is shared is posted it by the caller.
            workflow.Header = NewHeader(started);
            workflow.BegunAt = workflow.Frames;
        }

        return (stepExecutionId, runId, sentAt);
    }

    /// <summary>
    /// Runs a turn to its end. In a workflow thread a step that completes with its declared output hands off to the next,
    /// which runs at once in the same task (feature 0013, section 4.2); the turn ends when a step does not, or the last one has.
    /// </summary>
    private async Task RunTurnAsync(ThreadEntry entry, ActiveTurn turn, string text, string stepExecutionId, RunId runId)
    {
        string executionId = stepExecutionId;
        bool ending = false;
        List<IDisposable?> scopes = [];
        try
        {
            while (true)
            {
                // Log scopes are opened here, not in the step's own method: a scope begun there would not outlive it.
                scopes.Add(Scope(entry.Id, runId, stepExecutionId));
                StepRun run = await RunStepAsync(entry, turn, text, stepExecutionId, runId).ConfigureAwait(false);
                executionId = run.Step;
                if (executionId != stepExecutionId)
                {
                    // Review 0001, 3b m2: a reply asked for again ends, and fails, under its own step and run.
                    scopes.Add(Scope(entry.Id, run.RunId, executionId));
                }

                if (run.End is Completed { Returned: JsonElement named } finder && AtCommandFinder(entry))
                {
                    // Feature 0034, AC-8: what command-finder named is kept before the walk goes on to the check before the change.
                    FinderEnd taken = await TakeFoundCommandsAsync(entry, finder, named, executionId).ConfigureAwait(false);
                    if (taken.Asks is CardAsked asks)
                    {
                        // AC-7: the cursor moves on to the next step, which waits on the acceptance card, in the same command.
                        ending = true;
                        await FinishAsync(entry, turn, executionId, taken.End, run.Characters, asksCard: asks).ConfigureAwait(false);
                        await AfterFoundCommandsStoredAsync(entry).ConfigureAwait(false);
                        return;
                    }

                    run = run with { End = taken.End };
                }

                if (run.End is Completed { Returned: JsonElement measured })
                {
                    // ADR 0069, amendment 2: a blocked agent whose round changed the folder is still checked and reviewed.
                    await MeasureBlockedRoundAsync(entry, measured, CancellationToken.None).ConfigureAwait(false);

                    // Feature 0028, AC-1: a step that ends a round of a loop is judged with the diff it left.
                    await MeasureRoundAsync(entry, workflow => workflow.Current is null ? null : workflow.AfterStep(measured), CancellationToken.None).ConfigureAwait(false);
                }

                if (run.End is Completed { Returned: JsonElement returned } stepEnd && HasNextStep(entry, returned))
                {
                    // Infosec, review of 4a, I-3: the next step is checked as a turn's start is, before it begins.
                    (RuntimeApproval approval, SendBlock block) = await TurnBlockAsync(entry, CancellationToken.None).ConfigureAwait(false);
                    AfterStep after = await HandOffAsync(entry, turn, executionId, returned, approval, block, stepEnd.Skipped).ConfigureAwait(false);
                    if (after is NextStepBegun next)
                    {
                        (stepExecutionId, runId, text) = (next.StepExecutionId, next.RunId, next.Text);
                        TurnEnded(logger, StepOutcomes.Completed, run.Characters);
                        DisposeAll(scopes);
                        continue;
                    }

                    EndOfTurn stop = (EndOfTurn)after;
                    ending = true;
                    await FinishAsync(entry, turn, executionId, stop.End, run.Characters, stop.Between, stop.Carried).ConfigureAwait(false);
                    return;
                }

                ending = true;
                await FinishAsync(entry, turn, executionId, run.End, run.Characters).ConfigureAwait(false);
                return;
            }
        }
#pragma warning disable CA1031 // Issue #56: past a step's own catches (the check before the next step, say) an exception would leave the thread working, with a slot and no turn.
        catch (Exception failure) when (!ending)
#pragma warning restore CA1031
        {
            // As a restart would end it. Past the turn's end, whatever throws leaves the thread as it ended.
            LogNotWritten(failure);
            await FinishAsync(entry, turn, executionId, new Failed(RunErrorKind.Interrupted, Retryable: true, RetryAfter: null, TurnThrewCode), characters: 0).ConfigureAwait(false);
        }
        finally
        {
            turn.MarkDone();
            turn.Dispose();

            // Feature 0005, section 6.3: after the turn's end is committed, and never part of the turn. Tagged with the
            // step that finished last, as the catch-up after a restart tags it (review 0001, 3b m2).
            StartAfterTurnSnapshot(entry, turn, executionId);
            DisposeAll(scopes);
        }
    }

    /// <summary>What a turn's start checks, and a workflow's next step at the handoff (infosec I-3): the provider's approval, the folder, a worktree's isolation.</summary>
    private async Task<(RuntimeApproval Approval, SendBlock Block)> TurnBlockAsync(ThreadEntry entry, CancellationToken cancellationToken)
    {
        RuntimeApproval approval = await settings.RecheckAsync(cancellationToken).ConfigureAwait(false);
        SendBlock block = approval.Block != SendBlock.None ? approval.Block : WorkspaceBlock(entry);
        if (block == SendBlock.None && entry.Workspace is { Kind: WorkspaceKind.Worktree })
        {
            // Feature 0004, section 7.4: a worktree turn waits for a preflight whose canary ran in a worktree.
            block = await settings.WorktreeIsolationBlockAsync(approval, cancellationToken).ConfigureAwait(false);
        }

        return (approval, block);
    }

    /// <summary>A workflow step is running and, ending with <paramref name="returned"/>, its walk goes on to another step (section 4.2; feature 0016).</summary>
    private static bool HasNextStep(ThreadEntry entry, JsonElement returned)
    {
        lock (entry.Gate)
        {
            return entry.Workflow is { Current: not null } workflow && workflow.AfterStep(returned).Stop == Workflows.WalkStop.Step;
        }
    }

    private static void DisposeAll(List<IDisposable?> scopes)
    {
        for (int index = scopes.Count - 1; index >= 0; index--)
        {
            scopes[index]?.Dispose();
        }

        scopes.Clear();
    }

    private IDisposable? Scope(string threadId, RunId runId, string stepExecutionId) => logger.BeginScope(new Dictionary<string, object>(StringComparer.Ordinal)
    {
        ["threadId"] = threadId,
        ["runId"] = runId.Value,
        ["stepExecutionId"] = stepExecutionId,
    });

    /// <param name="Step">The step execution that ran last: a reply asked for again is a new one (feature 0008, section 3).</param>
    /// <param name="RunId">That step execution's run.</param>
    private sealed record StepRun(TurnEnd End, string Step, int Characters, RunId RunId);

    /// <summary>One turn of the provider for one step, and its reply asked for again when it missed (feature 0008).</summary>
    private async Task<StepRun> RunStepAsync(ThreadEntry entry, ActiveTurn turn, string text, string stepExecutionId, RunId runId)
    {
        TurnEnd end;
        int characters = 0;

        // The step that is running: a reply asked for again is a new step of the same turn (feature 0008, section 3).
        string step = stepExecutionId;
        IDisposable? attemptScope = null;
        lock (entry.Gate)
        {
            turn.SessionBegan = entry.Workflow is { Current: not null, Running: null } ? null : false;
        }

        try
        {
            turn.Token.ThrowIfCancellationRequested();
            if (entry.Rules is null)
            {
                IReadOnlyList<PermissionRuleRecord> stored = await store.ReadRulesAsync(entry.Id, turn.Token).ConfigureAwait(false);
                lock (entry.Gate)
                {
                    entry.Rules ??= [.. stored.Select(rule => rule.Rule)];
                }
            }

            TurnFolder folder = await TurnFolderAsync(entry, turn.Token).ConfigureAwait(false);
            (string? instructionsFile, string? skillsDirectory) = WriteRunFolder(entry);
            TurnRequest request = new()
            {
                RunId = runId,
                Session = entry.Session is string handle ? new ResumeSession(handle) : new NewSession(Guid.NewGuid()),
                UserMessage = text,
                ModelAlias = entry.ModelAlias,
                WorkingDirectory = folder.WorkingDirectory,
                Folder = folder.Kind,
                WriteProtectedDirectories = folder.WriteProtected,
                GitDirectory = folder.GitDirectory,
                GitWorkTree = folder.GitWorkTree,
                ProviderStateDirectory = paths.ProviderStateDirectory(entry.ProviderId, entry.Id),
                Credential = settings.Credential,
                GrantedTools = GrantedFor(entry),
                InstructionsFile = instructionsFile,
                SkillsDirectory = skillsDirectory,
                OutputSchema = entry.Agent?.Returns.ToJsonSchema(),
                Runtime = turn.Approval?.Pin,
                RuntimeUntestedAllowed = turn.Approval?.UntestedAllowed ?? false,
            };
            if (entry.UnreadableWorkflow is not null || entry is { Workflow: not null, Agent: null })
            {
                // Feature 0013, section 3: a workflow thread whose copy cannot be read is never the assistant; nothing is started.
                end = new Failed(RunErrorKind.WorkflowCopyUnreadable, Retryable: false, RetryAfter: null, WorkflowCopyUnreadableCode);
            }
            else if (entry.UnreadableCopy is not null)
            {
                // Review 0001, 3a M-1: the thread's agent cannot be read, so nothing is started; it never runs as the assistant.
                end = new Failed(RunErrorKind.AgentCopyUnreadable, Retryable: false, RetryAfter: null, AgentCopyUnreadableCode);
            }
            else if (folder.Problem is string problem)
            {
                // Feature 0004, section 2.5: the project folder (My checkout) or the worktree folder is gone. Nothing is started.
                end = new Failed(RunErrorKind.WorkspaceMissing, Retryable: false, RetryAfter: null, problem);
            }
            else
            {
                // Feature 0005, section 6.1: the folder as it is before the provider is given it. A failure lets the turn start.
                SnapshotResult before = await SnapshotBeforeTurnAsync(entry, turn, stepExecutionId).ConfigureAwait(false);
                WorkflowBlock? own;
                lock (entry.Gate)
                {
                    entry.WorkedSinceSnapshot = true;
                    own = entry.Workflow is { Current: WorkflowBlock current, Running: null } ? current : null;
                    if (before is SnapshotResult.Written or SnapshotResult.NotNeeded && entry.Workflow is ThreadWorkflow workflow && entry.Snapshots.Count > 0)
                    {
                        // ADR 0069, amendment 2: the newest snapshot is the folder as this step begins; the first in a round is its start.
                        workflow.NoteRoundStart(entry.Snapshots[^1].TreeId);
                    }
                }

                if (own is not null)
                {
                    // Feature 0016, sections 6 and 8: Saffron runs a run or report step itself; no provider is started.
                    end = await RunOwnStepAsync(entry, turn, own, folder, new StepStart(stepExecutionId, before)).ConfigureAwait(false);
                }
                else
                {
                    // Feature 0016, section 7: a step given thread.diff is sent the diff up to this step's snapshot.
                    request = request with { UserMessage = await WithThreadDiffAsync(entry, turn, text, new StepStart(stepExecutionId, before)).ConfigureAwait(false) };

                    // Feature 0016, AC-14 (ADR 0058, point 11): Saffron's preamble first, on every turn, never stored or logged.
                    PreambleStep? place;
                    lock (entry.Gate)
                    {
                        place = entry.Workflow?.PreambleStep();
                    }

                    PreambleContext context = PreambleContextOf(entry);
                    request = request with { UserMessage = SaffronPreamble.Before(place, request.UserMessage, context) };
                    TurnStarted(logger, request.Session is ResumeSession, request.ModelAlias);
                    turn.CommandPolicy = CommandPolicyFor(entry, folder.WorkingDirectory, folder.Kind, folder.WriteProtected, folder.GitDirectory, folder.GitWorkTree, folder.CommonDirectory, folder.ReferencesElsewhere);
                    turn.WorkingFolder = (folder.WorkingDirectory, folder.Kind);

                    // Feature 0039: the servers are ready, or left out, before the provider starts: a runtime reads its tools once.
                    ConnectionToolTable connections = await OfferConnectionsAsync(entry, turn, stepExecutionId).ConfigureAwait(false);
                    request = request with { ConnectionTools = connections.Offered };
                    TurnHost host = new(this, entry, turn, request.GrantedTools, connections, stepExecutionId);
                    (end, characters) = await ConsumeAsync(entry, turn, request, host, stepExecutionId, connections).ConfigureAwait(false);
                    for (int attempt = 1; end is Completed completed && entry.Agent is ThreadAgent declared; attempt++)
                    {
                        // Feature 0008, section 3: every reply of an agent is checked; a miss is asked for once more.
                        ReturnsCheck check = ReturnsValidator.Check(declared.Returns, completed.Output);
                        if (check.Output is JsonElement output)
                        {
                            end = completed with { Returned = output };
                            break;
                        }

                        if (attempt == MaxOutputAttempts || entry.Session is not string session)
                        {
                            // Review 0001, 3b n6: with no session at the first miss there is nothing to ask again in.
                            end = new Failed(RunErrorKind.OutputInvalid, Retryable: true, RetryAfter: null, attempt > 1 ? OutputInvalidCode : OutputInvalidNotAskedAgainCode, Problems: check.Problems);
                            break;
                        }

                        // Review 0001, 3b n5: a stop that landed as the reply ended asks nothing again.
                        turn.Token.ThrowIfCancellationRequested();
                        (step, RunId next) = await AskAgainAsync(entry, turn, step, check.Problems, attempt + 1).ConfigureAwait(false);
                        request = request with { RunId = next, Session = new ResumeSession(session), UserMessage = AskAgainText(check.Problems), ConnectionTools = connections.Offered };

                        // Review 0001, 3b m2: the caller opens it again to write the turn's end, so its end and failure log under this step.
                        runId = next;
                        attemptScope?.Dispose();
                        attemptScope = Scope(entry.Id, next, step);
                        TurnStarted(logger, resumed: true, request.ModelAlias);
                        (end, int more) = await ConsumeAsync(entry, turn, request, new TurnHost(this, entry, turn, request.GrantedTools, connections, step), step, connections).ConfigureAwait(false);
                        characters += more;
                    }
                }
            }
        }
        catch (TurnBreachedException breach) when (turn.Token.IsCancellationRequested)
        {
            // The second review: a call ran outside the policy while the turn was stopping. Not a stop: a failure
            // that cannot be retried, and a session nothing may resume (as the SessionLost the adapter sends otherwise).
            end = new Failed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, breach.Code, ForgetSession: true);
        }
        catch (OperationCanceledException) when (turn.Token.IsCancellationRequested)
        {
            end = new Stopped();
        }
        catch (StoreWriteException)
        {
            end = new Failed(RunErrorKind.StorageFailed, Retryable: true, RetryAfter: null, StoreWriteFailedCode);
        }
#pragma warning disable CA1031 // The provider's contract is that a failure is an event, never an exception. One that breaks it must still end the turn as failed, not leave the thread working for ever.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            AdapterThrew(logger, failure.GetType().Name);
            end = new Failed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "adapter_exception");
        }

        if (turn.Reason == StopReason.StorageFailed)
        {
            end = new Failed(RunErrorKind.StorageFailed, Retryable: true, RetryAfter: null, StoreWriteFailedCode);
        }

        // Every failure above is caught, so the attempt's scope is let go of here.
        attemptScope?.Dispose();
        return new StepRun(end, step, characters, runId);
    }

    private async Task<(TurnEnd End, int Characters)> ConsumeAsync(ThreadEntry entry, ActiveTurn turn, TurnRequest request, ITurnHost host, string stepExecutionId, ConnectionToolTable connections)
    {
        int characters = 0;
        string? output = null;
        lock (entry.Gate)
        {
            turn.AgentStep = stepExecutionId;
        }

        IAsyncEnumerator<ProviderEvent> events = provider.StreamAsync(request, host, turn.Token).GetAsyncEnumerator(turn.Token);
        Task<bool>? next = null;
        try
        {
            while (true)
            {
                next ??= events.MoveNextAsync().AsTask();
                if (entry.Live is { Dirty: true } unsaved && !turn.Token.IsCancellationRequested)
                {
                    using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(turn.Token);
                    Task due = Deadline.WaitAsync(time, unsaved.CheckpointedAt + Deadline.Ticks(time, CheckpointInterval), waiting.Token);
                    Task first = await Task.WhenAny(next, due).ConfigureAwait(false);
                    await waiting.CancelAsync().ConfigureAwait(false);
                    if (first != next && !turn.Token.IsCancellationRequested)
                    {
                        await CheckpointAsync(entry, unsaved).ConfigureAwait(false);
                        continue;
                    }
                }

                // When the turn is stopped this is where it waits: the provider ends its own stream, with
                // OperationCanceledException, once every process it started is dead. The turn is not over,
                // and nothing is told that it is, before that.
                bool more = await next.ConfigureAwait(false);
                next = null;
                if (!more)
                {
                    return (new Failed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "stream_ended"), characters);
                }

                if (events.Current is not (SessionLost or LimitStatus or TurnFailed))
                {
                    // Issue #80: SessionStarted comes first; anything the agent does says as much.
                    turn.SessionBegan = true;
                }

                switch (events.Current)
                {
                    case SessionStarted started:
                        await NoteSessionAsync(entry, started.SessionHandle).ConfigureAwait(false);
                        break;
                    case SessionLost:
                        await NoteSessionAsync(entry, handle: null).ConfigureAwait(false);
                        break;
                    case MessageStarted:
                        await OpenMessageAsync(entry, request.RunId, stepExecutionId).ConfigureAwait(false);
                        break;
                    case TextDelta delta:
                        if (entry.Live is null)
                        {
                            await OpenMessageAsync(entry, request.RunId, stepExecutionId).ConfigureAwait(false);
                        }

                        await AppendTextAsync(entry, delta.Text).ConfigureAwait(false);
                        break;
                    case MessageCompleted completed:
                        if (entry.Live is null)
                        {
                            await OpenMessageAsync(entry, request.RunId, stepExecutionId).ConfigureAwait(false);
                        }

                        characters += completed.Text.Length;
                        await CloseMessageAsync(entry, stepExecutionId, completed.Text, interrupted: false).ConfigureAwait(false);
                        break;
                    case ToolCallStarted call when connections.Find(call.Name) is OfferedConnectionTool of:
                        lock (entry.Gate)
                        {
                            // Feature 0039: its row is made from what Core is asked, which can come before this or after it.
                            if (!entry.OpenCalls.ContainsKey(call.CallId))
                            {
                                entry.ConnectionStarts[call.CallId] = (call, SeenConnectionTools.KeyOf(of.Tool));
                            }
                        }

                        break;
                    case ToolCallStarted call:
                        await OpenToolCallAsync(entry, stepExecutionId, call).ConfigureAwait(false);
                        break;
                    case ToolResult result:
                        await CloseToolCallAsync(entry, stepExecutionId, result).ConfigureAwait(false);
                        break;
                    case LimitStatus limit:
                        LimitStateChanged(logger, limit.State);
                        break;
                    case UsageReported reported:
                        await AppendUsageAsync(entry, stepExecutionId, reported.Usage).ConfigureAwait(false);
                        break;
                    case OutputReturned returned:
                        output ??= returned.Json;
                        break;
                    case TurnCompleted:
                        return (new Completed(output), characters);
                    case TurnFailed failed:
                        return (new Failed(failed.Kind, failed.Retryable, failed.RetryAfter, failed.Code), characters);
                    default:
                        // A newer adapter may send a kind this build does not know (section 2.2): it is named and skipped.
                        UnknownProviderEvent(logger, events.Current.GetType().Name);
                        break;
                }
            }
        }
        finally
        {
            // An async stream must not be let go of while it is still being asked for its next event. If the
            // turn is leaving for a reason of its own (a write failed) with the provider still at work, the
            // provider is told to stop, and waited for like any other stop.
            lock (entry.Gate)
            {
                turn.AgentStep = null;
            }

            if (next is not null)
            {
                if (!next.IsCompleted)
                {
                    turn.Abort();
                }

                try
                {
                    await next.ConfigureAwait(false);
                }
#pragma warning disable CA1031 // Whatever the provider's stream ends with here, the turn is already ending for the reason that is being reported.
                catch (Exception)
#pragma warning restore CA1031
                {
                }
            }

            await events.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Keeps the session's handle with the thread, or forgets it (null) when the provider no longer has that session.</summary>
    private async Task NoteSessionAsync(ThreadEntry entry, string? handle)
    {
        ValueTask written;
        IReadOnlyList<RoundNote>? given = null;
        using (entry.Enter())
        {
            List<WriteOp> ops = [];
            if (!string.Equals(entry.Session, handle, StringComparison.Ordinal))
            {
                entry.Session = handle;

                // Feature 0013, section 4.1: a workflow thread keeps a session per step.
                ops.Add(SessionOp(entry, handle));
            }

            if (handle is not null && entry.Workflow is { SendsNotes: true } workflow)
            {
                // Issue #36: the session has the round's notes now. In the session's own command, so that a restart sends them if and
                // only if it did not.
                given = workflow.Notes;
                workflow.GaveNotes();
                ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
            }

            if (ops.Count == 0)
            {
                return;
            }

            written = QueueOrFail(new WriteCommand(ops, Flush: true, entry.Id));
        }

        try
        {
            await written.ConfigureAwait(false);
        }
        catch when (given is not null)
        {
            // The store still says the notes wait, so memory does too: the turn fails here, and a Retry sends them with the rest.
            using (entry.Enter())
            {
                (entry.Workflow!.Notes, entry.Workflow.NotesGiven) = (given, false);
            }

            throw;
        }
    }

    private async Task OpenMessageAsync(ThreadEntry entry, RunId runId, string stepExecutionId)
    {
        if (entry.Live is not null)
        {
            // The provider started another message without ending the last: the last is whole as far as it got.
            await CloseMessageAsync(entry, stepExecutionId, finalText: null, interrupted: false).ConfigureAwait(false);
        }

        ValueTask written;
        using (entry.Enter())
        {
            long seq = entry.NextSeq++;
            string? model = entry.ReplyStarted ? null : entry.ModelAlias;
            entry.ReplyStarted = true;
            entry.Live = new LiveMessage(seq, time.GetTimestamp(), model, Replies);
            Post(entry, new ItemsAppended([new AgentMessageItem(seq, [], IsStreaming: true, WasInterrupted: false, model)]));
            DateTimeOffset now = time.GetUtcNow();
            written = Queue(new WriteCommand([new OpenInFlight(new InFlightMessage(entry.Id, seq, stepExecutionId, runId.Value, now, now, string.Empty))], Flush: false, entry.Id));
        }

        await written.ConfigureAwait(false);
    }

    private async Task AppendTextAsync(ThreadEntry entry, string text)
    {
        LiveMessage live = entry.Live!;
        using (entry.Enter())
        {
            PostAll(entry, live.Append(text));
        }

        if (Deadline.HasPassed(time, live.CheckpointedAt + Deadline.Ticks(time, CheckpointInterval)))
        {
            await CheckpointAsync(entry, live).ConfigureAwait(false);
        }
    }

    /// <summary>The whole text so far, to the in-flight row (section 3.3). Text deltas are never rows.</summary>
    private async Task CheckpointAsync(ThreadEntry entry, LiveMessage live)
    {
        ValueTask written;
        using (entry.Enter())
        {
            live.Dirty = false;
            live.CheckpointedAt = time.GetTimestamp();
            written = Queue(new WriteCommand([new CheckpointInFlight(entry.Id, live.Seq, live.Text.ToString(), time.GetUtcNow())], Flush: false, entry.Id));
        }

        await written.ConfigureAwait(false);
    }

    private async Task CloseMessageAsync(ThreadEntry entry, string stepExecutionId, string? finalText, bool interrupted)
    {
        ValueTask written;
        using (entry.Enter())
        {
            written = Queue(new WriteCommand([CloseLive(entry, stepExecutionId, finalText, interrupted)], Flush: true, entry.Id));
        }

        await written.ConfigureAwait(false);
    }

    /// <summary>Ends the streaming message in memory and returns the write that makes it an event. Called under the thread's lock.</summary>
    private CloseInFlight CloseLive(ThreadEntry entry, string stepExecutionId, string? finalText, bool interrupted)
    {
        LiveMessage live = entry.Live!;
        string text = finalText ?? live.Text.ToString();
        PostAll(entry, live.Close(text, interrupted));
        entry.Live = null;
        string payload = JsonSerializer.Serialize(new MessagePayload(MessageRoles.Agent, text, interrupted ? true : null, Model: live.Model), EventJson.Default.MessagePayload);
        StoredEvent stored = new(entry.Id, live.Seq, stepExecutionId, EventKinds.Message, time.GetUtcNow(), payload);
        Note(entry, stored);
        return new CloseInFlight(stored);
    }

    private static void PostAll(ThreadEntry entry, IReadOnlyList<ThreadDelta> deltas)
    {
        foreach (ThreadDelta delta in deltas)
        {
            Post(entry, delta);
        }
    }

    /// <summary>A large field goes to a blob before its event is queued (section 4.3). A blob that cannot be written stops the run as a write would.</summary>
    private BlobWrite? WriteBlob(ThreadEntry entry, string text)
    {
        try
        {
            return blobs.WriteIfLarge(entry.Id, text);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            BlobNotWritten(logger, failure.GetType().Name);
            throw new StoreWriteException("A blob could not be written.", failure);
        }
    }

    /// <summary>
    /// A tool call: the next seq (after the agent message it belongs to, which reserved its seq when it started),
    /// flushed as it arrives (D-10), and a running row.
    /// </summary>
    /// <param name="connection">For a connection's tool that Core was never asked about (feature 0039): which. Its input is the stream's copy, and was not sent.</param>
    private async Task OpenToolCallAsync(ThreadEntry entry, string stepExecutionId, ToolCallStarted call, ConnectionToolKey? connection = null)
    {
        lock (entry.Gate)
        {
            if (entry.OpenCalls.ContainsKey(call.CallId))
            {
                // Its permission request came first and wrote the row (feature 0003, section 5.1, step 4).
                return;
            }
        }

        BlobWrite? blob = WriteBlob(entry, call.InputJson);
        string effect = Snake(call.Effect.ToString());
        string target = connection is null ? call.Target : ShownName(connection);
        ToolCallPayload payload = new(call.CallId, call.Name, effect, target, Snake(call.Verdict.ToString()), call.InputJson.Length, blob is null ? call.InputJson : null, blob?.Truncated ?? false) { Connection = connection?.Connection.Id, Scope = connection is null ? null : ConnectionScope.OfEvent(connection.Connection), FilterAt = call.Filter?.At, FilterAdded = call.Filter is { Added: > 0 } added ? added.Added : null };
        ToolKind kind = EventProjection.KindOf(payload);
        ValueTask written;
        using (entry.Enter())
        {
            if (entry.OpenCalls.ContainsKey(call.CallId))
            {
                return;
            }

            StoredEvent stored = NewEvent(entry, EventKinds.ToolCall, JsonSerializer.Serialize(payload, EventJson.Default.ToolCallPayload), stepExecutionId, blob?.Hash);
            OpenToolCall opened = new(call.CallId, stored.Seq, call.Name, kind, target, time.GetTimestamp(), Run: AskedRun(entry, kind, call.InputJson, target)) { Search = EventProjection.SearchOf(payload) };
            PostOpenRow(entry, opened, opened.Row(ToolCallStatus.Running));
            written = Queue(new WriteCommand([new AppendEvent(stored)], Flush: true, entry.Id));
        }

        string loggedName = ToolNames.ForLog(call.Name, provider.KnownToolNames);
        ToolCalled(logger, loggedName, call.Effect, call.Verdict, call.InputJson.Length, blob is not null);
        await written.ConfigureAwait(false);
    }

    /// <summary>A tool result: batched, naming its call by <c>ref_seq</c>, and the call's row gets its status.</summary>
    private async Task CloseToolCallAsync(ThreadEntry entry, string stepExecutionId, ToolResult result)
    {
        OpenToolCall? open;
        (ToolCallStarted Call, ConnectionToolKey Key) unasked;
        ConnectionCall? made;
        lock (entry.Gate)
        {
            entry.OpenCalls.TryGetValue(result.CallId, out open);
            entry.ConnectionStarts.Remove(result.CallId, out unasked);

            // From here on a call that still waits for its place is not sent: the runtime has its result.
            if (entry.ConnectionCalls.TryGetValue(result.CallId, out made))
            {
                made.HasResult = true;
            }
        }

        if (open is null && unasked.Call is not null)
        {
            // Refused before Core was asked, by the runtime or the bridge.
            await OpenToolCallAsync(entry, stepExecutionId, unasked.Call, unasked.Key).ConfigureAwait(false);
            lock (entry.Gate)
            {
                entry.OpenCalls.TryGetValue(result.CallId, out open);
            }
        }

        if (open is null)
        {
            UnknownToolResult(logger);
            return;
        }

        // Feature 0006, section 3.4: a command the hub ran is recorded as it ran, whole, not as the model was given it.
        Commands.CommandResult? ran;
        RunningCommand? cutOff;
        bool stopped;
        string? folder;
        bool dropped;
        lock (entry.Gate)
        {
            entry.CommandResults.Remove(result.CallId, out ran);
            cutOff = ran is null && entry.RunningCommands.GetValueOrDefault(result.CallId) is { Began: true } began ? began : null;
            stopped = WasStopped(entry);

            folder = entry.RunningCommands.GetValueOrDefault(result.CallId)?.RanIn;

            // Its thread is being deleted, whatever stopped the turn first: what the command had printed isn't written on the way out (infosec over feature 0044, L-1).
            dropped = (ran is not null || cutOff is not null) && entry.Deleted;
        }

        if (ran is not null)
        {
            result = result with { Text = ran.Kept, ExitCode = ran.ExitCode };
        }
        else if (cutOff is not null)
        {
            // Feature 0044: the runtime reported a result for a command that was cut off, by a stop or by itself: its record is what it had printed.
            result = result with { Text = cutOff.Output.Kept(), ExitCode = null };
        }

        if (dropped)
        {
            result = result with { Text = string.Empty };
        }

        if (made?.Answer is ConnectionAnswer answer)
        {
            // Feature 0039, AC-19: the server's own text, without the fence and the words the agent was given with it.
            result = result with { Text = answer.Text };
        }

        BlobWrite? blob = WriteBlob(entry, result.Text);
        string outcome = Outcome(result.Outcome);
        string? denied;
        RowWords? says;
        ToolCallDecision decision;
        bool network;
        FileCheckResult check;
        CheckedPayload? answered;
        lock (entry.Gate)
        {
            entry.CheckerNotes.Remove(result.CallId, out answered);
            entry.FileChecks.Remove(result.CallId, out check);
            entry.DeniedTails.Remove(result.CallId, out denied);
            entry.SaffronSays.Remove(result.CallId, out says);
            entry.Decisions.Remove(result.CallId, out decision);
            network = entry.Networked.Remove(result.CallId);
            if (entry.Refused.Remove(result.CallId) && result.Outcome == ToolOutcome.Denied)
            {
                outcome = ToolOutcomes.Refused;
            }
        }

        // Feature 0003, section 6.4: a command shows its last lines for every outcome; a call the hub denied shows why.
        // Feature 0022, AC-5: a command's tail is drawn from its cleaned output, the lines its live output showed.
        string? tail = says is not null ? says.Whole
            : result.Outcome == ToolOutcome.Denied && denied is not null ? denied
            : open.Kind == ToolKind.Command ? Commands.OutputText.TailOf(CleanedEnd(result.Text))
            : open.Kind == ToolKind.Connection ? ConnectionTail(result, made)
            : result.Outcome is ToolOutcome.Failed or ToolOutcome.Denied ? Commands.OutputText.TailOf(Commands.OutputText.Plain(result.Text)) : null;
        // A command's record says how much it wrote and whether any was cut, by Saffron's cap or the blob's (review m2).
        int length = made?.Answer is not null ? made.Answer.FullLength : (int)Math.Min(ran?.TotalCharacters ?? cutOff?.Output.TotalCharacters ?? result.Text.Length, int.MaxValue);
        bool truncated = dropped || (blob?.Truncated ?? false) || (ran?.KeptTruncated ?? cutOff?.Output.Truncated ?? false) || made?.Answer?.CutNotice is not null;
        // Feature 0025, AC-10: the hosts the run's proxy saw, for the user's row only.
        RegistryUse? registries = Commands.Registry.RegistryShown.From(ran?.Registry);
        ToolResultPayload payload = new(
            result.CallId, outcome, length, blob is null ? result.Text : null, truncated, result.OmittedBlocks, tail, result.ExitCode, ToolDecisions.Of(decision), network ? true : null,
            registries is null ? null : [.. registries.Reached], registries?.ReachedMore is > 0 ? registries.ReachedMore : null,
            registries is null ? null : [.. registries.Refused], registries?.RefusedMore is > 0 ? registries.RefusedMore : null,
            open.Origin is ProjectCommandOrigin origin ? Projects.ProjectCommandSets.OriginName(origin) : null)
        {
            Name = open.CommandName,
            Check = EventProjection.CheckName(check),
            Checker = answered,
            Ended = open.Run is null ? null : CommandRuns.NameOf(EndOf(result, ran, cutOff is not null, stopped)),
            Folder = folder,
            Why = says?.Lines is WhyLines why ? why.Second is null ? [why.First] : [why.First, why.Second] : null,
            Note = ran?.Note,
            Covered = ran?.Covered?.Lines is { } covered ? [.. covered] : null,
            NotCovered = ran?.Covered?.NotLines is { } notCovered ? [.. notCovered] : null,
            Told = says?.Opened?.Told,
            Apart = says?.Opened?.Apart,
        };
        ValueTask written;
        using (entry.Enter())
        {
            if (ran is null && cutOff is null && CommandRuns.AtClose(kept: null, entry.RunningCommands.GetValueOrDefault(result.CallId), entry.CommandResults.GetValueOrDefault(result.CallId), stopped) is KeptCommand late)
            {
                // It began, or ended too, while its result was on its way here.
                payload = payload with { Ended = CommandRuns.NameOf(late.State), ExitCode = late.ExitCode, Folder = entry.RunningCommands.GetValueOrDefault(result.CallId)?.RanIn, OutputTruncated = payload.OutputTruncated || late.Truncated };
            }

            StoredEvent stored = NewEvent(entry, EventKinds.ToolResult, JsonSerializer.Serialize(payload, EventJson.Default.ToolResultPayload), stepExecutionId, blob?.Hash, open.Seq);
            entry.OpenCalls.Remove(result.CallId);
            entry.RunningCommands.Remove(result.CallId);
            entry.CommandResults.Remove(result.CallId);
            entry.FinishedCalls++;
            open = open with { Run = open.Run is CommandRun run ? CommandRuns.Ended(run, payload) : null };
            Post(entry, new ItemReplaced(open.Row(EventProjection.StatusOf(outcome), tail, decision, network, registries) with { FileCheck = check, Why = says?.Lines, Opened = says?.Opened, Note = ran?.Note, Covered = ran?.Covered, Checker = EventProjection.NoteOf(answered, open.Run), CanRunAgain = open.Run is not null && CommandRuns.RanIn(payload) is not null }));
            List<WriteOp> ops = [new AppendEvent(stored)];
            if (made is not null)
            {
                entry.ConnectionCalls.Remove(result.CallId);
                SettleConnectionCall(entry, made, delivered: result.Outcome == ToolOutcome.Succeeded || made.Answer is not { IsError: false }, ops);
            }

            written = Queue(new WriteCommand(ops, Flush: false, entry.Id));
        }

        long openFor = (long)time.GetElapsedTime(open.OpenedAt).TotalMilliseconds;
        string loggedName = ToolNames.ForLog(open.Tool, provider.KnownToolNames);
        ToolFinished(logger, loggedName, outcome, result.Text.Length, result.OmittedBlocks, openFor);
        await written.ConfigureAwait(false);
    }

    /// <summary>
    /// How the command of a call that has its result ended (feature 0044). Only a command Saffron ran, and whose status it has, exited: a runtime's own word for a
    /// success is not that. One Saffron did not run, and that did not succeed, never started: it was denied, or its sandbox could not run it.
    /// </summary>
    private static CommandState EndOf(ToolResult result, Commands.CommandResult? ran, bool cutOff, bool stopped) =>
        ran is not null ? CommandRuns.EndOf(ran).State
        : cutOff ? CommandRuns.CutOff(stopped)
        : result.ExitCode is not null || result.Outcome == ToolOutcome.Succeeded ? CommandState.Unknown
        : CommandState.NotStarted;

    /// <summary>Closes every call still open as interrupted (section 4.2): the writes go in the caller's transaction. Called under the thread's lock.</summary>
    /// <param name="commands">What each open command leaves (<see cref="KeepOpenCommands"/>), made before the lock was taken; one not there is looked at again here.</param>
    private void CloseOpenCalls(ThreadEntry entry, string stepExecutionId, List<WriteOp> ops, Dictionary<string, KeptCommand> commands)
    {
        bool stopped = WasStopped(entry);
        foreach (OpenToolCall open in entry.OpenCalls.Values.OrderBy(call => call.Seq))
        {
            ToolCallDecision decision = entry.Decisions.GetValueOrDefault(open.CallId);
            bool network = entry.Networked.Contains(open.CallId);
            ConnectionCall? made = entry.ConnectionCalls.GetValueOrDefault(open.CallId);
            CheckedPayload? answered = entry.CheckerNotes.GetValueOrDefault(open.CallId);
            KeptCommand? kept = CommandRuns.AtClose(
                commands.GetValueOrDefault(open.CallId), entry.RunningCommands.GetValueOrDefault(open.CallId), entry.CommandResults.GetValueOrDefault(open.CallId), stopped);
            string? tail = kept?.Tail ?? InterruptedTail(made);
            if (made is not null)
            {
                SettleConnectionCall(entry, made, delivered: false, ops);
            }

            ToolResultPayload payload = new(
                open.CallId, ToolOutcomes.Interrupted, kept?.Length ?? 0, kept is null ? string.Empty : kept.Output, kept?.Truncated ?? false, OmittedBlocks: 0, tail, kept?.ExitCode, ToolDecisions.Of(decision),
                Network: network ? true : null, Source: open.Origin is ProjectCommandOrigin origin ? Projects.ProjectCommandSets.OriginName(origin) : null)
            {
                Name = open.CommandName,
                Ended = open.Run is null ? null : CommandRuns.NameOf(kept?.State ?? CommandState.NotStarted),
                Folder = entry.RunningCommands.GetValueOrDefault(open.CallId)?.RanIn,
                Checker = answered,
            };
            ops.Add(new AppendEvent(NewEvent(entry, EventKinds.ToolResult, JsonSerializer.Serialize(payload, EventJson.Default.ToolResultPayload), stepExecutionId, kept?.BlobHash, open.Seq)));
            Post(entry, new ItemReplaced((open with { Run = open.Run is CommandRun run ? CommandRuns.Ended(run, payload) : null }).Row(ToolCallStatus.Interrupted, tail, decision, network) with
            {
                CanRunAgain = open.Run is not null && CommandRuns.RanIn(payload) is not null,
                Checker = EventProjection.NoteOf(answered, open.Run),
            }));
            long openFor = (long)time.GetElapsedTime(open.OpenedAt).TotalMilliseconds;
            string loggedName = ToolNames.ForLog(open.Tool, provider.KnownToolNames);
            ToolFinished(logger, loggedName, ToolOutcomes.Interrupted, kept?.Length ?? 0, 0, openFor);
        }

        entry.OpenCalls.Clear();
        entry.RunningCommands.Clear();
        entry.CommandResults.Clear();
        entry.ConnectionCalls.Clear();
        entry.ConnectionStarts.Clear();
        entry.Decisions.Clear();
        entry.Networked.Clear();
        entry.Refused.Clear();
        entry.FileChecks.Clear();
        entry.CheckerNotes.Clear();
    }

    private static string InterruptedResult(StoredEvent call, string? tail, DecisionPayload? allowed)
    {
        ToolCallPayload? cutOff = ReadPayload(call.PayloadJson, EventJson.Default.ToolCallPayload);
        ToolKind? kind = cutOff is null ? null : EventProjection.KindOf(cutOff);
        ToolResultPayload result = new(cutOff?.CallId ?? string.Empty, ToolOutcomes.Interrupted, OutputChars: 0, Output: string.Empty, OutputTruncated: false, OmittedBlocks: 0, tail,
            Decision: kind == ToolKind.Connection && allowed is not null ? ToolDecisions.Of(LetThroughBy(allowed)) : null)
        {
            Ended = kind != ToolKind.Command ? null : CommandRuns.NameOf(allowed is not null ? CommandState.Unknown : CommandState.NotStarted),
            Checker = allowed?.Checker,
        };
        return JsonSerializer.Serialize(result, EventJson.Default.ToolResultPayload);
    }

    /// <summary>Who let a connection's call through, from its stored decision, as its row has it when its result is written while Saffron runs; none when that isn't known.</summary>
    private static ToolCallDecision LetThroughBy(DecisionPayload decision) => decision switch
    {
        { By: Permissions.PermissionBy.ConnectionSwitch } or { By: Permissions.PermissionBy.User, Scope: ScopeAlways } => ToolCallDecision.AlwaysAllowed,
        { By: Permissions.PermissionBy.ThreadAllowance } or { By: Permissions.PermissionBy.User, Scope: ScopeThread } => ToolCallDecision.AllowedByThreadAllowance,
        { By: Permissions.PermissionBy.User, Scope: ScopeOnce } => ToolCallDecision.AllowedOnce,
        _ => ToolCallDecision.None,
    };

    /// <summary>The last step's calls, which of them have no result, and how many finished. Read at start only.</summary>
    private async Task<StepTools> ReadLastStepToolsAsync(string threadId, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> steps = await store.ReadEventsAsync(threadId, long.MaxValue, 1, [EventKinds.StepStarted], cancellationToken).ConfigureAwait(false);
        long from = steps.Count == 0 ? 0 : steps[0].Seq;
        IReadOnlyList<StoredEvent> calls = await store.ReadEventsAsync(threadId, long.MaxValue, MaxCallsInAStep, [EventKinds.ToolCall], cancellationToken).ConfigureAwait(false);
        IReadOnlyList<StoredEvent> results = await store.ReadByRefAsync(threadId, from + 1, long.MaxValue, EventKinds.ToolResult, cancellationToken).ConfigureAwait(false);
        HashSet<long> closed = [.. results.Select(result => result.RefSeq ?? 0)];
        int finished = results.Count(result => ReadPayload(result.PayloadJson, EventJson.Default.ToolResultPayload)?.Outcome is string outcome && outcome != ToolOutcomes.Interrupted);
        return new StepTools([.. calls.Where(call => call.Seq > from && !closed.Contains(call.Seq))], finished);
    }

    /// <summary>The card of a thread that was Failed when the app last stopped, from its last error and its last step.</summary>
    private async Task<FailureCard?> FailureFromStoreAsync(string threadId, ThreadAgent? agent, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> errors = await store.ReadEventsAsync(threadId, long.MaxValue, 1, [EventKinds.Error], cancellationToken).ConfigureAwait(false);
        if (errors.Count == 0 || ReadPayload(errors[0].PayloadJson, EventJson.Default.ErrorPayload) is not ErrorPayload error)
        {
            return null;
        }

        StepTools tools = await ReadLastStepToolsAsync(threadId, cancellationToken).ConfigureAwait(false);
        return Card(RunErrorNames.Parse(error.Kind), error.Retryable, error.RetryAfter is long at ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null, tools.Finished, agent, error.Code);
    }

    private sealed record StepTools(IReadOnlyList<StoredEvent> Open, int Finished);

    /// <summary>The last step's <c>request</c> events that no <c>decision</c> answers, with their call ids. Read at start only.</summary>
    private async Task<List<(StoredEvent Request, string CallId)>> UnansweredRequestsAsync(string threadId, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> steps = await store.ReadEventsAsync(threadId, long.MaxValue, 1, [EventKinds.StepStarted], cancellationToken).ConfigureAwait(false);
        long from = steps.Count == 0 ? 0 : steps[0].Seq;
        IReadOnlyList<StoredEvent> asked = await store.ReadEventsAsync(threadId, long.MaxValue, MaxCallsInAStep, [EventKinds.Request, EventKinds.Decision], cancellationToken).ConfigureAwait(false);
        HashSet<long> answered = [.. asked.Where(stored => stored.Kind == EventKinds.Decision).Select(stored => ReadPayload(stored.PayloadJson, EventJson.Default.DecisionPayload)?.RequestSeq ?? 0)];
        List<(StoredEvent, string)> open = [];
        foreach (StoredEvent request in asked.Where(stored => stored.Kind == EventKinds.Request && stored.Seq > from && !answered.Contains(stored.Seq)))
        {
            open.Add((request, ReadPayload(request.PayloadJson, EventJson.Default.RequestPayload)?.CallId ?? string.Empty));
        }

        return open;
    }

    private async Task AppendUsageAsync(ThreadEntry entry, string stepExecutionId, TurnUsage usage)
    {
        ValueTask written;
        using (entry.Enter())
        {
            UsagePayload payload = new(
                usage.InputTokens, usage.OutputTokens, usage.CacheReadTokens, usage.CacheWriteTokens,
                (long)usage.Duration.TotalMilliseconds, (long)usage.ProviderDuration.TotalMilliseconds);
            StoredEvent stored = NewEvent(entry, EventKinds.Usage, JsonSerializer.Serialize(payload, EventJson.Default.UsagePayload), stepExecutionId);
            written = Queue(new WriteCommand([new AppendEvent(stored)], Flush: false, entry.Id));
        }

        await written.ConfigureAwait(false);
    }

    /// <summary>One attempt at a turn's end: what it closes, its rows, where it leaves the workflow and the thread, in one write.</summary>
    /// <param name="between">
    /// For a workflow step that completed and hands off, but whose next step is not begun (feature 0013, review of 4a, item 6,
    /// and infosec I-3): the reason the thread stops with, between the two steps. Null otherwise.
    /// </param>
    /// <param name="asksCard">
    /// Feature 0034, AC-7 and AC-8: a step of Saffron's own that completed and hands off to a step not begun, which waits at
    /// <c>needs_you</c> (<c>gate</c>) on this acceptance card, shown once stored.
    /// </param>
    /// <param name="carried">Writes an end or a handoff that was not made left to this one (infosec N-5); they go first.</param>
    /// <param name="leaves">The state the store has, when an end that was not made has changed the thread's since; null: the thread's.</param>
    /// <returns>Null when the turn has ended; else what the end made in its place needs, with memory put back.</returns>
    private async Task<UnmadeEnd?> MakeEndAsync(
        ThreadEntry entry, ActiveTurn turn, string stepExecutionId, TurnEnd end, int characters, ThreadStateReason? between = null, IReadOnlyList<WriteOp>? carried = null,
        CardAsked? asksCard = null, ThreadState? leaves = null)
    {
        List<WriteOp> ops = [.. turn.RefusedStart, .. carried ?? []];
        int startOps = turn.RefusedStart.Count;
        int closed = ops.Count;
        ValueTask written;
        bool asks;
        ReturnedItem? returnedItem = null;
        EndUndo undo;
        OwedNotification owed;
        await StopCheckingAsync(entry).ConfigureAwait(false);
        Dictionary<string, KeptCommand> openCommands = KeepOpenCommands(entry);
        using (entry.Enter())
        {
            undo = new EndUndo(entry);
            try
            {
                if (CloseWaitingRequests(entry, turn, stepExecutionId, ops) && end is Stopped)
                {
                    // Section 9: the app quit while the agent waited for the user. Not a pause: Failed, with Retry (DQ-42).
                    end = new Failed(RunErrorKind.ClosedWhileWaiting, Retryable: true, RetryAfter: null, "app_exited");
                }

                // Feature 0016: where a workflow step that completed goes: on to a step, past the end, or a loop's rounds ran out.
                Workflows.Walk? walk = end is Completed { Returned: JsonElement ended } && entry.Workflow is { Current: not null } walking ? walking.AfterStep(ended) : null;
                bool handsOff = between is not null || asksCard is not null;
                if (walk is { Stop: Workflows.WalkStop.Step } && !handsOff)
                {
                    // Review of 4a, item 4: a step that completed but did not hand off (its store write failed, or its thread is
                    // going) is never the workflow's end. The cursor stays on it, and Retry runs it again.
                    end = new Failed(RunErrorKind.StorageFailed, Retryable: true, RetryAfter: null, StoreWriteFailedCode);
                    walk = null;
                }

                // Feature 0016, section 5: a turn that completes while the cursor waits at a gate (a message after the gate's Stop)
                // ends with the gate asking again.
                bool asksAgain = walk is null && !handsOff && end is Completed && entry.Workflow is { Current: null, Gate: not null };

                entry.DeniedTails.Clear();
                entry.SaffronSays.Clear();
                if (entry.Live is not null)
                {
                    ops.Add(CloseLive(entry, stepExecutionId, finalText: null, interrupted: end is not Completed));
                }

                closed = ops.Count;
                CloseOpenCalls(entry, stepExecutionId, ops, openCommands);
                closed = ops.Count;
                ops.AddRange(asksCard?.Ops ?? []);
                ThreadState from = leaves ??= entry.State;
                (string outcome, ThreadState to, ThreadStateReason reason) = end switch
                {
                    // Feature 0035, AC-1: a publish step holds the thread; its step stays open until the user answers.
                    HeldAtPublish => (HeldOutcome, ThreadState.NeedsYou, ThreadStateReason.HeldPublish),
                    // Feature 0034, AC-7 and AC-8: a step of Saffron's own handed off to a step that waits on the acceptance card.
                    Completed when asksCard is not null => (StepOutcomes.Completed, ThreadState.NeedsYou, ThreadStateReason.Gate),
                    Completed when between is ThreadStateReason stopped => (StepOutcomes.Completed, ThreadState.Stopped, stopped),
                    Completed => (StepOutcomes.Completed, ThreadState.Done, ThreadStateReason.None),
                    Failed => (StepOutcomes.Failed, ThreadState.Failed, ThreadStateReason.None),
                    _ => (StepOutcomes.Interrupted, ThreadState.Stopped, ThreadStateReason.Paused),
                };
                (to, reason) = walk?.Stop switch
                {
                    // Feature 0016, section 4: on_exhausted ask waits for the user's answer; fail fails the thread, retryably.
                    Workflows.WalkStop.Ask or Workflows.WalkStop.Held => (ThreadState.NeedsYou, ThreadStateReason.RoundsExhausted),
                    Workflows.WalkStop.Fail => (ThreadState.Failed, ThreadStateReason.None),
                    Workflows.WalkStop.Gate => (ThreadState.NeedsYou, ThreadStateReason.Gate),
                    _ => asksAgain ? (ThreadState.NeedsYou, ThreadStateReason.Gate) : (to, reason),
                };

                // Review of stream B, Minor 1: a question's card is shown only once the store holds it, and what the step returned with it (issue #67).
                asks = to == ThreadState.NeedsYou && reason is ThreadStateReason.Gate or ThreadStateReason.RoundsExhausted or ThreadStateReason.HeldPublish;
                if (end is Failed failed)
                {
                    StoredEvent error = NewEvent(entry, EventKinds.Error, Error(failed.Kind, failed.Retryable, failed.RetryAfter, failed.Code), stepExecutionId);
                    ops.Add(new AppendEvent(error));
                    Post(entry, new ItemsAppended([new RunErrorItem(error.Seq, failed.Kind, failed.Retryable, failed.RetryAfter)]));
                    LogTurnFailed(logger, failed.Kind, failed.Code);
                    entry.Failure = Card(failed.Kind, failed.Retryable, failed.RetryAfter, entry.FinishedCalls, entry.Agent, failed.Code);
                    Post(entry, new FailureChanged(entry.Failure));
                    if (failed.ForgetSession && entry.Session is not null)
                    {
                        entry.Session = null;
                        ops.Add(SessionOp(entry, null));
                    }
                }

                StepFinishedPayload ending = end switch
                {
                    Completed { Returned: JsonElement returned } completedEnd when entry.Agent is not null =>
                        new StepFinishedPayload(outcome, returned, ReturnedTypes(entry), Skipped: completedEnd.Skipped),
                    Failed { Problems: { } problems } => new StepFinishedPayload(outcome, Problems: problems),
                    _ => new StepFinishedPayload(outcome),
                };

                // A runtime that failed its start-up check may have taken the message before it did.
                bool? began = end is not Completed && entry.Workflow?.Running is not null ? turn.SessionBegan : NeverBegan(turn);
                ending = ending with { SessionBegan = end is Failed { Kind: RunErrorKind.RuntimeIncompatible or RunErrorKind.RuntimeNotTrusted } ? null : began };
                ending = ending with { Stopped = end is Stopped && turn.Reason == StopReason.Pause && ending.SessionBegan is false ? true : null };
                if (ending.Stopped is true && entry.Workflow is { SendsNotes: true } carrier)
                {
                    // ADR 0069, amendment 7, point 8: the notes were with what the user stopped, and no session has them.
                    (carrier.Notes, carrier.NotesGiven) = ([], false);
                    ops.Add(new SetWorkflowCursor(entry.Id, carrier.CursorJson()));
                }

                // Feature 0018, DQ-195: the size of the diff the step was sent, known only once its start snapshot was read.
                StepFinishedPayload finished = WithStep(entry, ending.WithDiff(turn.TakeGivenDiff()));
                if (end is HeldAtPublish)
                {
                    // Feature 0035, AC-1: no step_finished yet; the answer writes it under this execution.
                    entry.PublishExecution = stepExecutionId;
                }
                else
                {
                    StoredEvent stepEnd = NewEvent(entry, EventKinds.StepFinished, JsonSerializer.Serialize(finished, EventJson.Default.StepFinishedPayload), stepExecutionId);
                    ops.Add(new AppendEvent(stepEnd));
                    returnedItem = EventProjection.ReturnedOf(stepEnd.Seq, finished);
                    if (!asks && returnedItem is not null)
                    {
                        Post(entry, new ItemsAppended([returnedItem]));
                    }
                }

                if (entry.Workflow is { Current: WorkflowBlock running } workflow)
                {
                    // Feature 0013, section 4.2: the last step's end moves the cursor past the end, in the same command; a step
                    // that did not complete leaves it where it is. One that hands off with the thread stopping moves it on to
                    // the next step, which a message begins.
                    if (end is Completed { Returned: JsonElement handed } && handsOff && walk is { Stop: Workflows.WalkStop.Step })
                    {
                        // Third re-review of 4a, Major: an open view is told the step handed off, with the rest of this end in
                        // one batch, as this path posts every row (it shows memory even when the write is refused).
                        WriteHandOff(entry, workflow, walk, handed, stepExecutionId, ops, out StepHeaderItem? handedOff);
                        if (handedOff is not null)
                        {
                            Post(entry, new ItemReplaced(handedOff));
                        }
                    }
                    else
                    {
                        // Feature 0016, section 5: a step that goes on to a gate hands off to it.
                        bool toGate = walk is { Stop: Workflows.WalkStop.Gate };
                        if (running is AgentBlock)
                        {
                            // Feature 0016: a run or report step has no header; the last agent step's stays as it was drawn.
                            MarkHeader(
                                entry, end switch { Completed => toGate ? StepOutcome.HandedOff : StepOutcome.Done, Failed => StepOutcome.Failed, _ => StepOutcome.None },
                                end is Completed { Returned: JsonElement given } ? WordOf(entry, given) : null);
                        }
                        if (end is Completed { Returned: JsonElement output } && walk is not null)
                        {
                            // Feature 0016: the walk's conditions and skips and the cursor, in the same command as the step's end.
                            workflow.Apply(walk, output);
                            AppendWalk(entry, walk, stepExecutionId, ops);
                            MarkLoopEnd(entry, walk.Ended);
                            if (toGate)
                            {
                                HandoffPayload handoff = new(running.Id!, workflow.Gate!.StepId);
                                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.Handoff, JsonSerializer.Serialize(handoff, EventJson.Default.HandoffPayload), stepExecutionId)));
                            }

                            ops.Add(new SetWorkflowCursor(entry.Id, workflow.CursorJson()));
                            if (toGate)
                            {
                                EnterGate(entry, workflow, ops);
                            }

                            if (walk.Stop is Workflows.WalkStop.Ask or Workflows.WalkStop.Held)
                            {
                                // Infosec L-1 of streams A and B: the question is stored with the state, so an answer names it.
                                AskRounds(entry, stepExecutionId, ops);
                            }

                            if (walk.Stop == Workflows.WalkStop.Fail)
                            {
                                Post(entry, new ItemsAppended([FailRoundsExhausted(entry, stepExecutionId, ops)]));
                                LogTurnFailed(logger, RunErrorKind.RoundsExhausted, FailedLoopCode(workflow));
                                Post(entry, new FailureChanged(entry.Failure));
                            }
                        }
                    }
                }

                if (asksAgain)
                {
                    // Review of stream B, M1: the turn's output is the step's latest execution, so the gate shows it, later
                    // steps are given it, and a restart rebuilds it from this step_finished (which names the step).
                    ThreadWorkflow atGate = entry.Workflow!;
                    if (end is Completed { Returned: JsonElement again } && atGate.AtGateAgain is AgentBlock ranAgain)
                    {
                        atGate.TakeOutput(ranAgain, again);
                    }

                    EnterGate(entry, atGate, ops);
                }

                ops.Add(new AppendEvent(NewEvent(entry, EventKinds.StateChanged, StateChanged(from, to, reason), stepExecutionId: null)));
                ops.Add(new UpdateThreadState(entry.Id, to, reason, time.GetUtcNow()));
                entry.QuestionUnsaved = asks;
                entry.State = to;
                entry.Reason = reason;
                entry.Turn = null;
                OweAfterTurnSnapshot(entry, turn);
                owed = OweNotification(entry);

                Post(entry, new HeaderChanged(Header(entry)));
                Post(entry, new ComposerChanged(Composer(entry)));
                TurnEnded(logger, outcome, characters);

                // The end is whole in memory by now: whatever the store throws as it is given it is one that was not written, below (issue #56).
                written = QueueOrFail(new WriteCommand(ops, Flush: true));
            }
#pragma warning disable CA1031 // Issue #67: whatever throws as the end is made, the thread is not left working with no turn.
            catch (Exception failure)
#pragma warning restore CA1031
            {
                LogNotWritten(failure);
                PutBack();
                return new UnmadeEnd(ops[startOps..closed], leaves ?? entry.State, Threw: true);
            }
        }

        catalog.RowChanged(entry);
        try
        {
            await written.ConfigureAwait(false);
            turn.EndCommitted = true;
            switch (end)
            {
                case Completed when turn.Approval is RuntimeApproval approved:
                    // The result is about the credential the turn was approved with: a later save makes it out of date.
                    await settings.MarkAcceptedAsync(approved.Credential, CancellationToken.None).ConfigureAwait(false);
                    break;
                case Failed { Kind: RunErrorKind.CredentialRejected } when turn.Approval is RuntimeApproval approved:
                    await settings.MarkRejectedAsync(approved.Credential, CancellationToken.None).ConfigureAwait(false);
                    break;
                case Failed { Kind: RunErrorKind.RuntimeMissing or RunErrorKind.RuntimeNotTrusted } refused:
                    // The adapter found the pinned file changed or gone at spawn: the card says so. An init
                    // mismatch or a policy breach (RuntimeIncompatible) leaves the card alone (section 3.4).
                    await settings.OnRuntimeRefusedAsync(refused.Code).ConfigureAwait(false);
                    break;
                case Failed { Kind: RunErrorKind.RuntimeManaged } managed:
                    // The second review: settings the adapter cannot check fail the card's check until "Check again".
                    settings.OnRuntimeSettingsRefused(managed.Code);
                    break;
                default:
                    break;
            }
        }
#pragma warning disable CA1031 // Issue #67: nothing awaits this but the turn itself.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            LogNotWritten(failure);
            if (!turn.EndCommitted)
            {
                DropNotification(entry, owed);
                if (!asks)
                {
                    // The thread shows as it is in memory; at the next start the store still says working, and recovery
                    // ends it as failed and retryable.
                    return null;
                }

                using (entry.Enter())
                {
                    if (entry.Deleted)
                    {
                        return null;
                    }

                    PutBack();
                }

                return new UnmadeEnd(ops[startOps..closed], leaves!.Value, Threw: false);
            }

            // The turn's end is stored; only what is kept about the token is not. Its question is still the user's to answer.
        }

        if (asks)
        {
            // Feature 0016: a gate or a loop that asks, its card, and below its notification, once the store holds it (DQ-40).
            using (entry.Enter())
            {
                entry.QuestionUnsaved = false;
                if (returnedItem is not null)
                {
                    foreach (ThreadSubscription subscriber in entry.Subscribers)
                    {
                        // An observer that subscribed after its seq was given out read the row from the store.
                        if (subscriber.Watermark < returnedItem.Seq)
                        {
                            subscriber.Post([new ItemsAppended([returnedItem])]);
                        }
                    }
                }

                if (!entry.Deleted && RoundsCardOf(entry) is RoundsCard rounds)
                {
                    Post(entry, new RoundsCardChanged(rounds));
                }

                if (!entry.Deleted && entry.GateCard is GateCard gateCard)
                {
                    Post(entry, new GateCardChanged(gateCard));
                }

                if (!entry.Deleted && HeldPublishStep(entry) is not null)
                {
                    // Feature 0035: the header names the publish step only now, so the Commit panel's answers can be kept.
                    Post(entry, new HeaderChanged(Header(entry)));
                }
            }
        }

        await NotifyAsync(entry, owed).ConfigureAwait(false);
        return null;

        void PutBack()
        {
            undo.Apply();
            asksCard?.Undo();
            PrepareStep(entry, begins: false, ops: null);
        }
    }

    /// <summary>
    /// Feature 0016, section 4: a loop's rounds ran out with <c>on_exhausted: fail</c>. The error event and the card, Retry
    /// running one more round; the caller posts the row and the card, and logs, as its own path does. Under the thread's lock.
    /// </summary>
    private RunErrorItem FailRoundsExhausted(ThreadEntry entry, string? stepExecutionId, List<WriteOp> ops)
    {
        // Feature 0028: the code says why the loop ended.
        string code = FailedLoopCode(entry.Workflow);
        StoredEvent error = NewEvent(entry, EventKinds.Error, Error(RunErrorKind.RoundsExhausted, retryable: true, retryAfter: null, code), stepExecutionId);
        ops.Add(new AppendEvent(error));
        entry.Failure = Card(RunErrorKind.RoundsExhausted, retryable: true, retryAfter: null, entry.FinishedCalls, entry.Agent, code);
        return new RunErrorItem(error.Seq, RunErrorKind.RoundsExhausted, Retryable: true, RetryAfter: null);
    }

    private async IAsyncEnumerable<ThreadDeltaBatch> ObserveCoreAsync(ThreadEntry? entry, int newestItems, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (entry is null)
        {
            yield return new ThreadDeltaBatch([new ThreadRemoved()]);
            yield break;
        }

        ThreadSubscription subscription = new(time);
        ThreadHeader header;
        ComposerState composer;
        FailureCard? failure;
        ApprovalCard? approval;
        RoundsCard? rounds;
        GateCard? gate;
        Dictionary<long, ToolCallItem> openRows;
        List<ToolOutputChanged> output;
        AgentMessageItem? live;
        long watermark;
        bool removed;
        bool changesNotRecorded;
        Contracts.Commits.PullRequestView? pullRequest;
        lock (entry.Gate)
        {
            pullRequest = ViewOf(entry);
            removed = entry.Deleted;
            changesNotRecorded = entry.ChangesNotRecorded;
            header = Header(entry);
            composer = Composer(entry);
            failure = entry.Failure;
            approval = CardOf(entry);
            rounds = RoundsCardOf(entry);
            gate = entry.QuestionUnsaved ? null : entry.GateCard;
            openRows = OpenRows(entry);
            output = [.. entry.RunningCommands.Values.Select(running => running.Live).OfType<ToolOutputChanged>().OrderBy(changed => changed.Seq)];
            live = entry.Live?.Snapshot();

            // Every seq given out so far: a tool call can follow the streaming message's reserved seq (section 4.5).
            watermark = entry.NextSeq - 1;
            subscription.Watermark = watermark;
            entry.Subscribers.Add(subscription);
        }

        try
        {
            if (!removed)
            {
                // What was queued before the snapshot was taken is committed before it is read.
                await store.FlushAsync(cancellationToken).ConfigureAwait(false);
                IReadOnlyList<StoredEvent> stored = await store.ReadEventsAsync(entry.Id, watermark + 1, newestItems + 1, EventKinds.Items, cancellationToken).ConfigureAwait(false);
                bool hasOlder = stored.Count > newestItems;
                List<StoredEvent> page = [.. stored.Skip(hasOlder ? 1 : 0)];

                // The live message may have closed between the snapshot and this read: its stored event then has the
                // live seq. The snapshot taken under the gate is what the subscription's deltas follow, so it is kept
                // and the stored copy dropped; otherwise the message is shown twice.
                if (live is not null)
                {
                    page.RemoveAll(storedEvent => storedEvent.Seq == live.Seq);
                }

                List<ThreadItem> items = await ItemsAsync(entry.Id, page, watermark, cancellationToken).ConfigureAwait(false);
                if (live is not null)
                {
                    int at = items.FindIndex(item => item.Seq > live.Seq);
                    items.Insert(at < 0 ? items.Count : at, live);
                }

                ShowOpenRows(items, openRows);
                yield return new ThreadDeltaBatch(
                [
                    new ThreadReset(new ThreadSnapshot(header, items, items.Count > 0 ? items[0].Seq : 0, hasOlder, composer, failure, approval, changesNotRecorded, rounds, gate, pullRequest)),

                    // Feature 0044: what each running command had printed when the thread was read; what comes after follows it.
                    .. output,
                ]);
                subscription.MarkSent();

                // Feature 0036, AC-11: opening a watched thread checks its pull request once.
                CheckMergeSoon(entry);
            }
            else
            {
                subscription.Post(new ThreadRemoved());
                subscription.Complete();
            }

            while (await subscription.NextAsync(cancellationToken).ConfigureAwait(false) is ThreadDeltaBatch batch)
            {
                yield return batch;
            }
        }
        finally
        {
            lock (entry.Gate)
            {
                entry.Subscribers.Remove(subscription);
            }
        }
    }

    private async IAsyncEnumerable<EventLogBatch> ObserveEventLogCoreAsync(ThreadEntry? entry, int newestRows, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (entry is null)
        {
            yield return new EventLogBatch(IsReset: true, [], HasOlder: false);
            yield break;
        }

        long watermark;
        Channel<EventLogRow> channel;
        lock (entry.Gate)
        {
            watermark = entry.LastEventSeq;
            channel = entry.LogRows.Add();
            if (entry.Deleted)
            {
                channel.Writer.TryComplete();
            }
        }

        try
        {
            await store.FlushAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<StoredEvent> stored = await store.ReadEventsAsync(entry.Id, watermark + 1, newestRows + 1, [], cancellationToken).ConfigureAwait(false);
            bool hasOlder = stored.Count > newestRows;
            yield return new EventLogBatch(IsReset: true, [.. stored.Skip(hasOlder ? 1 : 0).Select(EventProjection.ToRow)], hasOlder);

            while (await channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                List<EventLogRow> rows = [];
                while (channel.Reader.TryRead(out EventLogRow? row))
                {
                    rows.Add(row);
                }

                yield return new EventLogBatch(IsReset: false, rows, hasOlder);
            }
        }
        finally
        {
            entry.LogRows.Remove(channel);
        }
    }

    [LoggerMessage(EventId = 1030, Level = LogLevel.Information, Message = "Turn started: resumed session {Resumed}, model {ModelAlias}")]
    private static partial void TurnStarted(ILogger logger, bool resumed, string modelAlias);

    [LoggerMessage(EventId = 1031, Level = LogLevel.Information, Message = "Turn ended: {Outcome}, {Characters} characters of text")]
    private static partial void TurnEnded(ILogger logger, string outcome, int characters);

    [LoggerMessage(EventId = 1032, Level = LogLevel.Warning, Message = "Turn failed: {Kind}, code {Code}")]
    private static partial void LogTurnFailed(ILogger logger, RunErrorKind kind, string code);

    [LoggerMessage(EventId = 1033, Level = LogLevel.Warning, Message = "The provider sent an event this build does not know: {EventType}")]
    private static partial void UnknownProviderEvent(ILogger logger, string eventType);

    [LoggerMessage(EventId = 1034, Level = LogLevel.Information, Message = "Limit state: {State}")]
    private static partial void LimitStateChanged(ILogger logger, LimitState state);

    [LoggerMessage(EventId = 1035, Level = LogLevel.Warning, Message = "{Count} threads were running when the app last stopped; each is now failed and can be continued")]
    private static partial void Recovered(ILogger logger, int count);

    [LoggerMessage(EventId = 1036, Level = LogLevel.Error, Message = "A write the engine depends on failed, store result {ResultCode}")]
    private static partial void StoreWriteFailed(ILogger logger, int resultCode);

    [LoggerMessage(EventId = 1037, Level = LogLevel.Error, Message = "The provider adapter threw {ExceptionType}; the turn ends as failed")]
    private static partial void AdapterThrew(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 1315, Level = LogLevel.Warning, Message = "A reply could not be read as Markdown ({ExceptionType}); what could not is shown as its text")]
    private static partial void ReplyShownAsText(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 1038, Level = LogLevel.Information, Message = "Thread {DeletedThreadId} deleted with everything it owned")]
    private static partial void ThreadDeleted(ILogger logger, string deletedThreadId);

    [LoggerMessage(EventId = 1039, Level = LogLevel.Error, Message = "Thread {DeletedThreadId} is deleted, but its {What} could not be removed ({ExceptionType}). It is recorded and will be removed at the next start")]
    private static partial void FilesNotRemoved(ILogger logger, string deletedThreadId, string what, string exceptionType);

    [LoggerMessage(EventId = 1316, Level = LogLevel.Warning, Message = "{Count} deleted threads' folders are kept until the next start: a program still works in them")]
    private static partial void FoldersStillUsed(ILogger logger, int count);

    [LoggerMessage(EventId = 1074, Level = LogLevel.Warning, Message = "Thread {DeletedThreadId} is deleted, but something of its snapshots, its diff or its shells had not ended in time. Its folders are recorded and will be removed at the next start")]
    private static partial void FilesLeftForNextStart(ILogger logger, string deletedThreadId);

    [LoggerMessage(EventId = 1040, Level = LogLevel.Information, Message = "Start-up sweep: {Unfinished} unfinished deletions completed, {Orphans} folders with no thread removed, {Failures} could not be removed")]
    private static partial void Swept(ILogger logger, int unfinished, int orphans, int failures);

    [LoggerMessage(EventId = 1042, Level = LogLevel.Warning, Message = "A tool result named no open call; it is not recorded")]
    private static partial void UnknownToolResult(ILogger logger);

    [LoggerMessage(EventId = 1043, Level = LogLevel.Error, Message = "A blob could not be written ({ExceptionType}); the run stops")]
    private static partial void BlobNotWritten(ILogger logger, string exceptionType);

    // Section 7: names, kinds and sizes only. Never a tool's input, target, output, tail, a path or a pattern.
    [LoggerMessage(EventId = 1044, Level = LogLevel.Information, Message = "Tool call: {Tool}, effect {Effect}, verdict {Verdict}, {InputChars} input characters, in blob {InBlob}")]
    private static partial void ToolCalled(ILogger logger, string tool, ToolEffect effect, ToolVerdict verdict, int inputChars, bool inBlob);

    [LoggerMessage(EventId = 1045, Level = LogLevel.Information, Message = "Tool result: {Tool}, {Outcome}, {OutputChars} output characters, {OmittedBlocks} blocks omitted, open {Milliseconds} ms")]
    private static partial void ToolFinished(ILogger logger, string tool, string outcome, int outputChars, int omittedBlocks, long milliseconds);
}
