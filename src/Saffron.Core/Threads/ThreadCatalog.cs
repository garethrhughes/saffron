using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>Why a turn was stopped. Quit: the app is closing (feature 0003, section 9).</summary>
internal enum StopReason { None, Pause, Delete, StorageFailed, Quit }

/// <summary>
/// A call that waits for the user (feature 0003, section 6.1): the request event, the call's row, what the card
/// shows, what Always allow would store, and the answer the bridge handler waits for.
/// </summary>
internal sealed class PendingApproval(long requestSeq, long callSeq, string callId, ApprovalCard card, Permissions.CommandOffer offer, string? command, long askedAt, Providers.ToolEffect effect, string? commandKey = null)
{
    public long RequestSeq { get; } = requestSeq;

    public long CallSeq { get; } = callSeq;

    public string CallId { get; } = callId;

    /// <summary>The folder of the project command it runs (feature 0051, AC-13), as the thread's rule keeps it; empty for the top folder's.</summary>
    public string ProjectFolder { get; init; } = string.Empty;

    /// <summary>For a check of several projects, every folder and line its request's event holds (feature 0051, AC-13); null for any other.</summary>
    public IReadOnlyList<CheckLinePayload>? Lines { get; init; }

    /// <summary>With <see cref="Lines"/>, what the checker knows each one asked about by.</summary>
    public IReadOnlyList<string>? LineKeys { get; init; }

    /// <summary>
    /// The card as it shows when this request is the oldest; MoreWaiting is set when it is posted. Its number is the request's, until
    /// <see cref="AskAnew"/>: an answer is to the card the user saw.
    /// </summary>
    public ApprovalCard Card { get; private set; } = card;

    public Permissions.CommandOffer Offer { get; } = offer;

    public string? Command { get; } = command;

    /// <summary>For a command, what the checker knows it by again (<see cref="CheckerHistory.KeyOf"/>); null for any other.</summary>
    public string? CommandKey { get; } = commandKey;

    /// <summary>The clock's timestamp when the user was asked.</summary>
    public long AskedAt { get; } = askedAt;

    /// <summary>What its request's event says of the approving agent, one of <see cref="CheckerOutcomes"/>; null while it was off.</summary>
    public string? CheckedAs { get; init; }

    /// <summary>
    /// Feature 0056, AC-13: for a command, reads again what the rules go by, and gives the rules as they then are, to be asked under the thread's lock, and whether what was read is
    /// out of date by that moment. Null for a call that is no command.
    /// </summary>
    public Func<Task<Func<(Permissions.PermissionEvaluation Evaluation, bool OutOfDate)>>>? LookAgain { get; init; }

    /// <summary>What the call does, for All threads' sentence (feature 0037, AC-11).</summary>
    public Providers.ToolEffect Effect { get; } = effect;

    public TaskCompletionSource<PermissionDecision> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Whether the store took the request, once it has said (issue #55). The card is up before that, so an answer waits for it: one to a
    /// request that was never saved is not taken.
    /// </summary>
    public TaskCompletionSource<bool> Saved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The store has the request.</summary>
    public bool IsSaved => Saved.Task is { IsCompletedSuccessfully: true, Result: true };

    /// <summary>For a call of a connection's tool (feature 0039): what an answer to its card can give; null for any other.</summary>
    public PendingConnection? Connection { get; set; }

    /// <summary>
    /// Another call of the tool was cut off while this one waits (AC-18): its card says so from now on, and is another card, so that an allow
    /// pressed on the one before is not taken for one given with the warning. Under the thread's lock.
    /// </summary>
    public void AskAnew(PendingConnection connection, string ruleSentence, long cardSeq)
    {
        Connection = connection with { AfterCutOff = true };
        Card = Card with { RequestSeq = cardSeq, RuleSentence = ruleSentence, Connection = Card.Connection! with { AfterCutOff = true } };
    }

    /// <summary>Who decided it when its turn ended before the store had said, for the decision written once it is saved; null otherwise. Set under the thread's lock.</summary>
    public string? ClosedBy { get; set; }
}

/// <summary>The connection's tool a card asks about, as it was offered (feature 0039).</summary>
/// <param name="OffersThread">The card can give the thread an allowance for it (AC-8). Never in a project's workflow.</param>
/// <param name="Accepts">The tool as it is now, when it is on Allow but was described in another way (AC-10); null otherwise.</param>
/// <param name="Changed">How that tool differs from what was seen; null when it does not.</param>
/// <param name="AfterCutOff">An earlier call may have taken effect, so only the user's own answer lets this one through (AC-18).</param>
internal sealed record PendingConnection(
    Storage.ConnectionToolKey Key, string Definition, bool OffersThread, Storage.KeptConnectionDefinition? Accepts, Connections.ConnectionToolChange? Changed, bool AfterCutOff);

/// <summary>A call of a connection's tool that was let through (feature 0039), until its turn's step ends. Under the thread's lock.</summary>
internal sealed class ConnectionCall(long seq, Storage.ConnectionToolKey key)
{
    public long Seq { get; } = seq;

    public Storage.ConnectionToolKey Key { get; } = key;

    /// <summary>Saffron gave its last word that it may be sent: from here on it may have taken effect.</summary>
    public bool Sent { get; set; }

    /// <summary>The runtime has a result for it, so it is not sent any more if it was not yet.</summary>
    public bool HasResult { get; set; }

    /// <summary>It is among the thread's calls that were cut off, or was until the user was told of it.</summary>
    public bool IsCutOff { get; set; }

