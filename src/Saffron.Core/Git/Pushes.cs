using Saffron.Contracts.Commits;

namespace Saffron.Core.Git;

/// <summary>
/// Where a thread's branch would be pushed (feature 0035, AC-5; ADR 0075, point 2), read locally with no network. The remote is
/// named, never its URL. Every name here passed git's ref-name rules and starts with no <c>-</c>, so none can be read as an option.
/// </summary>
/// <param name="Remote">The remote's name (for example <c>origin</c>), as the user's configuration names it.</param>
/// <param name="Branch">The local branch pushed, without <c>refs/heads/</c>: the branch the place's <c>HEAD</c> names.</param>
/// <param name="DestinationBranch">The branch it goes to on the remote, without <c>refs/heads/</c>.</param>
/// <param name="UpstreamSet">
/// The branch already has this upstream (<c>branch.&lt;b&gt;.remote</c> and <c>branch.&lt;b&gt;.merge</c>). False: the first push
/// sets it (<c>--set-upstream</c>).
/// </param>
/// <param name="Commit">The commit the local branch is at: what a push sends.</param>
/// <param name="DestinationKnown">
/// Saffron's copy of the destination (<c>refs/remotes/&lt;remote&gt;/&lt;destination&gt;</c>) exists. False: the remote branch is not
/// known to exist yet, as on a first push.
/// </param>
/// <param name="CommitsAhead">
/// Commits on the branch that the remote's copy does not have, as last fetched; null when <paramref name="DestinationKnown"/> is false.
/// </param>
public sealed record PushDestination(string Remote, string Branch, string DestinationBranch, bool UpstreamSet, string Commit, bool DestinationKnown, int? CommitsAhead)
{
    /// <summary>
    /// The branch has no upstream at all (no <c>branch.&lt;b&gt;.remote</c>), so the push sets this destination as its upstream
    /// (<c>--set-upstream</c>). False when <paramref name="UpstreamSet"/> is true, and also when an upstream the rule passed over
    /// (one on the repository itself, <c>.</c>, or a URL) is there: the user's own upstream is never overwritten.
    /// </summary>
    public bool SetsUpstream { get; init; }

    /// <summary>
    /// The host of the effective push URL (<c>remote get-url --push --all</c>), lower case, with no user name, port, path or query;
    /// several joined with ", "; null when no push URL names a host (infosec over feature 0035, L-4). The URL itself is never kept.
    /// </summary>
    public string? Host { get; init; }

    /// <summary>A push URL is a folder on this computer: a local path or <c>file://</c>, outside the work tree.</summary>
    public bool LocalFolder { get; init; }

    /// <summary>
    /// The one effective push URL's scheme, host, port and path (feature 0036, AC-1; ADR 0076, point 2), for a host adapter to read the
    /// repository from. Held in memory only: never stored or logged. Null when there are several push URLs, or the one is a folder on
    /// this computer, a remote helper's (<c>ext::</c> among them), or not a plain address (no host, a query or a fragment).
    /// </summary>
    public PushAddress? Address { get; init; }

    /// <summary>The push goes to more than one URL (feature 0036, AC-1), on one host or several.</summary>
    public bool SeveralPushUrls { get; init; }

    /// <summary>The commit of the remote's copy of the destination branch, as last fetched; null when no copy is known.</summary>
    public string? KnownCommit { get; init; }

    /// <summary>Something to push, as far as Saffron can tell without the network: ahead of the remote's copy, or no copy known yet.</summary>
    public bool SomethingToPush => !DestinationKnown || CommitsAhead > 0;
}

/// <summary>
/// Where the one effective push URL points (feature 0036, AC-1; ADR 0076, point 2), with any user name and password dropped. Held in
/// memory only: never stored or logged, and <see cref="ToString"/> leaves the path out.
/// </summary>
/// <param name="Scheme">
/// The URL's scheme, lower case (<c>https</c>, <c>ssh</c>, …); <c>ssh</c> for git's scp-like form <c>[user@]host:path</c>.
/// </param>
/// <param name="Host">The host, lower case, as <see cref="PushDestination.Host"/> names it.</param>
/// <param name="Port">The port the URL names; null when it names none.</param>
/// <param name="Path">
/// The path on the host as written, without the one <c>/</c> that ends the authority of a URL with a scheme (so
/// <c>https://github.com/o/r.git</c> and <c>git@github.com:o/r.git</c> both give <c>o/r.git</c>). Percent-escapes are kept as written.
/// </param>
public sealed record PushAddress(string Scheme, string Host, int? Port, string Path)
{
    public override string ToString() => $"PushAddress {{ Scheme = {Scheme}, Host = {Host} }}";
}

/// <summary>What reading a place's push destination came to (feature 0035, AC-5).</summary>
public abstract record PushDestinationRead;

/// <summary>A destination was found.</summary>
public sealed record PushDestinationFound(PushDestination Destination) : PushDestinationRead;

