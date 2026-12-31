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

    /// <summary>
    /// "Push" (feature 0035, AC-10): pushes the thread's branch, as it is now, to <see cref="CommitState.Push"/>'s destination,
    /// with nothing to commit first. Saffron's own git runs <c>git push</c> with the user's git credentials and settings, never
    /// forced (ADR 0075, points 2 and 3). Refused, sending nothing, when the branch is no longer at
    /// <see cref="PushRequest.Commit"/>, the thread is working, there is no destination or nothing to push, or the user's
    /// <c>pre-push</c> hook would run and the hooks question has not been answered. Cancelling <paramref name="cancellationToken"/>
    /// kills git (<see cref="PushRefusal.Cancelled"/>). At a <c>publish</c> stop, a push that succeeded completes the step.
    /// </summary>
    Task<PushResult> PushAsync(PushRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the push switch for the thread's project (feature 0035, AC-9): off the first time in a project, then as the user
    /// last left it there, in Saffron's own settings, never the repository. Returns the switch as kept; false when the thread
    /// has no project.
    /// </summary>
    Task<bool> SetPushSwitchAsync(ThreadId thread, bool pushOn, CancellationToken cancellationToken);

    /// <summary>
    /// "Finish without publishing" at a <c>publish</c> stop (feature 0035, AC-2): the step completes with what was committed at
    /// this stop (<c>committed</c>, <c>commit</c> and <c>branch</c> of a commit made since the step began, else
    /// <c>committed: false</c>) and <c>pushed: false</c>, and the workflow carries on. <see cref="SendBlock.ThreadBusy"/> when
    /// the thread is not held at a publish step, or while a push of the thread's is running; <see cref="SendBlock.NotSaved"/>
    /// when the store refused it and nothing changed.
    /// </summary>
    Task<SendBlock> FinishWithoutPublishingAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// "Stop" at a <c>publish</c> stop (feature 0035, AC-2): the thread stops at the step, as a gate's Stop does; nothing is
    /// committed or pushed. Run it again (<see cref="SendBlock.RunOwnStepAgain"/>) holds it at the step once more. As
    /// <see cref="FinishWithoutPublishingAsync"/> for what it returns.
    /// </summary>
    Task<SendBlock> StopAtPublishAsync(ThreadId thread, CancellationToken cancellationToken);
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
    /// <summary>
    /// The <see cref="CommitState.Listed"/> of the state the user looked at (feature 0057, AC-1): a commit is refused with <see cref="CommitRefusal.TreeChanged"/> when the same files would
    /// now be committed otherwise, as after a <c>git reset</c> in a terminal. Never left out: a request without it is refused.
    /// </summary>
    public string? Listed { get; init; }

    /// <summary>
    /// "Commit and push" (feature 0035, AC-9): once the commit is made, the branch is pushed as <see cref="ICommitService.PushAsync"/>
    /// pushes it. A push refused after the commit leaves the commit made: <see cref="Committed.Push"/> says why.
    /// </summary>
    public bool Push { get; init; }

    /// <summary>For <see cref="Push"/>: as <see cref="PushRequest.Shown"/>.</summary>
    public PushShown? PushShown { get; init; }

    /// <summary>
    /// "Commit, push and open PR" (feature 0036, AC-7): once the commit is made and pushed, the pull request is opened from exactly this
    /// text, as <see cref="IPullRequestService.OpenAsync"/> opens it. Only with <see cref="Push"/>; never after Commit without review.
    /// </summary>
    public PullRequestEdit? PullRequest { get; init; }

    /// <summary>
    /// "Commit without hooks" (ADR 0075, amendment 8; issue #72): the user's press after <see cref="CommitRefusal.HooksChanged"/>, for this one commit.
    /// No hook runs, everything else is checked as ever, and the project's answer stays as it is. It never pushes, whatever <see cref="Push"/> says; at a
    /// <c>publish</c> stop with <see cref="Push"/>, the step waits for the push. Refused with <see cref="CommitRefusal.HooksNotChanged"/> when the hooks are as
    /// they were. Only the Commit panel sets it.
    /// </summary>
    public bool WithoutHooks { get; init; }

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
    /// <summary>Opaque: the commit the branch was at and the files that would be committed on it. Handed back in <see cref="CommitRequest.Listed"/>. Null with no commit to offer.</summary>
    public string? Listed { get; init; }

    /// <summary>
    /// Changed files that aren't in this commit, as the thread's snapshots keep no copy of them as they are (feature 0057, AC-1): one that git ignores though it is tracked, or one that is
    /// too large. Saffron never commits what it could not show. At most <see cref="MostNoCopy"/>; the rest are counted in <see cref="MoreNoCopy"/>.
    /// </summary>
    public IReadOnlyList<string> NoCopy { get; init; } = [];

    /// <summary>Files beyond <see cref="NoCopy"/>.</summary>
    public int MoreNoCopy { get; init; }

    /// <summary>The most of them that are named.</summary>
    public const int MostNoCopy = 3;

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

    /// <summary>Where a push of the thread's branch would go, and whether there is anything to push (feature 0035, AC-5 and AC-10).</summary>
    public PushFacts Push { get; init; } = PushFacts.None;

    /// <summary>How many commits the thread made before <see cref="LastCommit"/> (DQ-445).</summary>
    public int EarlierCommits { get; init; }

    /// <summary>The thread's last push sent the commit the branch is at, and the user pressed "Push without hooks" for it (ADR 0075, amendment 8).</summary>
    public bool PushedWithoutHooks { get; init; }

    /// <summary>
    /// The push switch as the user last left it in the thread's project; off the first time (feature 0035, AC-9). On at a <c>publish</c>
    /// step whose <c>pull_request:</c> asks for one (feature 0036, AC-9), whatever the project's value, which is not saved by it.
    /// </summary>
    public bool PushOn { get; init; }

    /// <summary>
    /// The id of the workflow's <c>publish</c> step the thread is held at (feature 0035, AC-1): the panel offers "Finish without
    /// publishing" and "Stop", and a commit or push it makes completes the step. Null when the thread is not held at one.
    /// </summary>
    public string? PublishStep { get; init; }

    /// <summary>The pull request part (feature 0036): the PR switch, its reason when not offered, and the thread's pull request.</summary>
    public PullRequestFacts PullRequest { get; init; } = PullRequestFacts.None;

    /// <summary>Saffron pushed the thread's branch before (feature 0057, AC-1): a pull request can be offered with no commit of Saffron's.</summary>
    public bool HasPushed { get; init; }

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
public sealed record ReviewerCheck(string Agent, string Condition, ReviewerStatus Status, ReviewRef? Review)
{
    /// <summary>The rule names the project's own agent of that name (<see cref="ReviewRequirement"/>): whoever can change the project can change it.</summary>
    public bool FromProject { get; init; }
}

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

    /// <summary>The user pressed "Commit without hooks" (ADR 0075, amendment 8); not set for a project whose answer is to skip them.</summary>
    public bool WithoutHooks { get; init; }
}