    /// <summary>What the server answered; null while it has not.</summary>
    public Connections.ConnectionAnswer? Answer { get; set; }

    /// <summary>One of <see cref="Connections.ConnectionCodes"/>: why there is no answer.</summary>
    public string? Problem { get; set; }
}

/// <summary>What Saffron says of a command in its row: all of it, the lines drawn under the row, and what the opened row shows; null for one that opens to its output.</summary>
internal sealed record RowWords(string Whole, WhyLines Lines, WhyOpened? Opened)
{
    /// <summary>What refused it, with the detail only the user is told.</summary>
    public static RowWords Of(string reason, Commands.RefusalDetail? detail) => new(Commands.SandboxMessages.For(reason, detail), Commands.RefusalLines.For(reason, detail),
        new WhyOpened(Commands.SandboxMessages.For(reason), Commands.RefusalLines.Apart(reason, detail)));

    /// <summary>Its name alone: a log or an exception must never hold a path.</summary>
    public override string ToString() => nameof(RowWords);
}

/// <summary>A tool call whose result has not arrived: what its row shows, and when it opened.</summary>
/// <param name="Tool">The name as its event has it, which is the one to decide by; a row shows it on one line, cut.</param>
/// <param name="Target">What the call was for as its event has it: a row shows it on one line, with hidden characters as codes.</param>
/// <param name="Origin">Feature 0034, AC-9: for a workflow's run of a project command, where its line came from; null otherwise.</param>
/// <param name="Run">Feature 0044: for a command, what its tab needs; null otherwise.</param>
internal sealed record OpenToolCall(string CallId, long Seq, string Tool, ToolKind Kind, string Target, long OpenedAt, ProjectCommandOrigin? Origin = null, CommandRun? Run = null)
{
    /// <summary>The row the thread's observers were last given for it: the record says only that it was asked for, so whoever opens the thread now gets this one.</summary>
    public ToolCallItem? Shown { get; init; }

    /// <summary>With <see cref="Origin"/>, the project command's name, as it is shown.</summary>
    public string? CommandName { get; init; }

    /// <summary>For a search, how its target is drawn.</summary>
    public SearchShown? Search { get; init; }

    /// <summary>The call's row with <paramref name="status"/>.</summary>
    public ToolCallItem Row(ToolCallStatus status, string? tail = null, ToolCallDecision decision = ToolCallDecision.None, bool network = false, RegistryUse? registries = null) =>
        new(Seq, Text.ServerText.ToolName(Tool), Kind, Text.ServerText.OnOneLine(Target), status, tail, decision, network, registries) { CommandOrigin = Origin, CommandName = CommandName, Run = Run, Search = Search, CallEnd = Kind == ToolKind.Connection ? ThreadEngine.CallEndOf(tail) : ConnectionCallEnd.None };
}

/// <summary>A turn that is running: how to stop it, and why it was stopped.</summary>
internal sealed class ActiveTurn(CancellationTokenSource stop) : IDisposable
{
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _reason;

    public CancellationToken Token { get; } = stop.Token;

    /// <summary>
    /// What the send check approved for this turn: the pin it runs (infosec F9). A workflow's next step is checked again at
    /// the handoff and runs on that check's approval (feature 0013, infosec I-3); set then under the thread's lock.
    /// </summary>
    public RuntimeApproval? Approval { get; set; }

    /// <summary>The sandbox policy of the turn's commands (feature 0006, section 3.3), set once its folder is known; null before, and for a turn that never started.</summary>
    public Commands.SandboxPolicy? CommandPolicy { get; set; }

    /// <summary>The folder the turn's runtime works in and its kind, set with <see cref="CommandPolicy"/>: what a file check looks in (feature 0038).</summary>
    public (string Path, FolderKind Kind)? WorkingFolder { get; set; }

    /// <summary>The empty stubs the adapter said its runtime made this turn (issue #2); read and written under the thread's lock.</summary>
    public IReadOnlyList<string> RuntimeStubs { get; set; } = [];

    /// <summary>
    /// What the running step was sent for <c>thread.diff</c> (feature 0018, DQ-195); null when it was given none, or its
    /// message was not the composed one. Set as the step's message is composed and taken by the step's end; read and written
    /// under the thread's lock.
    /// </summary>
    public GivenDiff? GivenDiff { get; set; }

    /// <summary>What <see cref="GivenDiff"/> holds, cleared so a later step of the turn does not record it.</summary>
    public GivenDiff? TakeGivenDiff()
    {
        GivenDiff? given = GivenDiff;
        GivenDiff = null;
        return given;
    }

    /// <summary>
    /// Whether the session of the agent's reply that runs has begun (issue #80); null for a step Saffron runs itself. Read and
    /// written by the turn's own flow.
    /// </summary>
    public bool? SessionBegan { get; set; }

    /// <summary>
    /// The writes of the turn's start when the store refused them, for the turn's end to make first: the user's message is one of
    /// them, and is shown (issue #80). Set and read by the turn's own flow.
    /// </summary>
    public IReadOnlyList<WriteOp> RefusedStart { get; set; } = [];

    /// <summary>Completes when the turn has ended and everything it wrote is committed.</summary>
    public Task Completion => _done.Task;

    public void MarkDone() => _done.TrySetResult();

    /// <summary>
    /// Completed when the snapshot of this turn's end is over, however it ends; null when none is owed (feature 0005,
    /// section 6.1). Set under the thread's lock where the turn is taken off the thread, so the next turn finds it.
    /// </summary>
    public TaskCompletionSource? AfterTurn { get; set; }

