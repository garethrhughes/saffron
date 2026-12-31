using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;
using Saffron.Core.Permissions;

namespace Saffron.Core.Storage;

/// <summary>
/// Which title a thread has (feature 0037, ADR 0077 point 13): the first line of its task, which is task text and never goes in a
/// notification, or the short name the small model gave it.
/// </summary>
public enum ThreadTitleSource { FirstLine, Named }

/// <summary>A row of <c>thread</c> (feature brief 0001, section 3.2).</summary>
public sealed record ThreadRecord(
    string Id, string? ProjectId, string Title, ThreadState State, ThreadStateReason Reason,
    string ProviderId, string ModelAlias, string? ProviderSession, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    ThreadTitleSource TitleSource = ThreadTitleSource.FirstLine);

/// <summary>A row of <c>event</c>. <paramref name="PayloadJson"/> is one of the payload records in <c>Saffron.Core.Threads</c>.</summary>
/// <param name="BlobRef">The SHA-256 of the blob that holds the payload's large field, or null (feature 0002, section 4.3).</param>
/// <param name="RefSeq">The event this one completes (a <c>tool_result</c> names its <c>tool_call</c>), or null.</param>
public sealed record StoredEvent(string ThreadId, long Seq, string? StepExecutionId, string Kind, DateTimeOffset At, string PayloadJson, string? BlobRef = null, long? RefSeq = null);

/// <summary>A row of <c>message_in_flight</c>: the text of a message that was still streaming at its last checkpoint.</summary>
public sealed record InFlightMessage(string ThreadId, long Seq, string StepExecutionId, string RunId, DateTimeOffset StartedAt, DateTimeOffset CheckpointedAt, string Text);

/// <summary>One change to the store. A closed set; the store applies the ones in a command in order, in one transaction.</summary>
public abstract record WriteOp;

public sealed record InsertThread(ThreadRecord Thread) : WriteOp;

public sealed record UpdateThreadState(string ThreadId, ThreadState State, ThreadStateReason Reason, DateTimeOffset At) : WriteOp;

/// <summary>
/// Replaces a thread's title with the small model's (feature 0029), and marks it <see cref="ThreadTitleSource.Named"/>. Its last
/// activity is left as it was: a title is not activity, so the thread keeps its place. Confidential, as the task it names is.
/// </summary>
public sealed record SetThreadTitle(string ThreadId, string Title) : WriteOp;

/// <param name="Session">Null forgets the session: the provider no longer has it.</param>
public sealed record SetThreadSession(string ThreadId, string? Session, DateTimeOffset At) : WriteOp;

public sealed record AppendEvent(StoredEvent Event) : WriteOp;

public sealed record OpenInFlight(InFlightMessage Message) : WriteOp;

/// <summary>The whole text so far. Only the newest checkpoint of a message in a batch is written.</summary>
public sealed record CheckpointInFlight(string ThreadId, long Seq, string Text, DateTimeOffset At) : WriteOp;

/// <summary>Inserts the message event at the reserved sequence number and deletes the in-flight row.</summary>
public sealed record CloseInFlight(StoredEvent Message) : WriteOp;

/// <summary>Removes the thread; its events, any in-flight row and its copy go with it, and content no other thread copied.</summary>
public sealed record DeleteThread(string ThreadId) : WriteOp;

/// <param name="ValueJson">Null removes the setting.</param>
public sealed record SetSetting(string Key, string? ValueJson, DateTimeOffset At) : WriteOp;

/// <param name="Text">Empty removes the draft.</param>
public sealed record SetDraft(string Scope, string Text, DateTimeOffset At) : WriteOp;

/// <summary>A row of <c>permission_rule</c>: one of a thread's Always-allow rules (feature 0003, section 5.3). Confidential: its words can name files or people.</summary>
/// <param name="DecisionSeq">The seq of the <c>decision</c> event that made it.</param>
public sealed record PermissionRuleRecord(string ThreadId, CommandRule Rule, DateTimeOffset CreatedAt, long DecisionSeq);

/// <summary>A row of <c>live_process</c>: a runtime's process tree that may outlive the app (feature 0003, section 7.4). No content.</summary>
/// <param name="StartTicks">The leader's start time in clock ticks since boot; with the boot id, it names one process.</param>
public sealed record LiveProcessRecord(string RunId, string ThreadId, int Pid, int SessionId, ulong StartTicks, string BootId, DateTimeOffset RecordedAt);

