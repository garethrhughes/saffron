using Saffron.Contracts.Common;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Commits;

/// <summary>
/// A thread's pull request (feature 0036; ADR 0076): its title and body drafted for the user to edit, the opening, its checks, the
/// merge watch and the removal of the worktree once merged, and the token Saffron uses with the host. Only GitHub.com in 5c, behind
/// a host interface in Core. Nothing is sent to the host that the user has not seen: the title and body are exactly the editor's
/// text. The title, body, repository and check names are never logged, stored or written to an event.
/// </summary>
public interface IPullRequestService
{
    /// <summary>
    /// The title and body drafted for the editor (AC-5): the title from the message's first line, the body from the rest and, at a
    /// <c>publish</c> stop whose <c>pull_request:</c> names <c>body_from</c>, that step output's text under it. Control and format
    /// characters other than line breaks and tabs are removed. Never stored.
    /// </summary>
    /// <param name="commitMessage">The message in the Commit panel's box when the user is committing; null or empty: the thread's last commit's, else the branch tip's.</param>
    Task<PullRequestText> DraftAsync(ThreadId thread, string? commitMessage, CancellationToken cancellationToken);

    /// <summary>
    /// "Open a pull request" (AC-8), with everything already pushed: the destination read again, the host asked for an open pull
    /// request with that head, and only then a new one opened from exactly <see cref="OpenPullRequestRequest.Edit"/>. A thread holds
    /// at most one: when it has one, that one is returned and nothing is sent. At a <c>publish</c> stop, an opening that succeeded
    /// completes the step. Cancelling <paramref name="cancellationToken"/> stops it (<see cref="PullRequestRefusal.Cancelled"/>).
    /// </summary>
    Task<PullRequestResult> OpenAsync(OpenPullRequestRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the PR switch for the thread's project (AC-7): off the first time, then as last left, in Saffron's own settings
    /// (<c>commit.pull_request.&lt;projectId&gt;</c>). Turning it on does not change the push switch here: the panel turns that on
    /// with it. Returns the switch as kept; false when the thread has no project.
    /// </summary>
    Task<bool> SetPullRequestSwitchAsync(ThreadId thread, bool pullRequestOn, CancellationToken cancellationToken);

    /// <summary>Keeps "Open as a draft" for the thread's project (AC-6; <c>commit.draft.&lt;projectId&gt;</c>). As <see cref="SetPullRequestSwitchAsync"/>.</summary>
    Task<bool> SetDraftSwitchAsync(ThreadId thread, bool draft, CancellationToken cancellationToken);

    /// <summary>
    /// "Remove the worktree once merged" (AC-11): for a New worktree thread only; off for every thread and never remembered for
    /// another. Can be set before the pull request is opened, or while it is open. Off stops the watch. Returns the switch as now
    /// held: false when the thread cannot be watched.
    /// </summary>
    Task<bool> SetRemoveWhenMergedAsync(ThreadId thread, bool removeOn, CancellationToken cancellationToken);

    /// <summary>"Wait again" (AC-10): a new 60 minutes of waiting for the pull request's checks. False when the thread has no pull request.</summary>
    Task<bool> WaitForChecksAgainAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// The user clicked the pull request's link (AC-14): Saffron opens the address it built itself, through the platform's launcher,
    /// only when it starts with the host's own prefix (<c>https://github.com/</c>). The UI never starts a process.
    /// </summary>
    Task<LinkOpening> OpenLinkAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>Whether a pasted token is saved for the thread's host (AC-3): read without the keychain's own prompt, and never its value.</summary>
    Task<HostTokenState> ReadTokenStateAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>
    /// The token dialog's Save (AC-3): the shape checked (1 to 255 printable ASCII characters, no spaces), then checked with the host
    /// against the thread's repository, then saved in the keychain only. Never echoed, logged or kept anywhere else.
    /// </summary>
    Task<TokenSaveResult> SaveTokenAsync(ThreadId thread, SecretText token, CancellationToken cancellationToken);

    /// <summary>The saved token's Remove (AC-3): deleting a token that is not there is a success.</summary>
    Task<TokenSaveResult> RemoveTokenAsync(ThreadId thread, CancellationToken cancellationToken);
}

/// <summary>The title and body as drafted, or as the user edited them.</summary>
/// <param name="BodyFrom">At a <c>publish</c> stop that names <c>body_from</c>, that reference (such as <c>developer.pr_draft</c>), for the hint; else null.</param>
public sealed record PullRequestText(string Title, string Body, string? BodyFrom = null)
{
    /// <summary>The longest title GitHub takes (AC-5).</summary>
    public const int MostTitleCharacters = 256;