/// <summary>What a commit came to.</summary>
public abstract record CommitResult;

public sealed record Committed(CommitMade Commit) : CommitResult
{
    /// <summary>
    /// For "Commit and push" (<see cref="CommitRequest.Push"/>): what the push came to after the commit was made; null when no
    /// push was asked for. A <see cref="PushRefused"/> here leaves the commit made.
    /// </summary>
    public PushResult? Push { get; init; }

    /// <summary>For "Commit, push and open PR": what the opening came to after the push; null when none was asked for or the push failed.</summary>
    public PullRequestResult? PullRequest { get; init; }
}

/// <summary>Nothing was committed and nothing in the thread changed.</summary>
/// <param name="GitReason">Git's own reason (or a hook's), one line, for <see cref="CommitRefusal"/>s git gave; never logged or stored.</param>
/// <param name="Unavailable">For <see cref="CommitRefusal.Unavailable"/>: why there is no commit to offer.</param>
public sealed record CommitRefused(CommitRefusal Reason, string? GitReason = null, CommitUnavailable Unavailable = CommitUnavailable.None) : CommitResult
{
    /// <summary>For <c>ProgramInTree</c>: the git configuration key that names the program (<c>filter.x.clean</c>), never its value. Safe to draw.</summary>
    public string? Setting { get; init; }

    /// <summary>With <see cref="Setting"/>: why, for the way out the panel gives.</summary>
    public ProgramCause Cause { get; init; }

    /// <summary>
    /// For <see cref="CommitRefusal.HooksChanged"/>: the panel offers "Commit without hooks" (<see cref="CommitRequest.WithoutHooks"/>). False when a hook
    /// could not be left out.
    /// </summary>
    public bool OffersWithoutHooks { get; init; }
}

/// <summary>Why a program of the user's git configuration is refused.</summary>
public enum ProgramCause
{
    /// <summary>It is, or takes its code or a file from, where an agent can write.</summary>
    InTree,