/// <summary>Adds a thread rule. Rules are only ever added; they go with their thread (cascade).</summary>
public sealed record AddPermissionRule(PermissionRuleRecord Rule) : WriteOp;

/// <summary>
/// Feature 0031, AC-4 and AC-6: the thread holds <paramref name="Allowance"/> from now on; given again, it is kept once. Only
/// the user's answer on a command's card writes it.
/// </summary>
/// <param name="DecisionSeq">The seq of the <c>decision</c> event that gave it.</param>
public sealed record GiveThreadAllowance(string ThreadId, Contracts.Threads.ThreadAllowance Allowance, DateTimeOffset At, long DecisionSeq) : WriteOp;

/// <summary>Feature 0031, AC-6: the user withdrew <paramref name="Allowance"/>; nothing happens when the thread did not hold it.</summary>
public sealed record WithdrawThreadAllowance(string ThreadId, Contracts.Threads.ThreadAllowance Allowance) : WriteOp;

/// <summary>The model the user turned a thread's checker on with (feature 0046, AC-1; ADR 0086, point 11).</summary>
/// <param name="Alias">As the provider lists it.</param>
/// <param name="Model">The exact model their yes was for, where it is known.</param>
/// <param name="Untested">They turned it on after the warning that it hasn't passed Saffron's test.</param>
public sealed record ThreadCheckerRecord(string Alias, string? Model, bool Untested)
{
    /// <summary>
    /// Feature 0056, AC-14: which words they turned it on under (<see cref="CheckerExplanations"/>). It has no column: the thread's newest <c>checker_switched</c> event keeps it, and the
    /// engine reads it from there.
    /// </summary>
    public int Explanation { get; init; }
}

/// <summary>The user turned the thread's checker on, or confirmed another model for it. Only their own press writes it.</summary>
public sealed record TurnCheckerOn(string ThreadId, ThreadCheckerRecord Checker, DateTimeOffset At) : WriteOp;

/// <summary>The user turned it off; nothing happens when it wasn't on.</summary>
public sealed record TurnCheckerOff(string ThreadId) : WriteOp;

/// <summary>A connection's tool by the user's name for the connection and the server's for the tool (feature 0039). The second is a server's text: never logged.</summary>
public sealed record ConnectionToolKey(ConnectionRef Connection, string Tool)
{
    /// <summary>Nothing of the user's or the server's.</summary>
    public override string ToString() => nameof(ConnectionToolKey);
}

/// <summary>A row of <c>connection_definition</c> (feature 0039, AC-10): the digests of a tool as it was first seen on Allow, or accepted since, and of its connection's command.</summary>
/// <param name="RunsAs">"-" while the page's change of its connection is under way (feature 0040): for whichever command the file has, and never equal to a listed tool.</param>
/// <param name="Definition">Empty when the digests of its parts are all that is known (feature 0040, AC-29 and AC-30), and are what is compared.</param>
/// <param name="Description">A digest of the server's description, and <paramref name="Schema"/> one of what the tool takes: which of the two changed.</param>
public sealed record KeptConnectionDefinition(ConnectionToolKey Key, string RunsAs, string Definition, string Description, string Schema);

/// <summary>Feature 0039, AC-10: from now on the tool is known as this; it takes the place of what was kept of it.</summary>
public sealed record KeepConnectionDefinition(KeptConnectionDefinition Kept, DateTimeOffset At) : WriteOp;

/// <summary>Feature 0039, AC-10: nothing is kept of the tool any more: it is no longer on Allow, or its connection is gone.</summary>
public sealed record ForgetConnectionDefinition(ConnectionToolKey Key) : WriteOp;

/// <summary>Feature 0039, AC-8: the user allowed the tool in the thread as it is described now; given again, the newer description counts.</summary>
/// <param name="DecisionSeq">The seq of the <c>decision</c> event that gave it.</param>
public sealed record GiveConnectionAllowance(string ThreadId, ConnectionToolKey Key, string Definition, DateTimeOffset At, long DecisionSeq) : WriteOp;

/// <summary>Feature 0039, AC-8: the user took it back, or the tool changed; nothing happens when the thread did not hold it.</summary>
public sealed record WithdrawConnectionAllowance(string ThreadId, ConnectionToolKey Key) : WriteOp;

/// <summary>Feature 0039, AC-18: the call is about to be sent, so from now on it may have taken effect.</summary>
public sealed record NoteConnectionCall(string ThreadId, long CallSeq, ConnectionToolKey Key) : WriteOp;

