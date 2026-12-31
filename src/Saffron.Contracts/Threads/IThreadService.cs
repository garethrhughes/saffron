namespace Saffron.Contracts.Threads;

public abstract record StartThreadResult;

public sealed record ThreadStarted(ThreadId Id) : StartThreadResult;

/// <summary>Nothing was created; the draft is kept.</summary>
public sealed record ThreadRefused(SendBlock Reason) : StartThreadResult
{
    /// <summary>The git setting a refused worktree is about, by its name and never by what it says: for the user's eyes, never logged; null when none is known.</summary>
    public string? Setting { get; init; }
}

/// <summary>
/// The start was cancelled before the thread was written (DQ-54): nothing was created, and a worktree made for it was
/// removed again. The draft is kept.
/// </summary>
public sealed record ThreadStartCancelled : StartThreadResult;

/// <summary>What deleting a thread with a worktree does with it (feature 0004, section 4.5). Keep leaves both.</summary>
public enum WorkspaceRemoval { Keep, Remove }

/// <summary>What the delete confirmation says for a thread (feature 0004, section 4.5).</summary>
/// <param name="HasWorktree">True for a New worktree thread: the prompt offers three answers.</param>
/// <param name="Branch">The worktree's branch, for the prompt. Null for other threads.</param>
/// <param name="UncommittedChanges">How many paths in the worktree have changes that are not committed (DQ-62): "The worktree has 3 changes that aren't committed."</param>
/// <param name="CommitsAhead">Commits on the branch that are not on its base.</param>
/// <param name="RepositoryReachable">False when the project's repository cannot be reached (moved): the branch stays.</param>
/// <param name="BaseBranch">The base the branch was made from, for "not on main". Null for other threads.</param>
/// <param name="ChangesUnknown">Saffron did not run git in the worktree (its link changed, or its configuration is refused): whether it has uncommitted changes is not known (review F3, X2c-I10).</param>
/// <param name="RemovalRefused">
/// Saffron won't remove the worktree now: a hook in git's configuration is set in, or reaches into, the project's folder or the worktree (issue
/// #48). The prompt says so and offers only to keep it.
/// </param>
public sealed record DeletionPrompt(bool HasWorktree, string? Branch, int UncommittedChanges, int CommitsAhead, bool RepositoryReachable, string? BaseBranch, bool ChangesUnknown = false, bool RemovalRefused = false)
{
    /// <summary>The user's git settings file is in the project (owner, 2026-12-23): Remove deletes the worktree's folder without git, and the branch stays.</summary>
    public bool SettingsInProject { get; init; }

    /// <summary>Commits in the worktree that are on no branch (feature 0057, AC-3): removing it loses them.</summary>
    public int CommitsOnNoBranch { get; init; }

    /// <summary>The branch's commits couldn't be counted (feature 0057, AC-3): <see cref="CommitsAhead"/> is not known.</summary>
    public bool CommitsAheadUnknown { get; init; }

    /// <summary>With <see cref="RemovalRefused"/>, the hook's setting, as <see cref="ThreadRefused.Setting"/>.</summary>
    public string? RefusedSetting { get; init; }
}

/// <summary>What a deletion left (feature 0045, AC-5a). The thread is gone whatever it says.</summary>
/// <param name="StillRunning">
/// Programs in the thread's shells that Saffron may not end, or a shell that didn't start in time. With any, the thread's folder or worktree was kept, and the user is told. None for almost every deletion.
/// </param>
public sealed record DeletionResult(Shells.ShellPrograms StillRunning)
{
    public static DeletionResult Done { get; } = new(Shells.ShellPrograms.None);
}