    /// <summary>The longest body Saffron sends: 64 KiB of text (AC-5).</summary>
    public const int MostBodyCharacters = 64 * 1024;

    /// <summary>
    /// How many lines the <c>body_from</c> value added to the body (0 when none), for the hint (infosec over feature 0036, M-2; DQ-250):
    /// "+ 42 lines from developer.pr_draft". At most 8 KiB of it is taken, cut with a line that says so.
    /// </summary>
    public int BodyFromLines { get; init; }

    /// <summary>How many characters those lines hold: one long line is not one short one.</summary>
    public int BodyFromCharacters { get; init; }

    /// <summary>The lengths only: never the text.</summary>
    public override string ToString() => $"PullRequestText {{ Title = {Title.Length} chars, Body = {Body.Length} chars, BodyFromLines = {BodyFromLines} }}";
}

/// <summary>What the user asks to open: the editor's exact text, and whether it opens as a draft.</summary>
public sealed record PullRequestEdit(string Title, string Body, bool Draft)
{
    /// <summary>
    /// The host the panel named (<see cref="PullRequestFacts.Host"/>). With <see cref="Repository"/>: when the remote now leads elsewhere,
    /// nothing is pushed or opened. Null compares nothing: only for a caller that showed none.
    /// </summary>
    public string? Host { get; init; }

    /// <summary>The repository the panel named (<see cref="PullRequestFacts.Repository"/>).</summary>
    public string? Repository { get; init; }

    /// <summary>The flag only: never the text.</summary>
    public override string ToString() => $"PullRequestEdit {{ Draft = {Draft} }}";
}

/// <param name="Edit">The editor's text and the draft switch.</param>
public sealed record OpenPullRequestRequest(ThreadId Thread, PullRequestEdit Edit);

/// <summary>Why the PR switch is not offered (AC-1; DQ-249 gives each its sentence). None: it is.</summary>
public enum PullRequestUnavailable
{
    None,

    /// <summary>The branch has no push destination (5b's reason, shown as for the push switch: see <see cref="PushFacts.Unavailable"/>).</summary>
    NoPushDestination,

    /// <summary>The push URL's host is not one Saffron opens pull requests on: "Pull requests for this host come in a later update".</summary>
    OtherHost,

    /// <summary>The remote has several push URLs.</summary>
    SeveralPushUrls,

    /// <summary>The push URL is a folder on this computer.</summary>
    LocalFolder,

    /// <summary>The push URL is the host's, but names no repository Saffron accepts (or is not a plain address).</summary>
    NoRepository,
}

/// <summary>The Commit panel's pull request part (AC-1, AC-6, AC-7, AC-11), read with the rest of <see cref="CommitState"/>.</summary>
/// <param name="Unavailable">Why the PR switch is not offered; <see cref="PullRequestUnavailable.None"/> when it is.</param>
public sealed record PullRequestFacts(PullRequestUnavailable Unavailable)
{
    /// <summary>
    /// The PR switch: as last left in the project (off the first time), or on at a <c>publish</c> step whose <c>pull_request:</c>
    /// asks for one (AC-9), whatever the project's value. The push switch is then on too (<see cref="CommitState.PushOn"/>).
    /// </summary>
    public bool On { get; init; }