/// <summary>Feature 0039, AC-18: the server answered the call, it was never sent, or the user was told that it may have taken effect.</summary>
public sealed record ForgetConnectionCall(string ThreadId, long CallSeq) : WriteOp;

/// <summary>Records a runtime's process tree, before anything is sent to it.</summary>
public sealed record NoteLiveProcess(LiveProcessRecord Process) : WriteOp;

/// <summary>Forgets a run's process tree once it is confirmed gone (or swept).</summary>
public sealed record ForgetLiveProcess(string RunId) : WriteOp;

/// <summary>A row of <c>project</c> (feature 0004, section 2.1). Its path and name are personal data: never logged.</summary>
/// <param name="Path">Resolved and absolute; one row per path.</param>
/// <param name="Device">With <paramref name="Inode"/>, the folder's identity when it was added: a folder that moved or was replaced is Missing (section 2.5).</param>
public sealed record ProjectRecord(string Id, string Path, string Name, ulong Device, ulong Inode, int Position, DateTimeOffset AddedAt);

/// <summary>
/// A row of <c>thread_workspace</c>: where a project thread runs (feature 0004, section 2.1). A Scratchpad thread has none.
/// A worktree row carries its branch, base commit and git folders; a checkout row carries git folders only when the
/// project is a repository.
/// </summary>
public sealed record WorkspaceRecord(
    string ThreadId, WorkspaceKind Kind, string WorkingDirectory, string? RepositoryRoot, string? GitDirectory, string? CommonDirectory,
    string? Branch, string? BaseRef, string? BaseCommit, DateTimeOffset CreatedAt);

public sealed record InsertProject(ProjectRecord Project) : WriteOp;

/// <summary>
/// Removes the project's row, and with it its commands and their state (feature 0034). Refused by Core while the project has
/// threads (O-8).
/// </summary>
public sealed record DeleteProject(string ProjectId) : WriteOp;

/// <summary>
/// Feature 0034, AC-1 and AC-2: the project's <c>detected</c> commands are now exactly <paramref name="Commands"/>, found under
/// <paramref name="Fingerprint"/>. Agent and user rows are kept beside them; which wins is decided when a thread starts. Nothing
/// is written for a project that is no longer there.
/// </summary>
public sealed record ReplaceDetectedProjectCommands(string ProjectId, IReadOnlyList<Projects.ProjectCommandLine> Commands, string Fingerprint, DateTimeOffset At) : WriteOp
{
    /// <summary>The parts found with them, in their order (feature 0051, AC-9). What the user left out stays so, also for one that isn't found now.</summary>
    public IReadOnlyList<Projects.ProjectPart> Parts { get; init; } = [];

    public Projects.ProjectPartsLook? Look { get; init; }
}

/// <summary>Feature 0051, AC-3 and AC-5: how the project's parts were looked for, when nothing else changed. The commands and parts are kept.</summary>
public sealed record SetProjectPartsLook(string ProjectId, Projects.ProjectPartsLook Look) : WriteOp;

/// <summary>Feature 0051, AC-24: the user's press on a part's switch in Settings. Nothing is written for a part that isn't found now.</summary>
public sealed record SetProjectPartLeftOut(string ProjectId, string Folder, bool LeftOut) : WriteOp;

/// <summary>
/// Feature 0034, AC-8: the project's agent-named set is now exactly <paramref name="Commands"/>; detected and user rows are kept
/// beside it.
/// </summary>
public sealed record SetAgentProjectCommands(string ProjectId, IReadOnlyList<Projects.ProjectCommandLine> Commands) : WriteOp;

/// <summary>Feature 0034 (ADR 0074 point 10): the user's own line for <paramref name="Name"/>, replacing the user's earlier one; other sources' rows are kept.</summary>
public sealed record SetUserProjectCommand(string ProjectId, string Name, string Line) : WriteOp
{
    /// <summary>The part it is for (feature 0051, AC-10).</summary>
    public string Folder { get; init; } = Projects.ProjectPart.Top;
}

/// <summary>
/// Feature 0034 (ADR 0074 point 10): the user's override of <paramref name="Name"/> is gone; the agent's or detected line of
/// that name, kept beside it, wins again.
/// </summary>
public sealed record ClearUserProjectCommand(string ProjectId, string Name) : WriteOp
{
    /// <inheritdoc cref="SetUserProjectCommand.Folder"/>
    public string Folder { get; init; } = Projects.ProjectPart.Top;
}