    /// <summary>
    /// The step whose agent the provider is running now; null between steps and for one Saffron runs itself. A call of a connection's tool
    /// is made only for it (feature 0039). Read and written under the thread's lock.
    /// </summary>
    public string? AgentStep { get; set; }

    /// <summary>The turn's end is committed: its snapshot may start (section 6.3).</summary>
    public bool EndCommitted { get; set; }

    /// <summary>Requests that were waiting when the turn was stopped; their decisions are written with the turn's end. Touched under the thread's lock.</summary>
    public List<PendingApproval> StoppedRequests { get; } = [];

    public StopReason Reason => (StopReason)Volatile.Read(ref _reason);

    /// <summary>Stops the turn. The first reason given is the one that counts.</summary>
    public void Stop(StopReason reason)
    {
        if (Interlocked.CompareExchange(ref _reason, (int)reason, (int)StopReason.None) == (int)StopReason.None)
        {
            try
            {
                stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The turn ended by itself between the caller finding it and stopping it.
            }
        }
    }

    /// <summary>
    /// Tells the provider to stop without giving a reason: the turn is already ending for a reason of its own
    /// (a write failed), and the provider's stream must be brought to its end before it is let go of.
    /// </summary>
    public void Abort()
    {
        try
        {
            stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already over.
        }
    }

    public void Dispose() => stop.Dispose();
}

/// <summary>
/// A thread's title call (feature 0029): how to stop it, and its task, which completes once the call is over and tidied.
/// <see cref="Ended"/> is set under the thread's lock just before <see cref="Stop"/> is disposed, so a stop made under that lock
/// never touches a disposed source.
/// </summary>
internal sealed record TitleCall(CancellationTokenSource Stop, Task Done, bool Ended = false);

/// <summary>One thread while the app runs. Its fields change only under <see cref="Gate"/>.</summary>
internal sealed class ThreadEntry(string id, string title, DateTimeOffset createdAt, RunSlots slots)
{
    private ThreadState _state;

    public Lock Gate { get; } = new();

    public string Id { get; } = id;

    /// <summary>The first line of its task, until a title call gives a better one (feature 0029); changed under <see cref="Gate"/>.</summary>
    public string Title { get; set; } = title;

    /// <summary>
    /// Which title <see cref="Title"/> is: a first line is task text and never reaches a notification (feature 0037, AC-14).
    /// Changed with it, under <see cref="Gate"/>.
    /// </summary>
    public ThreadTitleSource TitleSource { get; set; }

    /// <summary>
    /// The thread's title call while it is out (feature 0029): its stop and its task, which ends once the call's folders are gone.
    /// Set once, as the thread is made; read under <see cref="Gate"/> by deletion and quit, which stop it and wait for it.
    /// </summary>
    public TitleCall? Naming { get; set; }

    /// <summary>What the user turned the checker on with (feature 0046, AC-1); null while it is off, as in every new thread. A new record each time it is turned on.</summary>
    public ThreadCheckerRecord? Checker { get; set; }

    /// <summary>It was turned off in this run and the database didn't take that, so it would be on again after a restart.</summary>
    public bool CheckerOffNotSaved { get; set; }

    /// <summary>How often it was turned off since the thread was loaded: a yes on its way when it goes up doesn't count. Under <see cref="Gate"/>.</summary>
    public int CheckerOffs { get; set; }

    /// <summary>The last write that turned it off. Under <see cref="Gate"/>.</summary>
    public Task CheckerOffWrite { get; set; } = Task.CompletedTask;

    /// <summary>One yes, or one more try to store a no, at a time. Never disposed: no wait handle is ever asked of it.</summary>
    public SemaphoreSlim CheckerSwitching { get; } = new(1, 1);

    /// <summary>The exact model a reply named where another was expected, for the user to confirm; null once the switch was off.</summary>
    public ReportedModel? CheckerReported { get; set; }

    /// <summary>The check under way, or the last one.</summary>
    public CheckCall? Check { get; set; }

    /// <summary>When it completes, the thread's one place for a check is free (AC-12b). Never faults.</summary>
    public Task LastChecking { get; set; } = Task.CompletedTask;

    /// <summary>How often the user said no to a command since the thread was loaded: a check under way when it goes up is of no use any more.</summary>
    public int UserDenials { get; set; }

    /// <summary>Feature 0056, AC-10 to AC-10b: what the stored answers say against running a command unasked, as last read. Replaced, never changed. Under <see cref="Gate"/>.</summary>
    public UnaskedHistory Unasked { get; set; } = UnaskedHistory.Empty;

    /// <summary>The seq of the newest event that can change <see cref="Unasked"/> (<see cref="UnaskedHistory.Counts"/>), whether it is written yet or not. Under <see cref="Gate"/>.</summary>
    public long LastAnswerSeq { get; set; }

    /// <summary>
    /// Feature 0056, AC-10: by its key, each command the user said no to while Saffron runs, and what it starts: theirs until they allow it, also when the store couldn't keep the
    /// no, so that <see cref="Unasked"/> doesn't know of it. Under <see cref="Gate"/>.
    /// </summary>
    public Dictionary<string, DenialInMemory> Denials { get; } = new(StringComparer.Ordinal);

    /// <summary>What each open call's row says of the checker, by call id: its answer, or null while it decides.</summary>
    public Dictionary<string, CheckedPayload?> CheckerNotes { get; } = new(StringComparer.Ordinal);

    public DateTimeOffset CreatedAt { get; } = createdAt;

    /// <summary>The project the thread belongs to; null for a Scratchpad thread (feature 0004, section 2.1).</summary>
    public string? ProjectId { get; init; }