/// <summary>Nothing can be pushed from this place.</summary>
/// <param name="Code">One of <see cref="PushUnavailableCodes"/>.</param>
public sealed record PushDestinationUnavailable(string Code) : PushDestinationRead
{
    /// <summary>
    /// For <c>program_in_tree</c>: the configuration key that names the program (<c>filter.x.clean</c>), never its value. Drawn with no hidden
    /// character and no user name or password of a URL in it; shown and logged.
    /// </summary>
    public string? Setting { get; init; }

    /// <summary>With <see cref="Setting"/>: why, for the way out the panel gives.</summary>
    public ProgramCause Cause { get; init; }
}

/// <summary>Why a place has no push destination (feature 0035, AC-5; DQ-244 gives each its sentence). Fixed codes, safe to log.</summary>
public static class PushUnavailableCodes
{
    /// <summary>The repository has no remote.</summary>
    public const string NoRemote = "no_remote";

    /// <summary>Several remotes, none of them <c>origin</c>, and the branch has no upstream: the user sets one.</summary>
    public const string SeveralRemotes = "several_remotes";

    /// <summary><c>HEAD</c> is detached, or names something that is not a branch (<c>refs/heads/…</c>).</summary>
    public const string Detached = "detached";

    /// <summary>A worktree thread's checked-out branch is not the thread's own.</summary>
    public const string NotOnBranch = "not_on_branch";

    /// <summary>The branch has no commit yet.</summary>
    public const string NoCommits = "no_commits";

    /// <summary>
    /// The branch's upstream is a branch of another name (for example <c>feature</c> tracking <c>origin/main</c>). Saffron never pushes to
    /// a branch of another name, as git's <c>push.default=simple</c> refuses to (decided on record, pending the owner).
    /// </summary>
    public const string UpstreamNameDiffers = "upstream_name_differs";

    /// <summary>The chosen remote's or branch's name breaks git's ref-name rules, or starts with <c>-</c>: never handed to git.</summary>
    public const string InvalidName = "invalid_name";

    /// <summary>Git is missing, was refused, or changed since it was pinned.</summary>
    public const string GitUnavailable = "git_unavailable";

    /// <summary>
    /// The repository's configuration is one Saffron's git refuses (an include, <c>core.worktree</c>), or the worktree's link was rewritten;
    /// or the push would run a program, read a configuration file or push to a folder inside the work tree (infosec over feature 0035, M-2).
    /// </summary>
    public const string RepositoryUnsupported = "repository_unsupported";

    /// <summary>
    /// The user's git configuration, or a file it includes, is inside the work tree, which an agent can write (issue #47): the project is
    /// the home folder, or the configuration includes one of its files.
    /// </summary>
    public const string ConfigurationInTree = "configuration_in_tree";

    /// <summary>
    /// A program the user's git configuration runs (a filter, a signing program, a credential helper) is where an agent can write, or loads
    /// its code from there, as <c>python -m</c> and <c>npx</c> do.
    /// </summary>
    public const string ProgramInTree = "program_in_tree";

    /// <summary>A local git read (the configuration, the branch, a ref) ran past Saffron's command limit and was killed.</summary>
    public const string TimedOut = "timed_out";

    /// <summary>Git could not be read for another reason.</summary>
    public const string Failed = "failed";
}

/// <summary>How the user's push is made (ADR 0075, point 6; one hooks answer for commits and pushes).</summary>
/// <param name="RunHooks">
/// The user's answer for the project: their <c>pre-push</c> (and <c>reference-transaction</c>) hooks run. False:
/// <c>--no-verify</c> and Saffron's own <c>core.hooksPath=/dev/null</c>, so none runs.
/// </param>
/// <param name="HooksBaseline">
/// <see cref="HooksFacts.Fingerprint"/> as it was when the thread started, as for the commit: with <paramref name="RunHooks"/>, a hooks
/// folder inside the work tree runs only while it is as it was then. Null when not recorded: such a folder's hooks do not run.
/// </param>
public sealed record PushOptions(bool RunHooks, string? HooksBaseline = null)
{
    /// <summary>
    /// The thread's base commit, or a My checkout thread's first snapshot: with <paramref name="RunHooks"/>, a <c>.lfsconfig</c> that chooses
    /// where large files go must be as it was then. Null when not known: one that chooses refuses the push.
    /// </summary>
    public ConfigBaseline? LfsBaseline { get; init; }

    /// <inheritdoc cref="CommitOptions.WithoutChangedHooks"/>
    public bool WithoutChangedHooks { get; init; }
}

/// <summary>A commit to read a file of the project from, and the git folder that holds it: the repository's or a thread's snapshot store.</summary>
public sealed record ConfigBaseline(string GitDirectory, string Commit);

/// <summary>What Saffron's push came to (feature 0035, AC-6).</summary>
public abstract record GitPushOutcome;

/// <summary>How git reported the destination's update.</summary>
public enum PushedAs
{
    /// <summary>The remote branch was made (<c>*</c>).</summary>
    Created,

    /// <summary>The remote branch moved forward (<c> </c>).</summary>
    FastForwarded,

    /// <summary>The remote branch already had the commit (<c>=</c>): nothing was sent.</summary>
    UpToDate,
}