/// <summary>Feature 0034, AC-7: the user accepted this content of the project's <c>.saffron/commands.yml</c> (its SHA-256).</summary>
public sealed record AcceptProjectCommandsFile(string ProjectId, string Sha256) : WriteOp;

/// <summary>
/// Feature 0034, AC-7: the user accepted the agent-named set whose <see cref="Projects.ProjectCommandSets.AgentSetSha256"/> is
/// <paramref name="Sha256"/>.
/// </summary>
public sealed record AcceptAgentProjectCommands(string ProjectId, string Sha256) : WriteOp;

/// <summary>Feature 0047, round D: the user no longer accepts this project's commands file or an agent's commands, whatever their content: the next thread asks again.</summary>
public sealed record WithdrawProjectCommandsAcceptance(string ProjectId) : WriteOp;

/// <summary>
/// Feature 0034, AC-8: <c>command-finder</c> ran for the project under <paramref name="Fingerprint"/> (<see cref="Projects.CommandFinder.RanUnder"/>);
/// it is not run again while the project's marker files keep that fingerprint. The rest of the state is kept. Nothing is
/// written for a project that is no longer there.
/// </summary>
public sealed record RecordCommandFinderRan(string ProjectId, string Fingerprint) : WriteOp;

/// <summary>
/// Feature 0034, AC-4 (ADR 0074 point 8): the thread's copy of its project's effective commands, each with its source and
/// acceptance, in order. Written in the same command as the thread's <see cref="InsertThread"/>, for a project thread; goes
/// with the thread. The repository's file itself is the <c>commands</c> copy (<see cref="InsertThreadCommands"/>).
/// </summary>
public sealed record InsertThreadProjectCommands(string ThreadId, IReadOnlyList<Projects.ProjectCommand> Commands) : WriteOp
{
    /// <summary>The project's parts as the thread takes them (feature 0051, AC-9).</summary>
    public Projects.ThreadProjectParts Parts { get; init; } = Projects.ThreadProjectParts.None;
}

/// <summary>
/// Feature 0034, AC-7 and AC-8: a thread's copy of its project's commands, replaced whole: when the user accepts them on the
/// card, or a step of Saffron's own names them mid-thread. Its parts are kept. Writes the copy's marker row when the thread had none.
/// </summary>
public sealed record ReplaceThreadProjectCommands(string ThreadId, IReadOnlyList<Projects.ProjectCommand> Commands) : WriteOp;

/// <summary>Written in the same command as the thread's <see cref="InsertThread"/>; goes with the thread (cascade).</summary>
public sealed record InsertWorkspace(WorkspaceRecord Workspace) : WriteOp;

/// <summary>
/// A thread's pull request (feature 0036, AC-13; ADR 0076, point 14): the <c>thread_pull_request</c> row, one per thread, deleted with
/// it. No token, title or body. <see cref="ToString"/> names no repository or address.
/// </summary>
/// <param name="Repository">The repository as <c>owner/name</c>. Kept here, never logged.</param>
/// <param name="Url">The address Saffron built itself (ADR 0076, point 9), never the host's reply. Never logged.</param>
/// <param name="HeadCommit">The commit the pull request's head was at when it was opened or found, as the host reported it.</param>
/// <param name="PushedCommit">The commit Saffron last pushed for the thread: the merge watch removes nothing if the branch moved from it.</param>
/// <param name="AlreadyOpen">It was open before Saffron asked; Saffron opened nothing.</param>
/// <param name="ChecksUntil">When the wait for checks ends; null before one started. A wait with time left resumes at start.</param>
/// <param name="WatchUntil">When the merge watch ends: 14 days after the pull request opened.</param>
/// <param name="State">One of <see cref="PullRequestStates"/>.</param>
public sealed record PullRequestRecord(
    string ThreadId, string Host, string Repository, int Number, string Url, string HeadCommit, string PushedCommit, DateTimeOffset OpenedAt, bool Draft,
    bool AlreadyOpen, bool RemoveWhenMerged, DateTimeOffset? ChecksUntil, DateTimeOffset WatchUntil, string State)
{
    public override string ToString() => $"PullRequestRecord {{ Host = {Host}, Number = {Number}, State = {State} }}";
}

/// <summary>Where a thread's pull request stands, as <c>thread_pull_request.state</c> holds it (feature 0036, AC-13).</summary>
public static class PullRequestStates
{
    /// <summary>Open on the host, as far as Saffron last read.</summary>
    public const string Open = "open";