    /// <summary>
    /// ADR 0081, point 10: the repositories this thread's commands made, for a thread that keeps them
    /// (<see cref="ThreadEngine.KeepsRepositories"/>), made on first use. In memory only: a thread opened again knows none.
    /// </summary>
    public Commands.ThreadRepositories? Repositories { get; set; }

    /// <summary>Feature 0055, AC-12: the <c>/tmp</c> the thread's agents share, made on first use. Under its lock.</summary>
    public Commands.ThreadTemporary? Temporary { get; set; }

    /// <summary>Where a project thread runs; null for a Scratchpad thread. Read once at load, written once at creation.</summary>
    public WorkspaceRecord? Workspace { get; init; }

    /// <summary>
    /// The thread's state. Setting it takes or gives back its slot, or its place in the queue (feature 0037, ADR 0077 point 5), so no
    /// writer of the state, an undo after a refused write included, has a call of its own to forget. This is the only setter.
    /// </summary>
    public ThreadState State
    {
        get => _state;
        set
        {
            _state = value;
            if (value != ThreadState.Stopped)
            {
                StoppedByUser = false;
            }

            slots.Follow(this, value);
        }
    }

    /// <summary>
    /// The thread is Stopped by the user's own Stop, not paused and not stopped by Saffron (feature 0047, DQ-261, DQ-433). Not stored: read from the thread's events at load (<see cref="ThreadEngine"/>), and gone once the thread leaves Stopped.
    /// </summary>
    public bool StoppedByUser { get; set; }

    /// <summary>
    /// A deletion the store refused left the thread as it was (feature 0037, AC-7): the place in the queue it gave up as the deletion
    /// began is taken again. Under <see cref="Gate"/>, once <see cref="Deleted"/> is false.
    /// </summary>
    public void TakePlaceAgain() => slots.Follow(this, _state, again: true);

    public ThreadStateReason Reason { get; set; }

    public string ModelAlias { get; set; } = string.Empty;

    /// <summary>The agent the thread runs, from its copy (feature 0007); null for the built-in assistant.</summary>
    public ThreadAgent? Agent { get; set; }

    /// <summary>
    /// The built-in assistant's own skills, from the thread's copy (feature 0038, AC-2); empty for a thread from before them, with an
    /// agent or with a workflow.
    /// </summary>
    public IReadOnlyList<CarriedSkill> AssistantSkills { get; set; } = [];

    /// <summary>
    /// The thread's copy of its agent when that copy can no longer be read (review 0001, 3a M-1): <see cref="Agent"/> is
    /// null, but the thread is not the assistant. Every turn fails before the provider is started, with no tools.
    /// </summary>
    public ThreadCopyRecord? UnreadableCopy { get; set; }

    /// <summary>
    /// The workflow the thread runs, from its copy (feature 0013, section 4.1): its steps, cursor, outputs and step sessions.
    /// <see cref="Agent"/> is then the agent of the step that runs, or after the end of the last step.
    /// </summary>
    public ThreadWorkflow? Workflow
    {
        get;
        set
        {
            field = value;
            if (value is not null)
            {
                // Feature 0051, AC-15: the thread's copy as it is at each walk, since command-finder can add to it.
                value.CheckFolders = () => ThreadEngine.FoldersToCheck(CommandSet);
            }
        }
    }

    /// <summary>
    /// The thread's copy of its workflow when that copy can no longer be read (feature 0013, section 3; infosec, review 0001
    /// fixes, M-1): the thread is a workflow thread, never the assistant. Every turn fails before the provider is started, with no tools.
    /// </summary>
    public WorkflowCopyRecord? UnreadableWorkflow { get; set; }

    /// <summary>
    /// Feature 0039: what the thread was last told its turns go without for as long as nothing changes, so it is said once. In memory: a
    /// thread opened again is told again. Under <see cref="Gate"/>.
    /// </summary>
    public IReadOnlyList<Connections.ConnectionLeftOut> ConnectionsSaid { get; set; } = [];

    /// <summary>Feature 0039, AC-5: the connection tools a runtime left out of this thread's turns, not offered to it again. In memory. Under <see cref="Gate"/>.</summary>
    public HashSet<Connections.ConnectionToolNotTaken> ConnectionToolsNotTaken { get; } = [];

    /// <summary>
    /// Feature 0039, AC-8: the connections' tools the user allowed in the thread, each with its definition then, in the order given. Under
    /// <see cref="Gate"/>.
    /// </summary>
    public OrderedDictionary<Storage.ConnectionToolKey, string> ConnectionAllowances { get; } = [];

    /// <summary>As <see cref="AllowancesNotSaved"/>, for the connections' tools.</summary>
    public List<Storage.ConnectionToolKey> ConnectionAllowancesNotSaved { get; } = [];

    /// <summary>
    /// Feature 0039, AC-18: calls that were sent and never answered, by the seq of their <c>tool_call</c>, until the user has been told on the
    /// tool's next card and let it through. As the store has them.
    /// </summary>
    public Dictionary<long, Storage.ConnectionToolKey> CutOffConnectionCalls { get; } = [];

    /// <summary>The running step's calls of connections' tools that were let through, by call id (feature 0039).</summary>
    public Dictionary<string, ConnectionCall> ConnectionCalls { get; } = new(StringComparer.Ordinal);