    /// <summary>Only because Python would load modules from the folder it runs in.</summary>
    PythonModule,

    /// <summary>A filter has <c>%f</c> inside quotes, where a file's name could end them.</summary>
    QuotedFileName,
}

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

    /// <summary>Asked to leave changed hooks out, and there is no changed hook any more: nothing was done.</summary>
    HooksNotChanged,

    /// <summary>Asked to leave changed hooks out, and the project's answer about hooks is another by now: nothing was done.</summary>
    HooksAnswerChanged,

    /// <summary>The user's hooks would run and the project's answer has not been given: ask, then commit again.</summary>
    HooksNotAnswered,

    /// <summary>Another thread is working in the same folder: what it writes would be committed with this one (risk R-073).</summary>
    AnotherThreadWorking,

    /// <summary>The user's configuration asks for a signature, and signing failed.</summary>
    SigningFailed,

    /// <summary>The repository's configuration is one Saffron's git refuses.</summary>
    RepositoryUnsupported,

    /// <summary>The user's git configuration, or a file it includes, is inside the work tree, where an agent could change it (issue #47).</summary>
    ConfigurationInTree,

    /// <summary>A program the user's git configuration runs is where an agent could change it, or loads its code from there (<c>python -m</c>, <c>npx</c>).</summary>
    ProgramInTree,

    /// <summary>A program git runs was not found, and Saffron had left folders of the PATH out: relative ones and those an agent can write.</summary>
    ProgramLeftOut,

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

/// <param name="Commit">
/// The commit the panel showed as the branch's (<see cref="PushFacts.Commit"/>): the push is refused with
/// <see cref="PushRefusal.BranchMoved"/> when the branch is no longer there, so what is sent is what the user saw.
/// </param>
public sealed record PushRequest(ThreadId Thread, string Commit)
{
    /// <summary>
    /// Where the panel said the push goes (<see cref="PushFacts.Shown"/>): refused with <see cref="PushRefusal.DestinationChanged"/>, sending
    /// nothing, when it would now go elsewhere. Null compares nothing: only for a caller that showed no destination.
    /// </summary>
    public PushShown? Shown { get; init; }

    /// <summary>"Push without hooks" (ADR 0075, amendment 8): as <see cref="CommitRequest.WithoutHooks"/>, for this one push after <see cref="PushRefusal.HooksChanged"/>.</summary>
    public bool WithoutHooks { get; init; }

    /// <summary>"Push and open PR" (feature 0036, AC-7): once pushed, the pull request is opened from exactly this text.</summary>
    public PullRequestEdit? PullRequest { get; init; }
}

/// <summary>The destination as the panel shows it (<see cref="PushFacts"/>), handed back with the press so that what was read is what is done.</summary>
public sealed record PushShown(string? Remote, string? Branch, string? DestinationBranch, string? Host, bool LocalFolder);

/// <summary>Why a thread's branch has no push destination (feature 0035, AC-5; DQ-244 gives each its sentence).</summary>
public enum PushUnavailable
{
    /// <summary>It has one.</summary>
    None,

    /// <summary>The thread has no commit to offer (<see cref="CommitState.Unavailable"/>), so no push either.</summary>
    NoCommitPlace,

    /// <summary>The repository has no remote.</summary>
    NoRemote,

    /// <summary>Several remotes, none of them <c>origin</c>, and the branch has no upstream: the user sets one.</summary>
    SeveralRemotes,

    /// <summary>The branch tracks an upstream of another name: Saffron pushes only to a branch of the same name.</summary>
    UpstreamNameDiffers,

    /// <summary><c>HEAD</c> is detached, or names something that is not a branch.</summary>
    Detached,

    /// <summary>A worktree thread's checked-out branch is not the thread's own.</summary>
    NotOnBranch,

    /// <summary>The branch has no commit yet.</summary>
    NoCommits,

    /// <summary>The remote's or the branch's name is one Saffron never hands to git.</summary>
    InvalidName,

    /// <summary>Saffron's git is missing, refused or changed since it was pinned.</summary>
    GitUnavailable,

    /// <summary>The repository's configuration is one Saffron's git refuses.</summary>
    RepositoryUnsupported,

    /// <summary>The user's git configuration, or a file it includes, is inside the work tree, where an agent could change it (issue #47).</summary>
    ConfigurationInTree,

    /// <summary>A program the user's git configuration runs is where an agent could change it, or loads its code from there (<c>python -m</c>, <c>npx</c>).</summary>
    ProgramInTree,

    TimedOut,