    /// <summary>"Open as a draft", as last left in the project; off the first time (AC-6).</summary>
    public bool Draft { get; init; }

    /// <summary>The thread is held at a <c>publish</c> step with <c>pull_request:</c> (AC-9): its completion waits for the opening.</summary>
    public bool StepAsks { get; init; }

    /// <summary>The host's name (for example <c>github.com</c>) when the switch is offered; null otherwise. Shown only.</summary>
    public string? Host { get; init; }

    /// <summary>
    /// The repository the pull request would open in, <c>owner/name</c>, when the switch is offered; null otherwise. Shown only, in the
    /// switch's caption, so the user sees where the title and body go before pressing (infosec over feature 0036, H-1; DQ-249).
    /// </summary>
    public string? Repository { get; init; }

    /// <summary>A New worktree thread: "Remove the worktree once merged" is offered (AC-11). A My checkout thread has no worktree to remove.</summary>
    public bool RemoveWhenMergedOffered { get; init; }

    /// <summary>The switch as held for the thread (before or after the opening); never remembered for another thread.</summary>
    public bool RemoveWhenMerged { get; init; }

    /// <summary>The thread's pull request once it has one; null before.</summary>
    public PullRequestView? Opened { get; init; }

    /// <summary>The changes to commit or push touch <c>.github/workflows/</c> or <c>.github/actions/</c> (AC-17): the panel warns.</summary>
    public bool TouchesActions { get; init; }

    /// <summary>
    /// Such files changed since the thread started, and by the repository's record of the remote it has them already, as after a pull (feature 0057): a fact, never with
    /// <see cref="TouchesActions"/>. A command can change that record.
    /// </summary>
    public bool ActionsAlreadyThere { get; init; }

    /// <summary>No PR switch: the thread has no commit to offer.</summary>
    public static PullRequestFacts None { get; } = new(PullRequestUnavailable.NoPushDestination);
}

/// <summary>The thread's pull request, as the panel shows it (AC-8, AC-10, AC-11, AC-14).</summary>
/// <param name="Number">Its number on the host.</param>
/// <param name="Host">The host's name, for the link's text ("#12 on GitHub").</param>
/// <param name="Draft">It was opened as a draft.</param>
/// <param name="AlreadyOpen">It was open before Saffron asked ("A pull request is already open: #N"); Saffron opened nothing.</param>
/// <param name="Checks">The checks line.</param>
/// <param name="Watch">The merge watch's line.</param>
public sealed record PullRequestView(int Number, string Host, bool Draft, bool AlreadyOpen, ChecksLine Checks, MergeWatchLine Watch)
{
    /// <summary>"Remove the worktree once merged" is on for the thread.</summary>
    public bool RemoveWhenMerged { get; init; }

    /// <summary>The thread's worktree was removed after the merge (AC-12): the composer refuses a send.</summary>
    public bool WorktreeRemoved => Watch.Status == MergeWatchStatus.Removed;
}

/// <summary>Where the wait for checks stands (AC-10; DQ-256).</summary>
public enum ChecksStatus
{
    /// <summary>Saffron is waiting: <see cref="ChecksLine.Running"/> of <see cref="ChecksLine.Total"/> are still running (none reported yet when Total is 0).</summary>
    Running,

    Passed,

    /// <summary>At least one failed: <see cref="ChecksLine.FailedNames"/> names at most 5.</summary>
    Failed,

    /// <summary>No checks appeared in the first 5 minutes.</summary>
    NoChecks,

    /// <summary>Waited 60 minutes: "Wait again" starts another 60.</summary>
    StoppedWaiting,