/// <summary>Commands return once accepted; what they cause arrives on the delta stream (proposal 0001, section 4).</summary>
public interface IThreadService
{
    /// <summary>Creates the thread record with its first message and starts the turn. The thread record is created here, not when the form opens.</summary>
    Task<StartThreadResult> StartAsync(ThreadSource source, string text, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="StartAsync(ThreadSource, string, CancellationToken)"/>, in the place the user chose on the location
    /// chip (feature 0004, section 4). A New worktree thread is created only after its worktree exists; a failure keeps
    /// the draft (D-13). Cancelling <paramref name="cancellationToken"/> before the thread is written returns
    /// <see cref="ThreadStartCancelled"/> (DQ-54).
    /// </summary>
    Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement placement, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="StartAsync(ThreadSource, string, Placement, CancellationToken)"/>, running the agent
    /// <paramref name="agent"/> (feature 0007): null is the built-in assistant. The agent and its skills are copied with
    /// the thread; an agent that cannot be loaded returns <see cref="AgentRefused"/> and nothing is created.
    /// </summary>
    Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement? placement, string? agent, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="StartAsync(ThreadSource, string, Placement, string, CancellationToken)"/>, running the agent
    /// <paramref name="agent"/> from the folder the user chose it in: <see cref="AgentOrigin.Project"/> or
    /// <see cref="AgentOrigin.EveryProject"/>. An agent of the same name in the other folder never runs instead; if the
    /// chosen one is gone, <see cref="AgentRefused"/> (review 0001, 3a m-2).
    /// </summary>
    Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement? placement, string agent, AgentOrigin origin, CancellationToken cancellationToken);

    /// <summary>
    /// As the starts above, in a thread where a model answers commands' approvals from its first turn on (feature 0046, AC-1): the user turned that on in the form. It
    /// starts with it off when <paramref name="checker"/>'s model isn't the one that would answer any more, or needs a warning it didn't have.
    /// </summary>
    /// <param name="agent">An <see cref="AgentChoice.Key"/>; null is the built-in assistant, which has no <paramref name="origin"/>.</param>
    Task<StartThreadResult> StartAsync(
        ThreadSource source, string text, Placement? placement, string? agent, AgentOrigin? origin, CheckerChoice checker, CancellationToken cancellationToken);

    /// <summary>The agent chip's menu for a new thread in <paramref name="source"/>: the built-in first, then the project's, then every project's (AC-1, AC-8).</summary>
    Task<IReadOnlyList<AgentChoice>> ListAgentsAsync(ThreadSource source, CancellationToken cancellationToken);

    /// <summary>
    /// What importing the Claude-format agents in <paramref name="folder"/> into <paramref name="into"/>'s definitions would
    /// do (feature 0009). Reads the folder; writes nothing.
    /// </summary>
    Task<ImportPreviewResult> PreviewImportAsync(ThreadSource into, string folder, CancellationToken cancellationToken);

    /// <summary>Does the import previewed as <paramref name="previewId"/>, as written or with Saffron's rewrite (section 5).</summary>
    Task<ImportResult> ImportAsync(string previewId, bool rewrite, CancellationToken cancellationToken);

    /// <summary>
    /// Lets go of the preview <paramref name="previewId"/> without importing: the dialog was cancelled or another folder
    /// picked (review 0001, 3c m-1). A package's or a clone's folder goes with it. An id no longer held is ignored.
    /// </summary>
    Task DiscardImportAsync(string previewId, CancellationToken cancellationToken);

    /// <summary>The agents and skills of <paramref name="place"/>: the project's, then the home ones (feature 0010, AC-2).</summary>
    Task<DefinitionCatalog> ListDefinitionsAsync(ThreadSource place, CancellationToken cancellationToken);

    /// <summary>One definition's file as text, or null when it is gone or cannot be read.</summary>
    Task<DefinitionDocument?> ReadDefinitionAsync(ThreadSource place, DefinitionRef definition, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="text"/> as the definition's file when Saffron's parser loads it and the file on disk is still
    /// <paramref name="version"/> (feature 0010, AC-4).
    /// </summary>
    Task<DefinitionSaveResult> SaveDefinitionAsync(ThreadSource place, DefinitionRef definition, string text, string version, CancellationToken cancellationToken);

    /// <summary>Makes <c>new-agent.md</c> (or the next free name) from a template in the place's root (AC-7).</summary>
    Task<DefinitionSaveResult> NewAgentAsync(ThreadSource place, CancellationToken cancellationToken);

    /// <summary>Makes <c>skills/new-skill/SKILL.md</c> (or the next free name) from a template in the place's root (feature 0011).</summary>
    Task<DefinitionSaveResult> NewSkillAsync(ThreadSource place, CancellationToken cancellationToken);

    /// <summary>A skill's folder: its files with whether each opens, and the agents that carry it; null when it is gone (feature 0011).</summary>
    Task<SkillFolder?> ReadSkillAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken);