    /// <summary>The destination could not be read for another reason.</summary>
    Failed,
}

/// <summary>Where the thread's branch would be pushed, read with no network (feature 0035, AC-5). Never a URL.</summary>
/// <param name="Unavailable">Why there is no destination; <see cref="PushUnavailable.None"/> when the rest is set.</param>
/// <param name="Remote">The remote's name, such as <c>origin</c>. Drawn with each hidden character as U+FFFD.</param>
/// <param name="Branch">The local branch pushed, without <c>refs/heads/</c>. Drawn with each hidden character as U+FFFD.</param>
/// <param name="DestinationBranch">The branch it goes to on the remote. Drawn with each hidden character as U+FFFD.</param>
/// <param name="Commit">The commit the branch is at: hand it back in <see cref="PushRequest.Commit"/>.</param>
/// <param name="SomethingToPush">
/// The branch is ahead of the remote's copy as last fetched, or no copy is known yet (a first push). Saffron does not fetch.
/// </param>
/// <param name="UpstreamSet">The branch already tracks this destination; false: the first push sets it.</param>
public sealed record PushFacts(
    PushUnavailable Unavailable, string? Remote, string? Branch, string? DestinationBranch, string? Commit, bool SomethingToPush, bool UpstreamSet)
{
    /// <summary>
    /// The user's <c>pre-push</c> hook would run on a push with hooks, outside Saffron's sandbox (feature 0035, AC-8): the panel
    /// says so. The project's hooks answer (<see cref="CommitState.Hooks"/>) decides whether it runs.
    /// </summary>
    public bool PrePushHookWillRun { get; init; }

    /// <summary>
    /// The host git really pushes to, from the effective push URL (pushurl, insteadOf and pushInsteadOf applied; several joined with
    /// ", "), with no user name, port, path or query; null when there is none to name (infosec over feature 0035, L-4). Shown only:
    /// never logged, stored or written to an event.
    /// </summary>
    public string? Host { get; init; }

    /// <summary>The remote is a folder on this computer (a local path or <c>file://</c>).</summary>
    public bool LocalFolder { get; init; }

    /// <inheritdoc cref="PushRefused.Setting"/>
    public string? Setting { get; init; }

    /// <summary>With <see cref="Setting"/>: why, for the way out the panel gives.</summary>
    public ProgramCause Cause { get; init; }

    /// <summary>
    /// The commits to be sent that Saffron didn't make (feature 0057, AC-2); null when there are none, or no destination. While there are some, a commit is never pushed with the same press
    /// (<see cref="PushRefusal.CommitsNotMadeBySaffron"/>).
    /// </summary>
    public OutsideCommits? Outside { get; init; }

    /// <summary>There is a destination and something to send: the panel offers the push.</summary>
    public bool CanPush => Unavailable == PushUnavailable.None && SomethingToPush;

    /// <summary>What the panel shows of the destination: hand it back in <see cref="PushRequest.Shown"/>.</summary>
    public PushShown Shown => new(Remote, Branch, DestinationBranch, Host, LocalFolder);

    /// <summary>No destination, as for a thread with no commit to offer.</summary>
    public static PushFacts None { get; } = new(PushUnavailable.NoCommitPlace, null, null, null, null, SomethingToPush: false, UpstreamSet: false);
}

/// <summary>What a push came to (feature 0035, AC-6).</summary>
public abstract record PushResult;

/// <summary>The branch was pushed, and the thread recorded <c>branch_pushed</c>.</summary>
public sealed record BranchPushed(PushMade Push) : PushResult
{
    /// <summary>For "Push and open PR": what the opening came to; null when none was asked for.</summary>
    public PullRequestResult? PullRequest { get; init; }
}

/// <summary>Nothing was pushed, or the remote refused it. Nothing in the thread changed.</summary>
/// <param name="GitReason">
/// Git's (or the remote's, or a hook's) own reason, one line, with any URL's user name and password removed, at most 300
/// characters; null when there is none. Shown to the user; never logged or stored.
/// </param>
/// <param name="Unavailable">For <see cref="PushRefusal.Unavailable"/>: why there is no destination.</param>
public sealed record PushRefused(PushRefusal Reason, string? GitReason = null, PushUnavailable Unavailable = PushUnavailable.None) : PushResult
{
    /// <summary>For <c>ProgramInTree</c>: the git configuration key that names the program (<c>filter.x.clean</c>), never its value. Safe to draw.</summary>
    public string? Setting { get; init; }

    /// <summary>With <see cref="Setting"/>: why, for the way out the panel gives.</summary>
    public ProgramCause Cause { get; init; }