    /// <summary>The last read failed: <see cref="ChecksLine.Problem"/> says why. Saffron tries again unless a token is needed.</summary>
    CouldNotCheck,
}

/// <summary>The checks line (AC-10).</summary>
/// <param name="FailedNames">At most 5 failed checks' names, each drawn with hidden characters as U+FFFD and cut to 80 characters. Shown only: never stored or logged.</param>
/// <param name="Problem">For <see cref="ChecksStatus.CouldNotCheck"/>: the host's code (<see cref="PullRequestRefusal"/>'s name in snake case); else null.</param>
public sealed record ChecksLine(ChecksStatus Status, int Total, int Passed, int Failed, int Running, IReadOnlyList<string> FailedNames, string? Problem = null)
{
    /// <summary>Waiting, with nothing reported yet.</summary>
    public static ChecksLine Waiting { get; } = new(ChecksStatus.Running, 0, 0, 0, 0, []);

    /// <summary>The longest check name shown.</summary>
    public const int MostNameCharacters = 80;

    /// <summary>The most failed checks named.</summary>
    public const int MostFailedNames = 5;
}

/// <summary>Where the merge watch stands (AC-11, AC-12; DQ-257).</summary>
public enum MergeWatchStatus
{
    /// <summary>"Remove the worktree once merged" is off: nothing is watched.</summary>
    Off,

    /// <summary>"Watching for the merge".</summary>
    Watching,

    /// <summary>"Merged: the worktree was removed".</summary>
    Removed,

    /// <summary>Merged, and the branch was not at the commit Saffron last pushed: everything kept.</summary>
    KeptBranchMoved,

    /// <summary>Merged, and the work tree had changes or untracked files: everything kept.</summary>
    KeptWorkTreeChanged,

    /// <summary>Closed without merging: the watch ended and everything is kept.</summary>
    KeptClosedUnmerged,

    /// <summary>14 days passed: the watch ended and everything is kept.</summary>
    KeptWatchExpired,

    /// <summary>Merged, and git could not remove the worktree: everything left as git left it.</summary>
    KeptRemovalFailed,

    /// <summary>Merged, and a hook in git's configuration is set in, or reaches into, the project's folder or the worktree: everything kept (issue #48).</summary>
    KeptHooksReachTree,

    /// <summary>"Saffron couldn't check the pull request": <see cref="MergeWatchLine.Problem"/> says why. It tries again next time.</summary>
    CouldNotCheck,

    /// <summary>Merged, and a filter of the user's git configuration is where an agent can change it, so the worktree was not checked for changes: everything kept.</summary>
    KeptFiltersReachTree,

    /// <summary>Merged, and the user's git settings file is in the project, so the worktree was not checked for changes: everything kept.</summary>
    KeptSettingsInProject,

    /// <summary>Merged, and a shell of the user's is open in the thread (feature 0045, AC-5a): not an end, Saffron looks again when the last one closes.</summary>
    WaitsForShell,

    /// <summary>Merged, and no shell is open, but a program works in the worktree, such as one that couldn't be ended with its tab (feature 0045, AC-5a): not an end, Saffron looks again each round.</summary>
    WaitsForProgram,

    /// <summary>Merged, and the worktree has commits its branch lacks, made on another branch or on none (feature 0057, AC-3): everything kept.</summary>
    KeptHeadElsewhere,
}

/// <param name="Problem">For <see cref="MergeWatchStatus.CouldNotCheck"/>: the code; else null.</param>
public sealed record MergeWatchLine(MergeWatchStatus Status, string? Problem = null)
{
    public static MergeWatchLine Off { get; } = new(MergeWatchStatus.Off);
}

/// <summary>What opening came to.</summary>
public abstract record PullRequestResult;

/// <summary>The pull request is the thread's: opened now, or found already open with that head (<see cref="PullRequestView.AlreadyOpen"/>).</summary>
public sealed record PullRequestOpened(PullRequestView PullRequest) : PullRequestResult;

/// <summary>Nothing was opened.</summary>
/// <param name="Unavailable">For <see cref="PullRequestRefusal.Unavailable"/>: why there is no PR switch.</param>
public sealed record PullRequestRefused(PullRequestRefusal Reason, PullRequestUnavailable Unavailable = PullRequestUnavailable.None) : PullRequestResult
{
    /// <summary>The panel asks for a token to be pasted (AC-3): there is none, or the host refused the one it had.</summary>
    public bool NeedsToken => Reason is PullRequestRefusal.NoToken or PullRequestRefusal.TokenRefused or PullRequestRefusal.NoAccess;
}

/// <summary>Why nothing was opened (AC-5, AC-8; DQ-252 gives each its sentence).</summary>
public enum PullRequestRefusal
{
    /// <summary>The PR switch is not offered: see <see cref="PullRequestRefused.Unavailable"/>.</summary>
    Unavailable,