    /// <summary>Closed without merging: the watch ended and everything was kept.</summary>
    public const string Closed = "closed";

    /// <summary>Merged, and the worktree (and the local branch, if unchanged) removed.</summary>
    public const string Removed = "removed";

    /// <summary>The watch ended and everything was kept: <c>worktree_kept</c> says why.</summary>
    public const string Kept = "kept";
}

/// <summary>Writes the thread's <c>thread_pull_request</c> row, in place of any it had (feature 0036, AC-13).</summary>
public sealed record SetThreadPullRequest(PullRequestRecord PullRequest) : WriteOp;

/// <summary>
/// A row of <c>git_snapshot</c>: one snapshot of a thread's files (feature 0005, section 7.1). Ids, times and counts only;
/// no path. Goes with its thread (cascade).
/// </summary>
/// <param name="N">The snapshot's number in its thread, from 0: the <c>&lt;n&gt;</c> of its ref.</param>
/// <param name="Kind">One of <see cref="SnapshotKinds"/>.</param>
/// <param name="CommitId">The snapshot commit in the thread's store: 40 or 64 hex characters.</param>
/// <param name="HeadCommit">The checkout's HEAD when it was taken, or null.</param>
/// <param name="StepExecutionId">The turn it brackets, or null.</param>
/// <param name="EventSeq">The seq of its <c>snapshot</c> event, written in the same command.</param>
/// <param name="Gap">An attempt failed since the snapshot before this one.</param>
public sealed record SnapshotRecord(
    string ThreadId, int N, string Kind, string CommitId, string TreeId, string? HeadCommit, string? StepExecutionId, long EventSeq,
    bool Gap, SnapshotSkips Skips, DateTimeOffset CreatedAt)
{
    /// <summary>As <see cref="TreeCapture.HoldsUnseen"/>. True unless said: nobody looked for it in a row from before feature 0051's third piece.</summary>
    public bool HoldsUnseen { get; init; } = true;

    /// <summary>
    /// A step of the thread's own ran since the snapshot before this one, so what differs may be the thread's (issue #114). True unless said: nobody noted it in a row from before.
    /// </summary>
    public bool OwnWork { get; init; } = true;

    /// <summary>As <see cref="TreeCapture.IsWhole"/>.</summary>
    public bool IsWhole => Skips == SnapshotSkips.None && !HoldsUnseen;
}

/// <summary>Written in the same flushed command as its <c>snapshot</c> event (section 6.3).</summary>
public sealed record InsertSnapshot(SnapshotRecord Snapshot) : WriteOp;

/// <summary>One file of a copied definition: an agent file, or a file of a skill ('/'-separated path inside its folder).</summary>
public sealed record DefinitionFileCopy(string Path, string Hash, byte[] Bytes);

/// <summary>
/// The thread's copy of its agent and skills (feature 0007, section 3): written once, with the thread, and never
/// changed. Internal data (definitions may name project details): never logged. Goes with its thread.
/// </summary>
/// <param name="AgentFile">The agent file; its <c>Path</c> is the file name.</param>
/// <param name="AgentFileMissing">
/// The content the agent file's hash names is not in the database: <c>AgentFile.Bytes</c> is empty and the copy cannot
/// be read (review 0001, 3a nit).
/// </param>
/// <param name="SkillFileMissing">
/// The content a skill file's hash names is not in the database: that file's bytes are empty and the copy cannot be read
/// (infosec, review 0001 fixes, L-2).
/// </param>
public sealed record ThreadCopyRecord(
    string ThreadId, string AgentName, string AgentRoot, DefinitionFileCopy AgentFile, IReadOnlyList<SkillCopyRecord> Skills, bool AgentFileMissing = false,
    bool SkillFileMissing = false);

/// <param name="Root">"project" or "home".</param>
/// <param name="ManifestHash">Over every file's path and hash (<c>DefinitionStore.ManifestHash</c>).</param>
public sealed record SkillCopyRecord(string Name, string Root, string ManifestHash, IReadOnlyList<DefinitionFileCopy> Files);

/// <summary>Written in the same command as the thread's <see cref="InsertThread"/>. A content hash already stored is not written again.</summary>
public sealed record InsertThreadCopy(ThreadCopyRecord Copy) : WriteOp;

