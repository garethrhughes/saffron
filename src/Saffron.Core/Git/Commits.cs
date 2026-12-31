using Saffron.Contracts.Commits;

namespace Saffron.Core.Git;

/// <summary>
/// Where Saffron makes a thread's commit (feature 0020, section 3; ADR 0063, point 2): the thread's own work tree and git
/// folder, in the user's repository. Every path is absolute.
/// </summary>
/// <param name="WorkTree">The worktree's root, or a checkout's repository root.</param>
/// <param name="GitDirectory">The thread's own git folder: a linked worktree's administrative folder, or the checkout's <c>.git</c>.</param>
/// <param name="CommonDirectory">The repository's common git folder.</param>
/// <param name="Branch">
/// The thread's branch, without <c>refs/heads/</c>, for a worktree: the commit is refused when another is checked out. Null
/// for My checkout: whichever branch the user has checked out, never a detached <c>HEAD</c>.
/// </param>
public sealed record CommitPlace(string WorkTree, string GitDirectory, string CommonDirectory, string? Branch)
{
    /// <summary>
    /// The project's own top folder when this is a thread's worktree of it: another thread can write there. Git cannot always name it (a
    /// repository whose git folder is kept elsewhere), so the caller says. Null: not known, or this place itself.
    /// </summary>
    public string? Checkout { get; init; }
}

/// <summary>How the user's commit is made (ADR 0063, point 9; risk R-073).</summary>
/// <param name="RunHooks">The user's answer for the project: their git hooks run. False: none runs, a post-commit included.</param>
/// <param name="HooksBaseline">
/// <see cref="HooksFacts.Fingerprint"/> as it was when the thread started; with <paramref name="RunHooks"/>, a hooks folder inside
/// the work tree runs only while it is as it was then. Null when not recorded: such a folder's hooks do not run.
/// </param>
public sealed record CommitOptions(bool RunHooks, string? HooksBaseline = null)
{
    /// <summary>
    /// Those of the paths that go (feature 0057, AC-1): the commit is refused with <see cref="CommitCodes.TreeChanged"/>, nothing staged, when a file is at one of them after all, as what is
    /// in it was never shown.
    /// </summary>
    public IReadOnlyList<ReadOnlyMemory<byte>> Deleted { get; init; } = [];

    /// <summary>
    /// Asked once the paths are staged, before git commits: false when the folder no longer makes the tree the user looked at
    /// (it changed while it was staged). The commit is then refused with <see cref="CommitCodes.TreeChanged"/> and unstaged.
    /// </summary>
    public Func<CancellationToken, Task<bool>>? StillTheTree { get; init; }

    /// <summary>
    /// The user's press on "Commit without hooks" or "Push without hooks", for this one call (ADR 0075, amendment 8): with <c>RunHooks</c>, hooks that
    /// changed since the thread started are left out, every one of them, in place of the refusal. Refused with <see cref="CommitCodes.HooksNotChanged"/>
    /// when they did not change. Everything else is checked as without it.
    /// </summary>
    public bool WithoutChangedHooks { get; init; }
}

/// <summary>A place's commit and push hooks (ADR 0063, point 9; ADR 0075, point 6: one answer covers both).</summary>
/// <param name="WillRun">
/// An executable <c>pre-commit</c>, <c>prepare-commit-msg</c>, <c>commit-msg</c>, <c>post-commit</c>, <c>reference-transaction</c>,
/// <c>post-index-change</c> or <c>pre-push</c> is in the effective hooks folder: committing or pushing with hooks would run it,
/// outside Saffron's sandbox. The hooks question is asked when this is true.
/// </param>
/// <param name="Fingerprint">
/// <see cref="Outside"/> when an agent can write neither the hooks folder nor a file a hook in it links to; otherwise a digest of everything in it (names, kinds,
/// modes, contents, link targets). Null when it could not be read.
/// </param>
/// <param name="WholeTree"><c>core.hooksPath</c> names the top of the work tree, the checkout or another worktree: every file of it is a hook. Commits are refused.</param>
/// <param name="InsideTree">The hooks folder's path relative to the work tree, with <c>/</c>, when it is inside it; else null.</param>
public sealed record HooksFacts(bool WillRun, string? Fingerprint, bool WholeTree = false, string? InsideTree = null)
{
    /// <summary>The fingerprint of hooks an agent cannot write.</summary>
    public const string Outside = "outside";

    /// <summary>Nothing known: hooks are taken to run, and nothing matches a baseline.</summary>
    public static HooksFacts Unknown { get; } = new(WillRun: true, Fingerprint: null) { PrePushWillRun = true };

    /// <summary>
    /// An executable <c>pre-push</c> is in the effective hooks folder: a push with hooks would run it, outside Saffron's sandbox
    /// (feature 0035, AC-8: the panel's "a pre-push hook will run" line). Always counted in <see cref="WillRun"/> too.
    /// </summary>
    public bool PrePushWillRun { get; init; }
}

