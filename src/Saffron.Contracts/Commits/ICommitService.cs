using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Commits;

/// <summary>
/// A thread's commit (feature 0020; ADR 0063, point 2): what it would commit, whether the project's review rule is met for
/// the tree as it is now, and the commit itself, made by Saffron with the user's git identity in the thread's work tree.
/// Nothing here is sent off the machine. The message is the user's text: shown in the thread, never logged.
/// </summary>
public interface ICommitService
{
    /// <summary>
    /// The thread's commit as it stands now: its files since the thread's first snapshot or its last commit, the tree they make
    /// (a token to hand back to <see cref="CommitAsync"/>), the rule's check for that tree, and the last commit. Takes a fresh look at
    /// the folder, so a change the user made by hand shows. Or why there is no commit to offer (AC-9).
    /// </summary>
    Task<CommitState> ReadStateAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// Commits the files of <see cref="CommitRequest.Tree"/> with the message, when the review rule is met for that very tree. Refused,
    /// changing nothing, when the folder no longer makes that tree, the rule is not met, or git refuses (with its reason).
    /// </summary>
    Task<CommitResult> CommitAsync(CommitRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// "Commit without review" (AC-5): as <see cref="CommitAsync"/> without the rule's check, after the user said yes in the dialog.
    /// The thread records a <c>review_waived</c> naming the tree, with the commit; nothing is recorded when the commit is refused.
    /// </summary>
    Task<CommitResult> CommitWithoutReviewAsync(CommitRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The user's answer to "Run my git hooks on Saffron's commits?" for the thread's project (ADR 0063, point 9), kept in their own
    /// settings, never a project file. Asked once per project: <see cref="CommitState.Hooks"/> says when it has not been. Returns
    /// the answer now kept; <see cref="HooksAnswer.NotAsked"/> when the thread has no project.
    /// </summary>
    Task<HooksAnswer> SetHooksAnswerAsync(ThreadId thread, bool runHooks, CancellationToken cancellationToken);
}

/// <summary>The project's answer to running the user's git hooks on Saffron's commits (ADR 0063, point 9).</summary>
public enum HooksAnswer
{
    /// <summary>Not asked yet: a commit whose hooks would run is refused with <see cref="CommitRefusal.HooksNotAnswered"/>.</summary>
    NotAsked,

    /// <summary>The user's hooks run, outside Saffron's sandbox, as the user.</summary>
    Run,

    /// <summary>Saffron commits with every hook skipped, and says so.</summary>
    Skip,
}

/// <param name="Tree">The <see cref="CommitState.Tree"/> the user looked at: the commit is refused when the folder no longer makes it.</param>
/// <param name="Message">As the user left it in the box. Leading and trailing blank space is dropped; at most <see cref="CommitRequest.MostMessageCharacters"/>.</param>
public sealed record CommitRequest(ThreadId Thread, string Tree, string Message)
{
    /// <summary>The longest message Saffron commits: 64 KiB of text.</summary>
    public const int MostMessageCharacters = 64 * 1024;
}

/// <summary>Why a thread has no commit to offer. None: it has one, though it may have no files.</summary>
public enum CommitUnavailable
{
    None,

    /// <summary>No such thread.</summary>
    NotFound,

    /// <summary>A Scratchpad thread (AC-9): the Diff panel stays, with a sentence.</summary>
    Scratchpad,

    /// <summary>The thread's folder is not a git repository Saffron can use (AC-9).</summary>
    NotARepository,

    /// <summary>Saffron's git is missing, refused or changed since it was pinned.</summary>
    GitUnavailable,

    /// <summary>A turn is running or queued: the files are still changing.</summary>
    ThreadWorking,

    /// <summary>No snapshot of the thread's folder has been written yet, so nothing is known to be the thread's.</summary>
    NothingRecorded,

    /// <summary>The thread's snapshots, or the folder as it is now, could not be read.</summary>
    Unreadable,

    /// <summary>More files changed than Saffron commits at once (<see cref="CommitState.MostFiles"/>).</summary>
    TooManyFiles,
}

/// <param name="Tree">
/// Opaque: the tree the folder makes now, in the thread's snapshot store. Handed back in <see cref="CommitRequest.Tree"/>. Null when
/// <paramref name="Unavailable"/> is not <see cref="CommitUnavailable.None"/>.
/// </param>
/// <param name="Files">What a commit would take, from the thread's first snapshot or its last commit to now, with A/M/D/R marks; at most <see cref="MostListed"/>. Empty: nothing to commit.</param>
/// <param name="MoreFiles">Files beyond <paramref name="Files"/>: they are committed too.</param>
/// <param name="Review">The project's review rule checked for <paramref name="Tree"/>.</param>
/// <param name="LastCommit">The thread's last commit, for the committed state and the commit row; null before the first.</param>
public sealed record CommitState(
    ThreadId Thread, CommitUnavailable Unavailable, string? Tree, IReadOnlyList<ChangedFile> Files, int MoreFiles, ReviewCheck Review, CommitMade? LastCommit)
{
    /// <summary>
    /// Committing with hooks would run one of the user's (a <c>pre-commit</c>, <c>prepare-commit-msg</c>, <c>commit-msg</c>,
    /// <c>post-commit</c>, <c>reference-transaction</c> or <c>post-index-change</c>), outside Saffron's sandbox (ADR 0063, point 9). The panel always says so.
    /// </summary>
    public bool HooksWillRun { get; init; }

    /// <summary>The thread's project, for its review rule (<see cref="IReviewRules"/>); null when there is no commit to offer.</summary>
    public string? ProjectId { get; init; }

    /// <summary>
    /// Which steps ran on these changes and how (proposal 0003, C; ADR 0058 point 10): a rule's reviewer that never ran first, then each
    /// step in the order it first ran, its newest run speaking for it. Empty when no step ran.
    /// </summary>
    public IReadOnlyList<StepRan> Steps { get; init; } = [];

    /// <summary>The project's stored answer to running the user's hooks.</summary>
    public HooksAnswer Hooks { get; init; }

    /// <summary>
    /// The files to commit include something under the hooks folder git uses, or a <c>.gitattributes</c> file (infosec re-review of
    /// stream A, L-2): what they hold runs at a later commit or staging, whatever the hooks answer. The panel flags it.
    /// </summary>
    public bool TouchesHooksOrAttributes { get; init; }

    /// <summary>
    /// The files to commit include the project's own <c>.saffron/commands.yml</c>, the file Saffron reads the project's commands
    /// from (feature 0034, AC-10; ADR 0074, point 9): a line committed there can be allowed for a thread. The panel calls it out.
    /// </summary>
    public bool TouchesProjectCommands { get; init; }

    /// <summary>The most files the state lists; the rest are counted in <see cref="MoreFiles"/>.</summary>
    public const int MostListed = 500;

    /// <summary>The most files one commit takes.</summary>
    public const int MostFiles = 10_000;

    /// <summary>There is something to commit.</summary>
    public bool HasChanges => Unavailable == CommitUnavailable.None && Files.Count + MoreFiles > 0;

    /// <summary>A state with no commit to offer.</summary>
    public static CommitState Without(ThreadId thread, CommitUnavailable why, CommitMade? lastCommit = null) =>
        new(thread, why, Tree: null, [], MoreFiles: 0, ReviewCheck.NotChecked, lastCommit);
}

/// <summary>The project's review rule, checked for one tree (feature 0020, AC-2).</summary>
/// <param name="Met">Every reviewer in the rule passed this very tree.</param>
/// <param name="Reviewers">One per requirement of the rule, in its order.</param>
/// <param name="RuleProblem">The rule could not be read: it is not met until it is set again. A sentence for the bar.</param>
public sealed record ReviewCheck(bool Met, IReadOnlyList<ReviewerCheck> Reviewers, string? RuleProblem = null)
{
    /// <summary>Not checked: there is no tree to check.</summary>
    public static ReviewCheck NotChecked { get; } = new(Met: false, []);
}

/// <summary>Where one reviewer of the rule stands for the tree (what the Commit bar waits for).</summary>
public enum ReviewerStatus
{
    /// <summary>It passed this very tree.</summary>
    Passed,

    /// <summary>It has not reviewed this thread.</summary>
    NotReviewed,

    /// <summary>It passed a tree the thread has changed since: a later change voids a review.</summary>
    ChangedSinceReview,

    /// <summary>It reviewed this thread, but from a place the rule does not trust: a project's agent or a project's workflow (ADR 0063, point 11).</summary>
    NotTrusted,

    /// <summary>It reviewed this tree and what it returned does not meet its condition.</summary>
    DidNotPass,
}

/// <param name="Agent">The reviewer agent's name.</param>
/// <param name="Condition">What it must return, as the rule writes it, such as <c>verdict in ["pass", "pass_with_comments"]</c>.</param>
/// <param name="Review">The review this status is about: the one that covers the tree, the newest that passed another, or the one that did not pass. Null for <see cref="ReviewerStatus.NotReviewed"/>.</param>
public sealed record ReviewerCheck(string Agent, string Condition, ReviewerStatus Status, ReviewRef? Review);

/// <summary>One reviewer execution in the thread.</summary>
/// <param name="StepExecutionId">The execution, as the thread's events name it.</param>
/// <param name="Step">The workflow step's id; null for a one-agent thread's turn.</param>
/// <param name="At">When it finished.</param>
public sealed record ReviewRef(string StepExecutionId, string? Step, DateTimeOffset At);

/// <summary>A commit the thread made.</summary>
/// <param name="Commit">The commit's full id.</param>
/// <param name="ShortCommit">Its first 7 characters, as git shows it.</param>
/// <param name="FirstLine">The message's first line.</param>
/// <param name="WithoutReview">The user chose "Commit without review".</param>
/// <param name="Reviews">The reviews that covered it, one per requirement of the rule; empty without review.</param>
public sealed record CommitMade(string Commit, string ShortCommit, string Branch, string FirstLine, bool WithoutReview, IReadOnlyList<ReviewRef> Reviews, DateTimeOffset At)
{
    /// <summary>The user's hooks were allowed to run on it; false: every hook was skipped (ADR 0063, point 9).</summary>
    public bool HooksRan { get; init; }

    /// <summary>The commit holds other than what was staged for it: a hook changed or staged files (risk R-073).</summary>
    public bool ChangedByHooks { get; init; }
}

/// <summary>What a commit came to.</summary>
public abstract record CommitResult;

public sealed record Committed(CommitMade Commit) : CommitResult;

/// <summary>Nothing was committed and nothing in the thread changed.</summary>
/// <param name="GitReason">Git's own reason (or a hook's), one line, for <see cref="CommitRefusal"/>s git gave; never logged or stored.</param>
/// <param name="Unavailable">For <see cref="CommitRefusal.Unavailable"/>: why there is no commit to offer.</param>
public sealed record CommitRefused(CommitRefusal Reason, string? GitReason = null, CommitUnavailable Unavailable = CommitUnavailable.None) : CommitResult;

/// <summary>Why a commit was refused. The panel writes the sentence; <see cref="CommitRefused.GitReason"/> adds git's own.</summary>
public enum CommitRefusal
{
    /// <summary>There is no commit to offer: see <see cref="CommitRefused.Unavailable"/>.</summary>
    Unavailable,

    /// <summary>The folder changed since the state was read: look again.</summary>
    TreeChanged,

    /// <summary>The review rule is not met for this tree.</summary>
    ReviewRequired,

    EmptyMessage,

    MessageTooLong,

    /// <summary>The files are as the branch has them.</summary>
    NothingToCommit,

    /// <summary>Git has no user.name or user.email.</summary>
    NoIdentity,

    /// <summary>Another git holds the index.</summary>
    IndexLocked,

    /// <summary>Something else is already staged in the repository.</summary>
    AlreadyStaged,

    /// <summary>The index has unmerged entries.</summary>
    Conflict,

    /// <summary>A detached HEAD, or the worktree is on another branch.</summary>
    NotOnBranch,

    /// <summary>The branch has no commit yet.</summary>
    NoCommits,

    /// <summary>The hooks folder inside the work tree differs from when the thread started, so its hooks are not run.</summary>
    HooksChanged,

    /// <summary>The user's hooks would run and the project's answer has not been given: ask, then commit again.</summary>
    HooksNotAnswered,

    /// <summary>Another thread is working in the same folder: what it writes would be committed with this one (risk R-073).</summary>
    AnotherThreadWorking,

    /// <summary>The user's configuration asks for a signature, and signing failed.</summary>
    SigningFailed,

    /// <summary>The repository's configuration is one Saffron's git refuses.</summary>
    RepositoryUnsupported,

    GitUnavailable,

    TimedOut,

    /// <summary>Git refused, a hook among the reasons: <see cref="CommitRefused.GitReason"/> says why.</summary>
    Failed,
}

/// <summary>
/// The commit message drafted from the thread's diff (feature 0020, AC-4; ADR 0063, point 6): one call to the thread's provider,
/// its small model, no tools.
/// </summary>
public interface ICommitMessageDrafts
{
    /// <summary>A suggestion for the box, or a draft with no message when it could not be made. Never logged.</summary>
    Task<CommitDraft> DraftAsync(ThreadId thread, CancellationToken cancellationToken);
}

/// <param name="Message">The drafted message; null when the draft could not be made (the box stays empty with a sentence).</param>
public sealed record CommitDraft(string? Message);

/// <summary>One step of the steps-ran summary: its name (the workflow step's id, or the agent's name) and how it ran.</summary>
public sealed record StepRan(string Name, StepRanStatus Status);

public enum StepRanStatus
{
    /// <summary>A reviewer the rule names that never ran in the thread.</summary>
    NotRun,

    /// <summary>It completed on the tree a commit takes now.</summary>
    Ran,

    /// <summary>It completed, on an earlier version: the files changed since.</summary>
    ChangedSince,

    /// <summary>Its newest run failed or was stopped.</summary>
    Failed,
}