    /// <summary>The ids of the turn's calls of connections' tools that were decided: none is made a second time (feature 0039, AC-18).</summary>
    public HashSet<string> ConnectionCallIds { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Calls of connections' tools the stream told of, by call id, before Core was asked (feature 0039): the row is made from what Core is
    /// asked, as only that is sent. One Core is never asked about has its row when its result comes.
    /// </summary>
    public Dictionary<string, (Providers.ToolCallStarted Call, Storage.ConnectionToolKey Key)> ConnectionStarts { get; } = new(StringComparer.Ordinal);

    /// <summary>The provider the thread was made with: its files are kept under this id, whichever provider is current.</summary>
    public string ProviderId { get; init; } = string.Empty;

    /// <summary>The provider's session handle, once a session has started.</summary>
    public string? Session { get; set; }

    public long NextSeq { get; set; } = 1;

    /// <summary>The highest sequence number that is an event (written or queued).</summary>
    public long LastEventSeq { get; set; }

    /// <summary>When its last event was written, or, until it has one in this run of the app, when its row last changed (feature 0037, AC-11).</summary>
    public DateTimeOffset LatestActivity { get; set; } = createdAt;

    public ActiveTurn? Turn { get; set; }

    /// <summary>How many turns have begun in this run of the app: what was read of the thread is out of date once it moves. Under <see cref="Gate"/>.</summary>
    public int TurnsBegun { get; set; }

    public LiveMessage? Live { get; set; }

    /// <summary>The turn's tool calls that have no result yet, by the runtime's call id (feature 0002, section 4.2).</summary>
    public Dictionary<string, OpenToolCall> OpenCalls { get; } = new(StringComparer.Ordinal);

    /// <summary>Calls that finished (succeeded, failed or denied) in the current or last step; the failure card counts them.</summary>
    public int FinishedCalls { get; set; }

    /// <summary>Calls waiting for the user, oldest first (feature 0003, section 6.1). The card shows the first.</summary>
    public List<PendingApproval> Pending { get; } = [];

    /// <summary>The thread's Always-allow rules, loaded when its first turn starts and only appended to (section 5.3); null before.</summary>
    public List<Permissions.CommandRule>? Rules { get; set; }

    /// <summary>
    /// The thread allowances the user gave and has not withdrawn (feature 0031, AC-4 and AC-6): read at load, empty for a new
    /// thread. Only <c>AnswerAsync</c> adds to it and <c>WithdrawAllowanceAsync</c> takes from it.
    /// </summary>
    public HashSet<ThreadAllowance> Allowances { get; } = [];

    /// <summary>Feature 0031, round 2 (infosec L-6): allowances withdrawn in memory whose withdrawal the store has not taken.</summary>
    public HashSet<ThreadAllowance> AllowancesNotSaved { get; } = [];

    /// <summary>The tail a denied call's row shows, by call id, set when the hub denied it (section 6.4).</summary>
    public Dictionary<string, string> DeniedTails { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// By call id, what Saffron says of a command it didn't run, or whose end it couldn't read, until its row is written: over <see cref="DeniedTails"/> (feature 0047,
    /// D-2). It can name a path or the program holding a socket: shown to the user, kept in the row's event, never sent to a provider (D-S24).
    /// </summary>
    public Dictionary<string, RowWords> SaffronSays { get; } = new(StringComparer.Ordinal);

    /// <summary>A check of one of Saffron's own files is running (feature 0038, AC-11): one at a time in a thread.</summary>
    public bool CheckingFile { get; set; }

    /// <summary>What open calls that checked a file found, by call id (feature 0038, AC-10): their row and result say so.</summary>
    public Dictionary<string, FileCheckResult> FileChecks { get; } = new(StringComparer.Ordinal);

    /// <summary>Who decided an open call, by call id, when the user was asked or a rule they made allowed it (DQ-41).</summary>
    public Dictionary<string, ToolCallDecision> Decisions { get; } = new(StringComparer.Ordinal);

    /// <summary>Open calls the user allowed with the network, by call id (feature 0024, AC-6): their row and result say so.</summary>
    public HashSet<string> Networked { get; } = new(StringComparer.Ordinal);

    /// <summary>The turn has opened a message: later messages of the reply carry no model line (DQ-17).</summary>
    public bool ReplyStarted { get; set; }

    /// <summary>Open calls a fixed rule refused, by call id: their result is written <c>refused</c> (DQ-58).</summary>
    public HashSet<string> Refused { get; } = new(StringComparer.Ordinal);

    /// <summary>The sign-off card while a workflow's gate waits for the user (feature 0016, section 5); null otherwise.</summary>
    public GateCard? GateCard { get; set; }

    /// <summary>The step execution id of the gate that waits, which its <c>step_finished</c> carries; null while none does.</summary>
    public string? GateExecution { get; set; }

    /// <summary>
    /// Feature 0035, AC-1: the step execution id of the <c>publish</c> step the thread is held at, which its <c>step_finished</c>
    /// carries; null while it is not held. Read again from the step's <c>step_started</c> after a restart.
    /// </summary>
    public string? PublishExecution { get; set; }

    /// <summary>
    /// One push at a time for the thread (feature 0035): a second press while git runs is refused, never queued; Finish and
    /// Stop at a publish stop are refused while it is held. It goes with the entry when the thread is deleted.
    /// </summary>
    public SemaphoreSlim PushGate { get; } = new(1, 1);

    /// <summary>The thread's pull request (feature 0036, AC-13), as its row holds it; null before it has one. Under <see cref="Gate"/>.</summary>
    public Storage.PullRequestRecord? PullRequest { get; set; }

    /// <summary>The checks line (feature 0036, AC-10), in memory only: a restart shows it waiting until the next read.</summary>
    public Contracts.Commits.ChecksLine Checks { get; set; } = Contracts.Commits.ChecksLine.Waiting;

    /// <summary>The merge watch's last problem (feature 0036, AC-11), in memory only; null when its last check succeeded.</summary>
    public string? WatchProblem { get; set; }

    /// <summary>
    /// What the merged pull request's worktree waits for (feature 0045, AC-5a): <see cref="Contracts.Commits.MergeWatchStatus.WaitsForShell"/>,
    /// <see cref="Contracts.Commits.MergeWatchStatus.WaitsForProgram"/> or nothing; in memory only.
    /// </summary>
    public Contracts.Commits.MergeWatchStatus? WaitsFor { get; set; }

    /// <summary>Why the merge watch kept everything (feature 0036, AC-12), one of <see cref="WorktreeKeptReasons"/>; read again from the newest <c>worktree_kept</c> at load.</summary>
    public string? KeptReason { get; set; }

    /// <summary>
    /// "Remove the worktree once merged" turned on before the pull request is opened (feature 0036, AC-11): held in memory until the
    /// opening writes it to the row. Never remembered for another thread.
    /// </summary>
    public bool RemoveWhenMerged { get; set; }

    /// <summary>The checks wait running for the thread (feature 0036, AC-10); cancelled by "Wait again", a deletion or the engine's stop.</summary>
    public CancellationTokenSource? ChecksWait { get; set; }

    /// <summary>
    /// The seq of the <c>request { kind: rounds_exhausted }</c> while a loop whose rounds ran out asks the user (feature 0016,
    /// section 4; infosec L-1 of streams A and B): only an answer that names it is taken. Null otherwise.
    /// </summary>
    public long? RoundsRequestSeq { get; set; }

    /// <summary>
    /// The thread's system notification, sent or about to be (feature 0037, AC-14): the thread needs the user, finished or
    /// failed. Null once it was answered, ran again or was opened. Under <see cref="Gate"/>.
    /// </summary>
    public string? Notification { get; set; }

    /// <summary>What the thread waits for the user for, until it has its answer (feature 0049, AC-6); null while it needs nothing. Written under <see cref="Gate"/>.</summary>
    public ThreadEngine.UserWait? Wait { get; set; }

    /// <summary>
    /// A turn's end, an answer or a Retry moved the thread to a gate or a loop's question, and the store has not yet said it holds it
    /// (review of stream B, Minor 1; issue #76). Until then, and for good when it refuses, no card is shown and no answer is taken.
    /// </summary>
    public bool QuestionUnsaved { get; set; }

    /// <summary>
    /// The folder the thread's last command ended in, inside its working folder (feature 0006, section 3.4): the next
    /// command starts there. Null at the start of each turn: a turn's first command starts in the working folder.
    /// </summary>
    public string? CommandDirectory { get; set; }

    /// <summary>What each command that ran wrote, kept whole (up to the runner's cap) for its <c>tool_result</c>, by call id, until the result arrives.</summary>
    public Dictionary<string, Commands.CommandResult> CommandResults { get; } = new(StringComparer.Ordinal);

    /// <summary>The turn's commands that were let through and have no result yet, by call id (feature 0044).</summary>
    public Dictionary<string, RunningCommand> RunningCommands { get; } = new(StringComparer.Ordinal);

    /// <summary>The failure card while the thread is Failed; null otherwise (section 5.2).</summary>
    public FailureCard? Failure { get; set; }

    public bool Deleted { get; set; }

    /// <summary>The thread's written snapshots, in <c>n</c> order (feature 0005, section 7.1): read once at load, appended to as each is written.</summary>
    public List<SnapshotRecord> Snapshots { get; } = [];

    /// <summary>
    /// One snapshot or diff at a time on the thread's store (section 6.3). Captures, writes, a diff's git and deletion all
    /// take it. Never disposed: no wait handle is ever asked of it.
    /// </summary>
    public SemaphoreSlim SnapshotGate { get; } = new(1, 1);

    /// <summary>
    /// The newest snapshot nobody waits for: a turn's end, or a catch-up at start. The thread's next turn waits for it
    /// before taking its own. Never faults.
    /// </summary>
    public Task SnapshotTail { get; set; } = Task.CompletedTask;

    /// <summary>Cancelled when the thread is deleted or the app is leaving: a snapshot or a diff of the thread that is running stops.</summary>
    public CancellationTokenSource SnapshotStop { get; set; } = new();

    /// <summary>A snapshot is being taken now.</summary>
    public bool Recording { get; set; }

    /// <summary>The thread's last snapshot could not be written (section 6.3, AC-7).</summary>
    public bool ChangesNotRecorded { get; set; }

    /// <summary>An attempt failed since the last written snapshot: the next written one is marked as covering a gap (section 5).</summary>
    public bool SnapshotGap { get; set; }

    /// <summary>A step of the thread's own has begun its work since the last snapshot, so what the next one finds changed may be the thread's (issue #114).</summary>
    public bool WorkedSinceSnapshot { get; set; }

    /// <summary>
    /// Feature 0034, AC-4 (ADR 0074 point 8): the project's effective commands as the thread took them when it started, each
    /// with its source and acceptance; empty for a Scratchpad thread or a project with none. Never read from the project or
    /// its store again.
    /// </summary>
    public Projects.ProjectCommandSet CommandSet { get; set; } = Projects.ProjectCommandSet.Empty;

    /// <summary>
    /// Feature 0023 (infosec L-3), feature 0034 AC-5: the project's commands the thread lists, for Saffron's preamble and an
    /// agent's call of a listed line: detected and the user's, and the file's and an agent's once accepted; empty for none.
    /// </summary>
    public IReadOnlyDictionary<string, string> ProjectCommands => CommandSet.Listed;

    /// <summary>Feature 0034, AC-7: what the acceptance card that waits asks to accept; null when none waits.</summary>
    public Projects.CommandsAsked? CommandsAsked { get; set; }

    /// <summary>The thread was made by this run of the app and its first turn has not taken its snapshot yet: that one is the baseline.</summary>
    public bool AwaitsBaseline { get; set; }

    /// <summary>Ticks when a snapshot starts, ends or fails: the Changes panel's observers look again.</summary>
    public Broadcaster<bool> ChangeTicks { get; } = new();

    /// <summary>The last list of changed files made for each scope: what a file's id names (section 9.1). At most 2,000 entries each.</summary>
    public Dictionary<Contracts.Changes.ChangesScope, Changes.ListedChanges> Lists { get; } = [];

    public List<ThreadSubscription> Subscribers { get; } = [];

    /// <summary>Changes made under the lock that the observers have not been given yet.</summary>
    public List<ThreadDelta> Outbox { get; } = [];

    public Broadcaster<EventLogRow> LogRows { get; } = new();

    /// <summary>Every event, as it is numbered, for Stages and an opened row's observers (feature 0018, section 1 and AC-6).</summary>
    public Broadcaster<Storage.StoredEvent> StageEvents { get; } = new();

    public ThreadRow Row => new(new ThreadId(Id), ShownTitle, State, Reason) { StoppedByUser = StoppedByUser };

    /// <summary>The title as every row and header draws it: one an older build stored can hold a hidden character.</summary>
    public string ShownTitle => ThreadTitles.Shown(Title);

    /// <summary>
    /// Takes the lock for one change to the thread. When it is released, every delta queued meanwhile goes to
    /// each observer as one unit, so no batch can show half of a change (a new message without the state that
    /// came with it).
    /// </summary>
    public Transaction Enter()
    {
        Gate.Enter();
        return new Transaction(this);
    }

    /// <summary>
    /// A <c>ref struct</c> on purpose: the lock belongs to a thread, so an <c>await</c> while it is held must not compile (infosec over
    /// the fix of issue #55, M-1). One did, and kept the thread's lock for ever.
    /// </summary>
    internal readonly ref struct Transaction(ThreadEntry entry) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                if (entry.Outbox.Count > 0)
                {
                    foreach (ThreadSubscription subscriber in entry.Subscribers)
                    {
                        subscriber.Post(entry.Outbox);
                    }

                    entry.Outbox.Clear();
                }
            }
            finally
            {
                entry.Gate.Exit();
            }
        }
    }
}