    /// <summary>For <see cref="PushRefusal.HooksChanged"/>: the panel offers "Push without hooks" (<see cref="PushRequest.WithoutHooks"/>).</summary>
    public bool OffersWithoutHooks { get; init; }

    /// <summary>For <see cref="PushRefusal.LfsAddressChanged"/>: the host the large files would go to, alone; null when there is none to name. Safe to draw.</summary>
    public string? LfsHost { get; init; }
}

/// <summary>A push the thread made: the row "Pushed to origin as saffron/…" (DQ-245) and the panel's pushed state.</summary>
/// <param name="Remote">The remote's name; never its URL.</param>
/// <param name="ShortCommit">The commit's first 7 characters.</param>
/// <param name="HooksRan">The user's <c>pre-push</c> hooks were allowed to run.</param>
/// <param name="SetUpstream">The push set the branch's upstream (its first push).</param>
public sealed record PushMade(
    string Remote, string Branch, string DestinationBranch, string Commit, string ShortCommit, bool HooksRan, bool SetUpstream, DateTimeOffset At)
{
    /// <summary>The user pressed "Push without hooks" (ADR 0075, amendment 8).</summary>
    public bool WithoutHooks { get; init; }
}

/// <summary>Why a push was refused (feature 0035, AC-6; DQ-246 gives each its sentence). <see cref="PushRefused.GitReason"/> adds git's own.</summary>
public enum PushRefusal
{
    /// <summary>There is no destination: see <see cref="PushRefused.Unavailable"/>.</summary>
    Unavailable,

    /// <summary>The branch is not ahead of the remote's copy as last fetched.</summary>
    NothingToPush,

    /// <summary>A turn is running or queued, another commit or push of the thread is under way, or another thread is working in the same folder.</summary>
    ThreadWorking,

    /// <summary>The user's <c>pre-push</c> hook would run and the project's hooks answer has not been given: ask, then push again.</summary>
    HooksNotAnswered,

    /// <summary>The branch is no longer at the commit the panel showed, or its destination changed: look again.</summary>
    BranchMoved,

    /// <summary>The remote has commits the branch does not. Saffron never forces.</summary>
    RejectedNonFastForward,

    /// <summary>The remote refused the update: a hook there, or a protected branch.</summary>
    RejectedRemote,

    /// <summary>The remote, or the user's SSH agent or credential helper, refused the credentials or needed a terminal to ask.</summary>
    AuthFailed,

    /// <summary>The remote could not be reached.</summary>
    Unreachable,

    /// <summary>The push ran past its 10-minute limit and git was killed.</summary>
    TimedOut,

    /// <summary>The user cancelled and git was killed.</summary>
    Cancelled,

    /// <summary>The hooks folder inside the work tree differs from when the thread started, so its hooks are not run.</summary>
    HooksChanged,

    /// <summary>Asked to leave changed hooks out, and there is no changed hook any more: nothing was done.</summary>
    HooksNotChanged,

    /// <summary>Asked to leave changed hooks out, and the project's answer about hooks is another by now: nothing was done.</summary>
    HooksAnswerChanged,

    GitUnavailable,

    /// <summary>The repository's configuration is one Saffron's git refuses.</summary>
    RepositoryUnsupported,

    /// <summary>The user's git configuration, or a file it includes, is inside the work tree, where an agent could change it (issue #47).</summary>
    ConfigurationInTree,

    /// <summary>A program the user's git configuration runs is where an agent could change it, or loads its code from there (<c>python -m</c>, <c>npx</c>).</summary>
    ProgramInTree,

    /// <summary>A program git runs was not found, and Saffron had left folders of the PATH out: relative ones and those an agent can write.</summary>
    ProgramLeftOut,

    /// <summary>Where the push goes changed while it was being made: another host or repository (issue #47).</summary>
    DestinationChanged,

    /// <summary>The project's <c>.lfsconfig</c>, changed in this thread, sends large files to an address: see <see cref="PushRefused.LfsHost"/>.</summary>
    LfsAddressChanged,

    /// <summary>
    /// "Commit and push" with commits to be sent that Saffron didn't make (feature 0057, AC-2): the commit was made, and the push is a press of its own. A thread held at a <c>publish</c> step
    /// stays there for it.
    /// </summary>
    CommitsNotMadeBySaffron,

    /// <summary>Git refused for another reason, a <c>pre-push</c> hook among them: <see cref="PushRefused.GitReason"/> says why.</summary>
    Failed,
}
