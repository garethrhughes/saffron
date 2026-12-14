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
public sealed record CommitPlace(string WorkTree, string GitDirectory, string CommonDirectory, string? Branch);

/// <summary>What Saffron's commit came to (feature 0020, AC-6).</summary>
public abstract record GitCommitOutcome;

/// <param name="Commit">The new commit's id.</param>
/// <param name="Branch">The branch it was made on, without <c>refs/heads/</c>.</param>
public sealed record GitCommitMade(string Commit, string Branch) : GitCommitOutcome;

/// <summary>Nothing was committed and the index is as it was.</summary>
/// <param name="Code">One of <see cref="CommitCodes"/>.</param>
/// <param name="Reason">
/// Git's own reason (or a hook's), one line, at most <see cref="CommitCodes.MostReasonCharacters"/> characters, for the
/// panel to show. Null when git gave none. Never logged and never written to an event: it can name paths and a hook can
/// print anything.
/// </param>
public sealed record GitCommitRefused(string Code, string? Reason) : GitCommitOutcome;

/// <summary>Why a commit was refused (feature 0020, AC-6). A fixed code: for the log, the event log and the panel's sentence.</summary>
public static class CommitCodes
{
    /// <summary>Git is missing, was refused, or changed since it was pinned.</summary>
    public const string GitUnavailable = "git_unavailable";

    /// <summary>The repository's configuration is one Saffron's git refuses (an include, <c>core.worktree</c>), or the worktree's link was rewritten.</summary>
    public const string RepositoryUnsupported = "repository_unsupported";

    /// <summary><c>core.hooksPath</c> names a folder inside the work tree and something there differs from the branch: an agent could have written it.</summary>
    public const string HooksChanged = "hooks_changed";

    /// <summary>A detached <c>HEAD</c>, or a worktree whose checked-out branch is not the thread's.</summary>
    public const string NotOnBranch = "not_on_branch";

    /// <summary>The branch has no commit yet.</summary>
    public const string NoCommits = "no_commits";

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