    /// <summary>The branch is not at the pushed commit, or has commits to push.</summary>
    NotPushed,

    /// <summary>No token: no helper had one and none is saved.</summary>
    NoToken,

    /// <summary>The host refused the token (401): the saved one if there is one.</summary>
    TokenRefused,

    /// <summary>The token cannot see or change the repository (403 or 404).</summary>
    NoAccess,

    /// <summary>The repository was renamed or moved: the user updates their remote.</summary>
    RepositoryMoved,

    /// <summary>The branch is the repository's default branch.</summary>
    BaseIsHead,

    /// <summary>The branch has no commit the default branch lacks.</summary>
    NoCommitsBetween,

    /// <summary>The repository does not allow draft pull requests.</summary>
    DraftsUnavailable,

    /// <summary>The host refused the request for another reason.</summary>
    Invalid,

    RateLimited,

    Unreachable,

    TimedOut,

    ResponseTooLarge,

    UnexpectedResponse,

    /// <summary>A turn, a commit or a push of the thread is under way.</summary>
    ThreadWorking,

    Cancelled,

    /// <summary>The edited title or body holds a control or format character (a bidirectional mark among them).</summary>
    HiddenCharacters,

    TitleEmpty,

    /// <summary>The title is longer than <see cref="PullRequestText.MostTitleCharacters"/>.</summary>
    TitleTooLong,

    /// <summary>The body is longer than <see cref="PullRequestText.MostBodyCharacters"/>.</summary>
    BodyTooLong,

    /// <summary>The remote now leads to another repository than the panel named: nothing was sent.</summary>
    DestinationChanged,

    Failed,
}

/// <summary>What clicking the link came to.</summary>
public enum LinkOpening
{
    Opened,

    /// <summary>The thread has no pull request, or its address is not the host's own: nothing was opened.</summary>
    NoLink,

    /// <summary>The platform could not open it.</summary>
    Failed,
}

/// <summary>Whether a pasted token is saved for the host (AC-3).</summary>
public enum HostTokenState
{
    None,

    Saved,

    /// <summary>The keychain could not be asked (it is locked or unavailable).</summary>
    Unknown,

    /// <summary>The thread has no host Saffron opens pull requests on.</summary>
    NoHost,
}

/// <summary>What Save or Remove in the token dialog came to (AC-3; DQ-253 gives each its sentence).</summary>
public enum TokenSaveResult
{
    Saved,

    Removed,

    /// <summary>Not 1 to 255 printable ASCII characters with no spaces: nothing was sent.</summary>
    BadShape,

    /// <summary>The host refused it (401): not saved.</summary>
    Refused,

    /// <summary>The token cannot see the repository (403 or 404): not saved.</summary>
    NoAccess,

    /// <summary>The host could not be asked (unreachable, rate limited, timed out): not saved.</summary>
    NotChecked,

    /// <summary>The keychain cannot store it, or the user cancelled its unlock: nothing was kept anywhere.</summary>
    KeychainUnavailable,

    /// <summary>The thread has no host Saffron opens pull requests on.</summary>
    NoHost,
}