    /// <summary>One text file of a skill, by its path inside the skill's folder; null when it is gone, not text, or not allowed.</summary>
    Task<DefinitionDocument?> ReadSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="text"/> into the skill's own file <paramref name="file"/> when the file on disk is still
    /// <paramref name="version"/>, within the skill's limits; <c>SKILL.md</c> must also load (feature 0011).
    /// </summary>
    Task<DefinitionSaveResult> SaveSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, string text, string version, CancellationToken cancellationToken);

    /// <summary>Makes the empty file <paramref name="file"/> inside the skill's folder, with its folders (feature 0011).</summary>
    Task<DefinitionSaveResult> AddSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken);

    /// <summary>What importing the one skill in the <c>.zip</c> or <c>.skill</c> package <paramref name="file"/> would do (feature 0012, section 2). Writes nothing in the place.</summary>
    Task<ImportPreviewResult> PreviewSkillPackageImportAsync(ThreadSource into, string file, CancellationToken cancellationToken);

    /// <summary>
    /// What importing the skill at the public https <paramref name="address"/>, in <paramref name="folder"/> inside the
    /// repository (null for its top), would do (feature 0012, section 3). Clones; writes nothing in the place.
    /// </summary>
    Task<ImportPreviewResult> PreviewSkillGitImportAsync(ThreadSource into, string address, string? folder, CancellationToken cancellationToken);

    /// <summary>Previews importing <paramref name="skill"/> again from the source its import record names (feature 0012, section 4).</summary>
    Task<ImportPreviewResult> PreviewImportAgainAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken);

    /// <summary>Writes the skill's folder to the <c>.zip</c> <paramref name="file"/> (feature 0012, section 5).</summary>
    Task<SkillExportResult> ExportSkillAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken);

    /// <summary>Copies the skill as <c>&lt;name&gt;-copy</c> (then <c>-copy-2</c>…) with its <c>name:</c> rewritten (feature 0012, section 6).</summary>
    Task<DefinitionSaveResult> DuplicateSkillAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken);

    /// <summary>Adds the skill to the agent <paramref name="agent"/>'s <c>skills:</c> through the agent save path (feature 0012, section 7).</summary>
    Task<DefinitionSaveResult> AddSkillToAgentAsync(ThreadSource place, DefinitionRef skill, string agent, CancellationToken cancellationToken);

    /// <summary>Writes Safety's <c>scripts:</c> line into the skill's <c>SKILL.md</c> (feature 0012, section 8).</summary>
    Task<DefinitionSaveResult> SetSkillScriptsAskAsync(ThreadSource place, DefinitionRef skill, bool ask, CancellationToken cancellationToken);

    /// <summary>
    /// Returns <see cref="SendBlock.None"/> when accepted. Refused while the thread is working. <see cref="SendBlock.NotSaved"/>
    /// when the turn could not be begun, or, for one more round of a loop whose rounds ran out, when the store refuses it: nothing
    /// changed, and it can be sent again (feature 0016, stream B; issue #56). At a failed or stopped run or report step it returns
    /// <see cref="SendBlock.RetryOwnStep"/> or <see cref="SendBlock.RunOwnStepAgain"/> and stores nothing (owner, 2026-12-08).
    /// </summary>
    Task<SendBlock> SendAsync(ThreadId thread, string text, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="SendAsync(ThreadId, string, CancellationToken)"/>, with the terminal lines the user attached (feature 0044, AC-16): the agent is
    /// given them as data before the words, and they are kept with the message. With any, <paramref name="text"/> may be empty. Throws
    /// <see cref="ArgumentException"/> for what <see cref="MessageAttachments.Check"/> refuses, which the caller asks first, and for text that isn't as Saffron draws
    /// it (<see cref="CommandRun.Text"/>, <see cref="StyledLine.Text"/>).
    /// </summary>
    Task<SendBlock> SendAsync(ThreadId thread, string text, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken);

    /// <summary>Stops the running turn; the thread becomes Stopped with reason Paused. A later SendAsync continues it.</summary>
    Task PauseAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// Continues a Failed thread whose error is retryable (feature 0002, section 5.3): resumes the stored session
    /// with <paramref name="note"/>, or a fixed text when there is none, or starts a new session with the last
    /// user message when there is no session. Refused with ThreadBusy, or the provider's block, otherwise. <see cref="SendBlock.NotSaved"/>
    /// as for <see cref="SendAsync(ThreadId, string, CancellationToken)"/>: nothing changed. A Stopped
    /// thread at a run or report step is run again too (Run it again, owner 2026-12-08).
    /// </summary>
    Task<SendBlock> RetryAsync(ThreadId thread, string? note, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="RetryAsync(ThreadId, string, CancellationToken)"/>, with new attachments beside the note, or with no note. What the repeated
    /// message had attached goes again by itself and is never passed here. At a step Saffron runs itself (a run, report or publish step) no agent would read
    /// them, so they are refused: <see cref="ArgumentException"/>, and nothing changed.
    /// </summary>
    Task<SendBlock> RetryAsync(ThreadId thread, string? note, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken);

    /// <summary>
    /// Begins the queued thread now, over the running cap if need be (feature 0037, AC-5). It begins once, whether this or the
    /// queue gets to it first. <see cref="SendBlock.ThreadBusy"/> for a thread that is not queued; the provider's block, with
    /// the thread still queued, when nothing can run.
    /// </summary>
    Task<SendBlock> StartNowAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// Lets every thread that was queued when Saffron last closed begin (feature 0037, AC-18): oldest first, under the running cap,
    /// as any queued thread. Until then each stays queued and paused (<see cref="SendBlock.PausedSinceReopened"/>). Does nothing when
    /// none is paused, or when Saffron is closing.
    /// </summary>
    Task ResumeQueueAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Answers the waiting request <paramref name="requestSeq"/> (feature 0003, section 6.2). Deny carries
    /// <paramref name="note"/>, which the agent is told; the other answers ignore it. NotPending when it was already
    /// answered, stopped or expired.
    /// </summary>
    Task<AnswerResult> AnswerAsync(ThreadId thread, long requestSeq, ApprovalAnswer answer, string? note, CancellationToken cancellationToken);

    /// <summary>
    /// Feature 0031, AC-6: withdraws a thread allowance the user gave. It no longer covers the thread's next command. False when
    /// the thread does not hold it, or the thread is gone.
    /// </summary>
    Task<bool> WithdrawAllowanceAsync(ThreadId thread, ThreadAllowance allowance, CancellationToken cancellationToken);

    /// <summary>
    /// Feature 0039, AC-8: takes back a connection's tool the user allowed in the thread, as <see cref="WithdrawAllowanceAsync"/> does. A call
    /// it let through that has not been sent yet is not sent.
    /// </summary>
    Task<bool> WithdrawConnectionAllowanceAsync(ThreadId thread, ConnectionAllowance allowance, CancellationToken cancellationToken);

    /// <summary>
    /// Feature 0046, AC-1: the user turned on, said yes to another model for, or with null turned off a model's answering of commands' approvals in the thread. Off counts at
    /// once, and an answer on its way is dropped (AC-3), and so is a yes on its way; on counts once it is stored. Only their own press may call it.
    /// </summary>
    /// <param name="cancellationToken">For a yes: the user took it back. It then never counts, whether their no came before it or after.</param>
    Task<CheckerSwitchResult> SetCheckerAsync(ThreadId thread, CheckerChoice? choice, CancellationToken cancellationToken);

    /// <summary>
    /// Answers the question whose <c>request</c> is <paramref name="requestSeq"/>, asked because a loop's rounds ran out
    /// (feature 0016, section 4): One more round runs the loop again from its first step, Accept goes on after the loop, Stop
    /// stops the thread. The answer is a <c>decision</c> event. Refused with ThreadBusy when the thread is not waiting for
    /// that question, or with the provider's block when a step would run. <see cref="SendBlock.NotSaved"/> when the store
    /// refused the answer: nothing changed, and the thread still waits for it.
    /// </summary>
    /// <param name="note">
    /// With One more round (issue #36): the user's own words for the round, stored as their message in the answer's write and sent
    /// to the round's first agent step after what the step is given. Null, or white space only, is no note; the other answers
    /// ignore it.
    /// </param>
    Task<SendBlock> AnswerRoundsAsync(ThreadId thread, long requestSeq, RoundsAnswer answer, string? note, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="AnswerRoundsAsync(ThreadId, long, RoundsAnswer, string, CancellationToken)"/>, with attachments beside One more round's note, or
    /// with no note. The other answers take none: <see cref="ArgumentException"/>.
    /// </summary>
    Task<SendBlock> AnswerRoundsAsync(
        ThreadId thread, long requestSeq, RoundsAnswer answer, string? note, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken);

    /// <summary>
    /// Answers the gate whose <c>request</c> is <paramref name="requestSeq"/> (feature 0016, section 5): one of its words,
    /// written as a <c>decision</c> and as the gate's output <c>{ decision, feedback }</c>; the workflow then goes on, or with
    /// <see cref="GateAnswers.Stop"/> the thread stops. <see cref="GateAnswers.Revise"/> needs feedback. Refused with
    /// ThreadBusy when the thread is not waiting at that gate or the gate does not take the word, with the provider's block
    /// when a step would run, and with <see cref="SendBlock.NotSaved"/> when the store refused the answer: nothing changed,
    /// and the gate still waits.
    /// </summary>
    Task<SendBlock> AnswerGateAsync(ThreadId thread, long requestSeq, GateAnswer answer, CancellationToken cancellationToken);

    /// <summary>Failed to Stopped with reason None; the failure card goes, the error row stays. Does nothing in any other state.</summary>
    Task StopAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>Removes everything section 3.5 lists. Completes when all of it is gone, or when what is kept is known.</summary>
    Task<DeletionResult> DeleteAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>What the delete confirmation must say for <paramref name="thread"/> (feature 0004, section 4.5).</summary>
    Task<DeletionPrompt> DescribeDeletionAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="DeleteAsync(ThreadId, CancellationToken)"/>, and with <see cref="WorkspaceRemoval.Remove"/> also
    /// removes a worktree thread's worktree and branch. The one-argument form means <see cref="WorkspaceRemoval.Keep"/>.
    /// The thread's shells are ended first, without asking (feature 0045, AC-5a); the page asks before, with <see cref="Shells.IUserShells.ReadRunningAsync"/>.
    /// </summary>
    Task<DeletionResult> DeleteAsync(ThreadId thread, WorkspaceRemoval removal, CancellationToken cancellationToken);

    /// <summary>The newest <paramref name="newestItems"/> items as a ThreadReset, then changes, until cancelled or the thread is removed.</summary>
    IAsyncEnumerable<ThreadDeltaBatch> ObserveAsync(ThreadId thread, int newestItems, CancellationToken cancellationToken);

    /// <summary>
    /// The kept output of the command call whose <c>tool_call</c> is <paramref name="callSeq"/>, cleaned, as lines (feature
    /// 0022, AC-3); null when it is not a finished command call of the thread.
    /// </summary>
    Task<ToolOutput?> ReadToolOutputAsync(ThreadId thread, long callSeq, CancellationToken cancellationToken);

    /// <summary>
    /// The lines of the attachment at <paramref name="index"/> of the user message <paramref name="messageSeq"/> (feature 0044, AC-16), as they were
    /// sent; null when there is none or it can't be read (AC-17).
    /// </summary>
    Task<IReadOnlyList<string>?> ReadAttachmentAsync(ThreadId thread, long messageSeq, int index, CancellationToken cancellationToken);

    /// <summary>
    /// Every request of the thread that was answered, in the order they were (feature 0056, AC-4), from what is stored: by the user, by the model that answers for them, by a
    /// rule or by an allowance. One that Saffron itself settled, or that nobody answered, is none. Empty for a thread that is gone.
    /// </summary>
    Task<IReadOnlyList<AnsweredRequest>> ReadAnswersAsync(ThreadId thread, CancellationToken cancellationToken);

    Task<ThreadPage> ReadOlderAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken);

    IAsyncEnumerable<EventLogBatch> ObserveEventLogAsync(ThreadId thread, int newestRows, CancellationToken cancellationToken);

    Task<EventLogPage> ReadOlderEventsAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken);
}