/// <summary>
/// Feature 0038, AC-2 (ADR 0082, point 2): the skills the built-in assistant's thread takes at its start, as
/// <c>thread_definition</c> rows of kind <c>skill</c> with no agent row. Written in the same command as the thread's
/// <see cref="InsertThread"/>, for a thread with no agent and no workflow.
/// </summary>
public sealed record InsertAssistantSkills(string ThreadId, IReadOnlyList<SkillCopyRecord> Skills) : WriteOp;

/// <summary>
/// Feature 0023 (infosec L-3): the project's <c>.saffron/commands.yml</c> as the thread found it when it started, for Saffron's
/// preamble, a <c>thread_definition</c> row of kind <c>commands</c>. Written in the same command as the thread's
/// <see cref="InsertThread"/>, for a thread whose workflow copy holds none.
/// </summary>
public sealed record InsertThreadCommands(string ThreadId, DefinitionFileCopy File) : WriteOp;

/// <summary>An agent a workflow thread copied (feature 0013, section 3); its <c>File.Path</c> is the file name.</summary>
public sealed record AgentCopyRecord(string Name, string Root, DefinitionFileCopy File);

/// <summary>
/// A workflow thread's copy (feature 0013, section 3): the workflow file, each agent it names once, and each skill those
/// agents carry once. Written with the thread and never changed. Internal data: never logged. Goes with its thread.
/// </summary>
/// <param name="Name">The workflow's file name, without <c>.yml</c>.</param>
/// <param name="CursorJson">Where the run is (section 4.1), as written with the copy.</param>
/// <param name="FileMissing">
/// The content the workflow file's, an agent file's or a skill file's hash names is not in the database: that file's
/// bytes are empty and the copy cannot be read (infosec, review 0001 fixes, M-1 and L-2).
/// </param>
public sealed record WorkflowCopyRecord(
    string ThreadId, string Name, string Root, DefinitionFileCopy File, IReadOnlyList<AgentCopyRecord> Agents, IReadOnlyList<SkillCopyRecord> Skills, string CursorJson,
    bool FileMissing = false)
{
    /// <summary>
    /// The project's <c>.saffron/commands.yml</c> when a run step names one of its commands (feature 0016, section 6), a
    /// <c>thread_definition</c> row of kind <c>commands</c>; null otherwise. Its missing content sets <see cref="FileMissing"/>.
    /// </summary>
    public DefinitionFileCopy? Commands { get; init; }
}

/// <summary>Written in the same command as the thread's <see cref="InsertThread"/>, in place of <see cref="InsertThreadCopy"/>.</summary>
public sealed record InsertWorkflowCopy(WorkflowCopyRecord Copy) : WriteOp;

/// <summary>Moves a workflow thread's cursor (section 4.2), in the same command as the step's end.</summary>
public sealed record SetWorkflowCursor(string ThreadId, string CursorJson) : WriteOp;

/// <summary>A step's provider session (section 4.1); null forgets it.</summary>
public sealed record SetStepSession(string ThreadId, string StepId, string? Session) : WriteOp;

/// <summary>A workflow thread as stored: its copy, with the cursor as last written, and the session of each step that has one.</summary>
public sealed record WorkflowThreadRecord(WorkflowCopyRecord Copy, IReadOnlyDictionary<string, string> Sessions);

/// <summary>
/// Where an imported agent file or skill folder came from (feature 0009, section 6). Paths are absolute and name the
/// user's folders: internal, never logged.
/// </summary>
/// <param name="Kind">"agent" or "skill".</param>
/// <param name="WrittenHash">The agent file's SHA-256, or the skill's manifest hash, as written.</param>
/// <param name="SourceKind">What <paramref name="Source"/> is (feature 0012, section 4): a folder, a package file, or a Git address.</param>
/// <param name="SourceCommit">For a Git address: the commit fetched.</param>
/// <param name="SourceFolder">For a Git address: the folder inside the repository, '/'-separated; null for its top.</param>
public sealed record ImportOriginRecord(
    string Target, string Kind, string Source, string SourceHash, string WrittenHash, bool Rewritten, DateTimeOffset ImportedAt,
    ImportSourceKind SourceKind = ImportSourceKind.Folder, string? SourceCommit = null, string? SourceFolder = null);

/// <summary>Where an import read from (feature 0012, section 4).</summary>
public enum ImportSourceKind
{
    Folder,
    File,
    Git,
}

/// <summary>Records <paramref name="Origin"/>, replacing a row for the same target.</summary>
public sealed record SetImportOrigin(ImportOriginRecord Origin) : WriteOp;

/// <summary>Forgets the origin of <paramref name="Target"/> (its file is gone).</summary>
public sealed record ForgetImportOrigin(string Target) : WriteOp;