/// <summary>
/// The threads and the selection, as the side panel shows them. Scratchpad rows are ordered by their latest activity,
/// a project's threads newest first. The threads waiting on the user are kept in the order they started waiting
/// (the top bar's pill, delta 2026-12-01 items 18 and 19). Everything here changes under <see cref="Gate"/>, and each
/// change is published as a workspace delta.
/// </summary>
internal sealed class ThreadCatalog
{
    private readonly List<ThreadEntry> _ordered = [];
    private readonly Dictionary<string, ThreadEntry> _byId = new(StringComparer.Ordinal);
    private readonly List<ThreadEntry> _waiting = [];

    public Lock Gate { get; } = new();

    public Broadcaster<WorkspaceDeltaBatch> Deltas { get; } = new();

    /// <summary>Ticks when the number of working threads may have changed.</summary>
    public Broadcaster<bool> WorkingChanged { get; } = new();

    /// <summary>
    /// Ticks for All threads (feature 0037, AC-11): the thread whose row may have changed, or null when any may have. An observer
    /// reads the thread itself, once it is told, so this may be published under any lock.
    /// </summary>
    public Broadcaster<ThreadEntry?> AllRowsChanged { get; } = new();

    public WorkspaceSelection Selection { get; private set; } = new NewThreadSelected(new ScratchpadSource());