/// <summary>What Saffron's commit came to (feature 0020, AC-6).</summary>
public abstract record GitCommitOutcome;

/// <param name="Commit">The new commit's id.</param>
/// <param name="Branch">The branch it was made on, without <c>refs/heads/</c>.</param>
public sealed record GitCommitMade(string Commit, string Branch) : GitCommitOutcome
{
    /// <summary>The user's hooks were allowed to run.</summary>
    public bool HooksRan { get; init; }

    /// <summary>The commit's tree is not the tree staged for it: a hook changed or staged files (risk R-073).</summary>
    public bool ChangedByHooks { get; init; }

    /// <summary>The tree the commit holds, as git made it (hooks' changes included). Null when it could not be read.</summary>
    public string? Tree { get; init; }
}

/// <summary>Nothing was committed and the index is as it was.</summary>
/// <param name="Code">One of <see cref="CommitCodes"/>.</param>
/// <param name="Reason">
/// Git's own reason (or a hook's), one line, at most <see cref="CommitCodes.MostReasonCharacters"/> characters, for the
/// panel to show. Null when git gave none. Never logged and never written to an event: it can name paths and a hook can
/// print anything.
/// </param>
public sealed record GitCommitRefused(string Code, string? Reason) : GitCommitOutcome
{
    /// <inheritdoc cref="PushDestinationUnavailable.Setting"/>
    public string? Setting { get; init; }

    /// <inheritdoc cref="PushDestinationUnavailable.Cause"/>
    public ProgramCause Cause { get; init; }

    /// <summary>
    /// For <see cref="CommitCodes.HooksChanged"/>: every hook can be left out, so the user can be offered that (ADR 0075, amendment 8). False with a
    /// hook in the configuration, which git offers no way to skip.
    /// </summary>
    public bool CanLeaveHooksOut { get; init; }
}

/// <summary>Why a commit was refused (feature 0020, AC-6). A fixed code: for the log, the event log and the panel's sentence.</summary>
public static class CommitCodes
{
    /// <summary>Git is missing, was refused, or changed since it was pinned.</summary>
    public const string GitUnavailable = "git_unavailable";

    /// <summary>
    /// The repository's configuration is one Saffron's git refuses (an include, <c>core.worktree</c>), or the worktree's link was rewritten.
    /// </summary>
    public const string RepositoryUnsupported = "repository_unsupported";

    /// <summary>As <see cref="PushUnavailableCodes.ConfigurationInTree"/>.</summary>
    public const string ConfigurationInTree = "configuration_in_tree";

    /// <summary>As <see cref="PushUnavailableCodes.ProgramInTree"/>.</summary>
    public const string ProgramInTree = "program_in_tree";

    /// <summary>
    /// A program git or a filter runs was not found, and folders of the user's PATH had been left out: relative ones and those an agent can
    /// write, where a planted program would be found first.
    /// </summary>
    public const string ProgramLeftOut = "program_left_out";

    /// <summary><c>core.hooksPath</c> names a folder inside the work tree and something there differs from when the thread started: an agent could have written it.</summary>
    public const string HooksChanged = "hooks_changed";

    /// <summary>Asked to leave changed hooks out (<see cref="CommitOptions.WithoutChangedHooks"/>), and they are as they were: nothing is left out unasked.</summary>
    public const string HooksNotChanged = "hooks_not_changed";

    /// <summary>A detached <c>HEAD</c>, or a worktree whose checked-out branch is not the thread's.</summary>
    public const string NotOnBranch = "not_on_branch";

    /// <summary>The branch has no commit yet.</summary>
    public const string NoCommits = "no_commits";

    /// <summary>The folder changed while the paths were staged: the commit would not be the tree the user looked at.</summary>
    public const string TreeChanged = "tree_changed";

    /// <summary>Something is already staged in the index: committing would take it too.</summary>
    public const string AlreadyStaged = "already_staged";

    /// <summary>Another git holds the index (<c>index.lock</c>).</summary>
    public const string IndexLocked = "index_locked";

    /// <summary>The listed files are as the branch has them.</summary>
    public const string NothingToCommit = "nothing_to_commit";

    /// <summary>Git has no <c>user.name</c> or <c>user.email</c> to commit with.</summary>
    public const string NoIdentity = "no_identity";

    /// <summary>The index has unmerged entries.</summary>
    public const string Conflict = "conflict";

    /// <summary>The user's configuration asks for a signature and signing failed.</summary>
    public const string SigningFailed = "signing_failed";

    /// <summary>Git refused for another reason, a hook refusing among them; <see cref="GitCommitRefused.Reason"/> says which.</summary>
    public const string CommitFailed = "commit_failed";

    public const string TimedOut = "timed_out";

    /// <summary>What Saffron was given cannot be committed: no path, a path with a NUL, an empty message.</summary>
    public const string Invalid = "invalid";

    /// <summary>The longest reason handed back.</summary>
    public const int MostReasonCharacters = 300;
}