/// <param name="Flush">Commit at once; the write completes after the commit (feature brief 0001, section 3.3).</param>
/// <param name="ThreadId">The thread whose run is stopped if this cannot be written. Null when no run depends on it.</param>
public sealed record WriteCommand(IReadOnlyList<WriteOp> Ops, bool Flush, string? ThreadId = null)
{
    /// <summary>What this removes is gone from the files when the write completes, as with a <see cref="DeleteThread"/>: nothing of it is left in the store's log.</summary>
    public bool Scrub { get; init; }
}

public enum StoreOpenOutcome { Ready, MigrationFailedAndRestored, DatabaseNewerThanApp, Unavailable }

/// <param name="ThreadId">The thread named by the command that could not be written, if any.</param>
/// <param name="ResultCode">The store's own result code, for the log.</param>
public sealed record StoreWriteFailure(string? ThreadId, int ResultCode);

/// <summary>A flushed command could not be committed.</summary>
public sealed class StoreWriteException : Exception
{
    public StoreWriteException()
    {
    }

    public StoreWriteException(string message)
        : base(message)
    {
    }

    public StoreWriteException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public StoreWriteException(int resultCode, Exception innerException)
        : base("The store could not commit a write.", innerException) => ResultCode = resultCode;

    public int ResultCode { get; }
}

/// <summary>
/// The durable store behind the engine: threads, their events, the streaming checkpoint, drafts and settings.
/// One writer, batched; readers are separate (feature brief 0001, section 3.3). Core allocates sequence
/// numbers; the store only keeps them.
/// </summary>
public interface IThreadStore : IAsyncDisposable
{
    /// <summary>Called for a command that was accepted and then could not be written. Nothing is dropped silently.</summary>
    Action<StoreWriteFailure>? WriteFailed { get; set; }

    /// <summary>Creates or migrates the database. Nothing else may be called until this returns <see cref="StoreOpenOutcome.Ready"/>.</summary>
    Task<StoreOpenOutcome> OpenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Queues a command. An ordinary command completes when it is queued and is committed within the batch
    /// window; a flushed one completes after its commit, or throws <see cref="StoreWriteException"/>.
    /// </summary>
    ValueTask WriteAsync(WriteCommand command, CancellationToken cancellationToken);

    /// <summary>Completes when everything queued before the call is committed.</summary>
    Task FlushAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ThreadRecord>> ReadThreadsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Up to <paramref name="count"/> events below <paramref name="beforeSeq"/>, the newest ones, oldest first.
    /// <paramref name="kinds"/> empty means every kind.
    /// </summary>
    Task<IReadOnlyList<StoredEvent>> ReadEventsAsync(string threadId, long beforeSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken);

    /// <summary>
    /// Up to <paramref name="count"/> events above <paramref name="afterSeq"/>, the oldest ones, oldest first (feature 0013,
    /// section 6: a step's outcome is after its header). <paramref name="kinds"/> empty means every kind.
    /// </summary>
    Task<IReadOnlyList<StoredEvent>> ReadEventsAfterAsync(string threadId, long afterSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken);

    /// <summary>
    /// Every event of <paramref name="kind"/> whose <c>ref_seq</c> is between <paramref name="fromRefSeq"/> and
    /// <paramref name="toRefSeq"/>, both included, in seq order: the results of the calls on a page (feature 0002, section 4.5).
    /// </summary>
    Task<IReadOnlyList<StoredEvent>> ReadByRefAsync(string threadId, long fromRefSeq, long toRefSeq, string kind, CancellationToken cancellationToken);

    Task<IReadOnlyList<InFlightMessage>> ReadInFlightAsync(CancellationToken cancellationToken);

    /// <summary>The highest sequence number each thread has used, in an event or an in-flight row.</summary>
    Task<IReadOnlyDictionary<string, long>> ReadHighestSeqAsync(CancellationToken cancellationToken);

    Task<string?> ReadSettingAsync(string key, CancellationToken cancellationToken);

    /// <summary>Every setting whose key starts with <paramref name="keyPrefix"/>, by key.</summary>
    Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(string keyPrefix, CancellationToken cancellationToken);

    Task<string?> ReadDraftAsync(string scope, CancellationToken cancellationToken);