    public ThreadEntry? Find(ThreadId id)
    {
        lock (Gate)
        {
            return id.Value is not null && _byId.TryGetValue(id.Value, out ThreadEntry? entry) ? entry : null;
        }
    }

    public IReadOnlyList<ThreadEntry> All()
    {
        lock (Gate)
        {
            return [.. _ordered];
        }
    }

    /// <summary>The Scratchpad's threads, the one with the latest activity first.</summary>
    public IReadOnlyList<ThreadRow> Rows() => ProjectRows(null);

    /// <summary>The threads waiting on the user, the one that has waited longest first.</summary>
    public IReadOnlyList<ThreadId> NeedsYou()
    {
        lock (Gate)
        {
            return WaitingIds();
        }
    }

    /// <summary>One project's threads (or the Scratchpad's, for null), newest first (feature 0004, section 2.3).</summary>
    public IReadOnlyList<ThreadRow> ProjectRows(string? projectId)
    {
        lock (Gate)
        {
            return [.. _ordered.Where(entry => entry.ProjectId == projectId).Select(entry => entry.Row)];
        }
    }

    public bool HasProjectThreads(string projectId)
    {
        lock (Gate)
        {
            return _ordered.Any(entry => entry.ProjectId == projectId);
        }
    }

    public int WorkingCount()
    {
        lock (Gate)
        {
            return _ordered.Count(entry => entry.State == ThreadState.Working);
        }
    }