/// <summary>
/// The push succeeded: git's porcelain line shows the destination made, moved forward or already there. That holds even when git
/// then exits non-zero (for example a later local step failed): the remote has the commit, so it is reported pushed.
/// </summary>
/// <param name="HooksRan">The user's hooks were allowed to run and an executable <c>pre-push</c> hook was there.</param>
/// <param name="SetUpstream">The push set the branch's upstream (it had none).</param>
public sealed record GitPushed(string Remote, string Branch, string DestinationBranch, string Commit, PushedAs As, bool HooksRan, bool SetUpstream) : GitPushOutcome;

/// <summary>Nothing was pushed, or the remote refused it.</summary>
/// <param name="Code">One of <see cref="PushCodes"/>.</param>
/// <param name="Reason">
/// Git's (or the remote's) reason, one line, with any URL's user name and password removed, at most
/// <see cref="PushCodes.MostReasonCharacters"/> characters, for the panel to show. Null when git gave none. Never logged and never
/// written to an event: it can name paths and URLs, and a hook can print anything.
/// </param>
public sealed record GitPushRefused(string Code, string? Reason) : GitPushOutcome
{
    /// <summary>For <see cref="PushCodes.LfsAddressChanged"/>: the host alone; null when it has none to name. Never logged.</summary>
    public string? LfsHost { get; init; }

    /// <inheritdoc cref="GitCommitRefused.CanLeaveHooksOut"/>
    public bool CanLeaveHooksOut { get; init; }

    /// <inheritdoc cref="PushDestinationUnavailable.Setting"/>
    public string? Setting { get; init; }

    /// <inheritdoc cref="PushDestinationUnavailable.Cause"/>
    public ProgramCause Cause { get; init; }
}

/// <summary>Why a push failed (feature 0035, AC-6). A fixed code: for the log, the event log and the panel's sentence (DQ-246).</summary>
public static class PushCodes
{
    /// <summary>The remote has commits the branch does not (non-fast-forward, or fetch first). Saffron never forces.</summary>
    public const string RejectedNonFastForward = "rejected_non_fast_forward";

    /// <summary>The remote refused the update: a hook there (pre-receive, update) or a protected branch.</summary>
    public const string RejectedRemote = "rejected_remote";

    /// <summary>The remote or the user's SSH or credential helper refused the user's credentials, or needed a terminal to ask.</summary>
    public const string AuthFailed = "auth_failed";

    /// <summary>The remote could not be reached: no such host or path, no connection.</summary>
    public const string Unreachable = "unreachable";

    /// <summary>The push ran past <c>GitOptions.PushTimeout</c> and was killed.</summary>
    public const string TimedOut = "timed_out";

    /// <summary>The user cancelled; git was killed.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The destination is no longer the place's (another branch checked out, the names changed), or it was never valid.</summary>
    public const string NoDestination = "no_destination";

    /// <summary>The branch is no longer at <see cref="PushDestination.Commit"/>: what would be sent is not what the panel named.</summary>
    public const string BranchMoved = "branch_moved";

    /// <summary>The push would go somewhere else than the destination handed in: another host, repository or number of push URLs (issue #47).</summary>
    public const string DestinationChanged = "destination_changed";

    /// <summary>
    /// With hooks set to run, the project's <c>.lfsconfig</c> chooses where git-lfs sends large files and is not as it was at the thread's
    /// base, or reads another file, or cannot be read: git was not run.
    /// </summary>
    public const string LfsAddressChanged = "lfs_address_changed";

    /// <summary>As <see cref="PushUnavailableCodes.ConfigurationInTree"/>.</summary>
    public const string ConfigurationInTree = "configuration_in_tree";

    /// <summary>As <see cref="PushUnavailableCodes.ProgramInTree"/>.</summary>
    public const string ProgramInTree = "program_in_tree";

    /// <summary>As <see cref="CommitCodes.ProgramLeftOut"/>.</summary>
    public const string ProgramLeftOut = "program_left_out";

    /// <summary>A hooks folder inside the work tree differs from the thread's start, with hooks set to run (as <see cref="CommitCodes.HooksChanged"/>).</summary>
    public const string HooksChanged = "hooks_changed";

    /// <summary>As <see cref="CommitCodes.HooksNotChanged"/>.</summary>
    public const string HooksNotChanged = "hooks_not_changed";

    /// <summary>Git is missing, was refused, or changed since it was pinned; or the program that starts it in a session of its own (<c>/usr/bin/setsid</c>) is missing.</summary>
    public const string GitUnavailable = "git_unavailable";

    /// <summary>The repository's configuration is one Saffron's git refuses, or the worktree's link was rewritten.</summary>
    public const string RepositoryUnsupported = "repository_unsupported";

    /// <summary>Git failed for another reason (a pre-push hook refusing among them); <see cref="GitPushRefused.Reason"/> says which.</summary>
    public const string Failed = "failed";

    /// <summary>The longest reason handed back.</summary>
    public const int MostReasonCharacters = 300;
}