    /// <summary>A thread's Always-allow rules, in the order they were added (feature 0003, section 5.3).</summary>
    Task<IReadOnlyList<PermissionRuleRecord>> ReadRulesAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>The allowances a thread holds (feature 0031, AC-6), in the order they were given; a name this build does not know is left out.</summary>
    Task<IReadOnlyList<Contracts.Threads.ThreadAllowance>> ReadAllowancesAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>What the user turned the thread's checker on with (feature 0046, AC-1); null when it is off.</summary>
    Task<ThreadCheckerRecord?> ReadCheckerAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>What is kept of connections' tools (feature 0039, AC-10).</summary>
    Task<IReadOnlyList<KeptConnectionDefinition>> ReadConnectionDefinitionsAsync(CancellationToken cancellationToken);

    /// <summary>What the user accepted of projects' connections files and set for their connections, and the projects' agents they gave a connection to (feature 0040, AC-18 to AC-26).</summary>
    Task<KeptProjectConnections> ReadProjectConnectionsAsync(CancellationToken cancellationToken);

    /// <summary>The connections' tools allowed in a thread, each with the definition it was allowed as (feature 0039, AC-8), in the order given.</summary>
    Task<IReadOnlyList<(ConnectionToolKey Key, string Definition)>> ReadConnectionAllowancesAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>The thread's calls of connections' tools that were cut off, by the seq of each one's <c>tool_call</c> (feature 0039, AC-18).</summary>
    Task<IReadOnlyList<(long CallSeq, ConnectionToolKey Key)>> ReadConnectionCallsAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>Every recorded runtime process tree, for the start-up sweep and for deletion (section 7.4).</summary>
    Task<IReadOnlyList<LiveProcessRecord>> ReadLiveProcessesAsync(CancellationToken cancellationToken);

    /// <summary>Every project, in <c>position</c> order (feature 0004, section 2.3).</summary>
    Task<IReadOnlyList<ProjectRecord>> ReadProjectsAsync(CancellationToken cancellationToken);

    /// <summary>Where the thread runs, or null for a Scratchpad thread (feature 0004, section 2.1).</summary>
    Task<WorkspaceRecord?> ReadWorkspaceAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>Every thread's pull request (feature 0036, AC-13), read once at load.</summary>
    Task<IReadOnlyList<PullRequestRecord>> ReadPullRequestsAsync(CancellationToken cancellationToken);

    /// <summary>A thread's snapshots, in <c>n</c> order (feature 0005, section 7.1). Empty for a thread with none.</summary>
    Task<IReadOnlyList<SnapshotRecord>> ReadSnapshotsAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>The thread's copy of its agent and skills, or null for a thread with no agent or with a workflow (feature 0007, section 3).</summary>
    Task<ThreadCopyRecord?> ReadThreadCopyAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>
    /// The skills a built-in assistant's thread took at its start (<see cref="InsertAssistantSkills"/>), but for one with a file whose
    /// content is gone. Empty for a thread from before them, with an agent or with a workflow (feature 0038, AC-2).
    /// </summary>
    Task<IReadOnlyList<SkillCopyRecord>> ReadAssistantSkillsAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>
    /// The project's commands file as the thread took it when it started (<see cref="InsertThreadCommands"/>, or a workflow
    /// copy's); null when it took none. A file whose content is gone has empty bytes.
    /// </summary>
    Task<DefinitionFileCopy?> ReadThreadCommandsAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>
    /// Feature 0034, AC-4: the thread's copy of its project's commands with their sources and acceptance, in order; null for a
    /// thread that took none this way (a Scratchpad thread, or one stored before feature 0034).
    /// </summary>
    Task<IReadOnlyList<Projects.ProjectCommand>?> ReadThreadProjectCommandsAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>Feature 0034: a project's stored commands in order, and their state; <see cref="Projects.StoredProjectCommands.None"/> for none.</summary>
    Task<Projects.StoredProjectCommands> ReadProjectCommandsAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>The parts a thread took with its copy of its project's commands (feature 0051, AC-9); none for a thread from before, or with no copy.</summary>
    Task<Projects.ThreadProjectParts> ReadThreadProjectPartsAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>A workflow thread's copy, cursor and step sessions, or null for a thread without a workflow (feature 0013, section 4.5).</summary>
    Task<WorkflowThreadRecord?> ReadWorkflowThreadAsync(string threadId, CancellationToken cancellationToken);

    /// <summary>Every import origin whose target is under <paramref name="root"/> (feature 0009, section 6).</summary>
    Task<IReadOnlyList<ImportOriginRecord>> ReadImportOriginsAsync(string root, CancellationToken cancellationToken);
}