    /// <summary>
    /// At start, before anyone observes: no delta is published. Whatever was open last time, All threads is, or a new Scratchpad
    /// thread when there are no threads (feature 0037, AC-10).
    /// </summary>
    public void Load(IEnumerable<ThreadEntry> newestFirst)
    {
        lock (Gate)
        {
            foreach (ThreadEntry entry in newestFirst)
            {
                _ordered.Add(entry);
                _byId[entry.Id] = entry;
                if (entry.State == ThreadState.NeedsYou)
                {
                    _waiting.Add(entry);
                }
            }

            Selection = AllOrNew();
        }
    }

    /// <summary>A new thread goes to the top and becomes the selection.</summary>
    public void AddAndSelect(ThreadEntry entry)
    {
        lock (Gate)
        {
            _ordered.Insert(0, entry);
            _byId[entry.Id] = entry;
            Selection = new ThreadSelected(new ThreadId(entry.Id));
            Deltas.Publish(new WorkspaceDeltaBatch([new ThreadRowChanged(entry.Row, entry.ProjectId, Index: 0), new SelectionChanged(Selection)]));
        }

        WorkingChanged.Publish(true);
        AllRowsChanged.Publish(entry);
    }

    /// <summary>
    /// A thread's title changed (feature 0029): its row is sent where it is. A title is not activity, so nothing moves; a thread
    /// already removed is not sent again. The row is read as the thread is now, under this lock, as in <see cref="RowChanged"/>:
    /// a state change published meanwhile is not undone.
    /// <para>
    /// The row's <c>Title</c>, <c>State</c> and <c>Reason</c> are read under the catalog's lock, not the thread's. Each is one
    /// reference or value read, so atomic, and of two publishes the last one wins.
    /// </para>
    /// </summary>
    public void TitleChanged(ThreadEntry entry)
    {
        lock (Gate)
        {
            int index = _ordered.Where(listed => listed.ProjectId == entry.ProjectId).ToList().IndexOf(entry);
            if (index >= 0)
            {
                Deltas.Publish(new WorkspaceDeltaBatch([new ThreadRowChanged(entry.Row, entry.ProjectId, index)]));
            }
        }

        AllRowsChanged.Publish(entry);
    }

    /// <summary>
    /// A Scratchpad thread whose row changed has had activity, so it moves to the top of its list (DQ-19). The row is read as the
    /// thread is now, under this lock, as <see cref="AddAndSelect"/> does: a change is published after the thread's own lock is let
    /// go, so a row taken earlier could undo a title or a state published meanwhile (feature 0029, review item 2).
    /// <para>
    /// The row's <c>Title</c>, <c>State</c> and <c>Reason</c> are read under the catalog's lock, not the thread's. Each is one
    /// reference or value read, so atomic, and of two publishes the last one wins.
    /// </para>
    /// </summary>
    public void RowChanged(ThreadEntry entry)
    {
        lock (Gate)
        {
            ThreadRow row = entry.Row;
            if (entry.ProjectId is null && _ordered.Remove(entry))
            {
                _ordered.Insert(0, entry);
            }

            int index = _ordered.Where(listed => listed.ProjectId == entry.ProjectId).ToList().IndexOf(entry);
            if (index >= 0)
            {
                List<WorkspaceDelta> deltas = [new ThreadRowChanged(row, entry.ProjectId, index)];
                if (row.State == ThreadState.NeedsYou ? AddWaiting(entry) : _waiting.Remove(entry))
                {
                    deltas.Add(new NeedsYouChanged(WaitingIds()));
                }

                Deltas.Publish(new WorkspaceDeltaBatch(deltas));
            }
        }

        WorkingChanged.Publish(true);
        AllRowsChanged.Publish(entry);
    }

    /// <summary>Removes the thread. If it was the selection, All threads becomes it, or a new Scratchpad thread when no thread is left; returns whether it was.</summary>
    public bool Remove(ThreadEntry entry)
    {
        bool wasSelected;
        lock (Gate)
        {
            if (!_byId.Remove(entry.Id))
            {
                return false;
            }

            _ordered.Remove(entry);
            List<WorkspaceDelta> deltas = [new ThreadRowRemoved(new ThreadId(entry.Id))];
            if (_waiting.Remove(entry))
            {
                deltas.Add(new NeedsYouChanged(WaitingIds()));
            }

            wasSelected = Selection is ThreadSelected selected && selected.Id.Value == entry.Id;
            if (wasSelected)
            {
                Selection = AllOrNew();
                deltas.Add(new SelectionChanged(Selection));
            }

            Deltas.Publish(new WorkspaceDeltaBatch(deltas));
        }

        WorkingChanged.Publish(true);
        AllRowsChanged.Publish(entry);
        return wasSelected;
    }

    /// <summary>Returns false, changing nothing, for a thread that does not exist.</summary>
    public bool Select(WorkspaceSelection selection)
    {
        lock (Gate)
        {
            if (selection is ThreadSelected selected && (selected.Id.Value is null || !_byId.ContainsKey(selected.Id.Value)))
            {
                return false;
            }

            Selection = selection;
            Deltas.Publish(new WorkspaceDeltaBatch([new SelectionChanged(selection)]));
            return true;
        }
    }

    /// <summary>Adds a thread that has just started waiting at the end; returns false when it was already waiting.</summary>
    private bool AddWaiting(ThreadEntry entry)
    {
        if (_waiting.Contains(entry))
        {
            return false;
        }

        _waiting.Add(entry);
        return true;
    }

    private WorkspaceSelection AllOrNew() => _ordered.Count > 0 ? new AllThreadsSelected() : new NewThreadSelected(new ScratchpadSource());

    private List<ThreadId> WaitingIds() => [.. _waiting.Select(entry => new ThreadId(entry.Id))];
}
