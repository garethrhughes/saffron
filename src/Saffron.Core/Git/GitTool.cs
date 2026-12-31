using Saffron.Contracts.Workspace;

namespace Saffron.Core.Git;

/// <summary>
/// Whether Saffron's git can be run (feature 0004, section 3.1). Unconfirmed: older than 2.35.2, or a version Saffron cannot
/// read, and not run until the user says "Use this git anyway" for this very binary (R-051, owner's answer of 2026-12-03).
/// </summary>
public enum GitStatus { Found, Missing, Refused, Changed, Unconfirmed }

/// <param name="Version">What <c>git --version</c> printed, when it got that far.</param>
/// <param name="Code">A short machine code for the log and the Providers card's Git line; null when found.</param>
/// <param name="FoundPath">Where git was found on PATH, for the card's path line (DQ-53); null when nothing was found. Never logged.</param>
/// <param name="Sha256">For <see cref="GitStatus.Unconfirmed"/>: the binary's digest, which the user's say-so is remembered with. Never logged.</param>
/// <param name="ChosenAnyway">Found, and older or unreadable: it runs because the user chose it.</param>
public sealed record GitAvailability(GitStatus Status, string? Version, string? Code, string? FoundPath = null, string? Sha256 = null, bool ChosenAnyway = false)
{
    /// <summary>The first git that knows <c>GIT_CONFIG_GLOBAL</c>, by its release notes.</summary>
    private static readonly Version FirstToPin = new(2, 32);

    /// <summary>
    /// Whether it can be told to read no user's settings (feature 0055, AC-8). False when that can't be told. Whether it is the git a sandboxed command finds is
    /// <see cref="Permissions.SystemPrograms.Holds"/>'s to say.
    /// </summary>
    internal bool PinsUserSettings => Status == GitStatus.Found && System.Version.TryParse(Version, out Version? version) && version >= FirstToPin;

    public static GitAvailability NotResolved { get; } = new(GitStatus.Missing, null, "git_not_resolved");
}

/// <summary>The refusal codes the Providers card's Git row words on its own (delta 2026-12-07); the rest say Not safe to run.</summary>
public static class GitRefusalCodes
{
    /// <summary>The file git resolves to is not a native executable.</summary>
    public const string Script = "refused_script";

    /// <summary>Git did not answer <c>--version</c>.</summary>
    public const string NoVersion = "refused_no_version";
}

/// <summary>
/// The user's "Use this git anyway" for one git binary (R-051): where it was found, the version it reported (null when it
/// could not be read) and its content's SHA-256. A git that differs in any of the three asks again.
/// </summary>
public sealed record GitConsent(string FoundPath, string? Version, string Sha256);

/// <summary>A folder Saffron can make worktrees of (feature 0004, section 3.4). Every path is absolute.</summary>
/// <param name="RelativeFolder">The opened folder under the top level, '/'-separated, empty at the top (D-14).</param>
/// <param name="CurrentBranch">The branch checked out in the main checkout; null when detached.</param>
/// <param name="HooksInsideTree">core.hooksPath when it names a folder inside the work tree, relative; else null (section 5.4).</param>
public sealed record RepositoryFacts(
    string TopLevel, string GitDirectory, string CommonDirectory, string RelativeFolder,
    string? CurrentBranch, string? HooksInsideTree);

/// <summary>What probing a folder found: a usable repository, or why New worktree is not offered.</summary>
public abstract record ProbeResult;

public sealed record Repository(RepositoryFacts Facts) : ProbeResult;

/// <param name="Code">A short machine code for the log (1066), such as <c>dubious_ownership</c> or <c>bare</c>.</param>
public sealed record NotUsable(WorktreeUnavailable Reason, string Code) : ProbeResult;

/// <summary>A worktree Saffron made for a thread, as recorded with it (feature 0004, section 4.1).</summary>
/// <param name="BranchTip">The branch's commit when the user chose Remove (review E): the branch is deleted only while it is still there. Null: not known.</param>
public sealed record WorktreeRecord(string ThreadId, string CommonDirectory, string Path, string Branch, string BaseCommit, string? BranchTip = null)
{
    /// <summary>The project's top folder, as <see cref="CommitPlace.Checkout"/>.</summary>
    public string? Checkout { get; init; }
}

/// <summary>Fixed codes of the worktree calls that the engine answers in its own way.</summary>
public static class WorktreeCodes
{
    /// <summary>
    /// A hook in git's configuration (<c>hook.&lt;name&gt;.command</c>) reaches into the project's checkout or the worktree, which an
    /// agent can write (issue #48), or is set by a file there or by the repository's own configuration (ADR 0075, amendment 7): making or
    /// removing the worktree could run it, so nothing was done.
    /// </summary>
    public const string HooksReachTree = "hooks_reach_tree";

    /// <summary>
    /// A filter of the user's configuration that the command would run over the worktree's files is where an agent can write, takes its code
    /// from there, or is named by a file there: git was not run.
    /// </summary>
    public const string FiltersReachTree = "filters_reach_tree";

    /// <summary>
    /// A file the user's or the system's git configuration is read from, or one it includes, now or not, is in one of the project's folders,
    /// where an agent could change it as git runs (owner, 2026-12-23): no worktree is made there, and none is looked at or removed with git.
    /// </summary>
    public const string SettingsInProject = "settings_in_project";

    /// <summary>As <see cref="CommitCodes.ProgramLeftOut"/>.</summary>
    public const string ProgramLeftOut = CommitCodes.ProgramLeftOut;

    /// <summary>
    /// The worktree's <c>HEAD</c> is not on its branch and has commits the branch lacks, or that couldn't be told (feature 0057, AC-3): a removal after a merge, which looks at the
    /// branch alone, keeps everything.
    /// </summary>
    public const string HeadElsewhere = "head_elsewhere";
}

/// <summary>What the delete prompt needs to know about a worktree (feature 0004, section 4.5).</summary>
/// <param name="ChangesChecked">
/// False when git was not run in the worktree because its <c>.git</c> link is not the one git made (review F3), or the
/// repository's configuration is refused: whether it has changes is not known.
/// </param>
/// <param name="RemovalRefused">Saffron would not remove it now: <see cref="WorktreeCodes.HooksReachTree"/>.</param>
public sealed record WorktreeFacts(bool Present, int UncommittedChanges, int CommitsAhead, bool RepositoryReachable, bool ChangesChecked = true, bool RemovalRefused = false)
{
    /// <summary><see cref="ChangesChecked"/> is false for <see cref="WorktreeCodes.FiltersReachTree"/>.</summary>
    public bool FiltersReachTree { get; init; }

    /// <summary><see cref="WorktreeCodes.SettingsInProject"/>: the changes were not checked, and a removal deletes the folder without git and leaves the branch.</summary>
    public bool SettingsInProject { get; init; }

    /// <summary>Commits at a detached <c>HEAD</c> that no branch, tag or remote-tracking branch has (feature 0057, AC-3): they are lost with the worktree.</summary>
    public int CommitsOnNoBranch { get; init; }

    /// <summary>The branch's commits couldn't be counted: <see cref="CommitsAhead"/> is not known (feature 0057, AC-3).</summary>
    public bool CommitsAheadUnknown { get; init; }

    /// <summary>With <see cref="RemovalRefused"/>, the hook's setting, as <see cref="GitOperationException.Setting"/>.</summary>
    public string? RefusedSetting { get; init; }
}

/// <summary>What removing a worktree did (feature 0004, section 4.5).</summary>
/// <param name="Code">Null when everything asked for was done; otherwise a fixed code for the log (1064).</param>
public sealed record GitOutcome(bool WorktreeRemoved, bool BranchDeleted, string? Code);

/// <summary>
/// Saffron's own git, pinned and run with a fixed environment (feature 0004, section 3). Implemented in
/// <c>Saffron.Git</c>, the only place git arguments appear (D-6). Git's standard error is never carried: a failure is a
/// fixed code.
/// </summary>
public interface IGitTool
{
    /// <summary>The last resolution's answer; <see cref="GitAvailability.NotResolved"/> before the first.</summary>
    GitAvailability Availability { get; }

    /// <summary>
    /// Finds and pins git (at every app start, and on Check again). <paramref name="consent"/> is the user's say-so for an older
    /// or unreadable git; it counts only for the binary it names.
    /// </summary>
    Task<GitAvailability> ResolveAsync(GitConsent? consent, CancellationToken cancellationToken);

    Task<ProbeResult> ProbeAsync(string folder, CancellationToken cancellationToken);

    /// <summary>Local branches, then remote-tracking ones, newest commit first, at most 200 (O-6).</summary>
    Task<IReadOnlyList<BaseBranch>> ListBasesAsync(RepositoryFacts repository, CancellationToken cancellationToken);

    /// <summary>Makes a locked worktree at <paramref name="path"/> on a new <paramref name="branch"/> from the commit <paramref name="baseRef"/> names.</summary>
    /// <exception cref="GitOperationException">With a fixed code: <c>base_gone</c>, <c>branch_exists</c>, <c>path_exists</c>, <c>timed_out</c>, <c>git_failed</c>, <c>git_changed</c>, one of <see cref="WorktreeCodes"/>.</exception>
    Task<WorktreeRecord> AddWorktreeAsync(RepositoryFacts repository, string threadId, string path, string branch, string baseRef, CancellationToken cancellationToken);

    Task<WorktreeFacts> InspectAsync(WorktreeRecord worktree, CancellationToken cancellationToken);

    /// <summary>
    /// Makes <paramref name="folder"/> (Saffron's own, already holding the preflight canary's files) a repository with one
    /// commit of everything in it, and returns its facts (feature 0004, sections 3.3 and 7.1). The only commit Saffron makes
    /// in 2c, never in a user's repository. Departure X2c-A3: the canary repository helper is this member, so the adapter
    /// reaches it through Core.
    /// </summary>
    /// <exception cref="GitOperationException">With a fixed code when any step fails.</exception>
    Task<RepositoryFacts> MakeCanaryRepositoryAsync(string folder, CancellationToken cancellationToken);

    /// <summary>
    /// Unlocks the worktree and leaves it and its branch: what Keep does when a thread is deleted (section 4.5). Departure
    /// X2c-A1: step 0's interface had no way to unlock without removing.
    /// </summary>
    Task<GitOutcome> UnlockAsync(WorktreeRecord worktree, CancellationToken cancellationToken);

    /// <summary>The worktree's branch's commit, read through the common dir; null when it cannot be read (review E).</summary>
    Task<string?> BranchTipAsync(WorktreeRecord worktree, CancellationToken cancellationToken);

    /// <summary>
    /// Unlocks and removes the worktree; deletes the branch when asked. Never prunes other worktrees. With
    /// <see cref="WorktreeCodes.HooksReachTree"/> nothing was touched: the worktree, its lock and its branch are as they were.
    /// With <see cref="WorktreeCodes.SettingsInProject"/> the folder is deleted without git, and the branch stays.
    /// </summary>
    Task<GitOutcome> RemoveAsync(WorktreeRecord worktree, bool deleteBranch, CancellationToken cancellationToken);

    /// <summary>
    /// The removal after a pull request's merge (feature 0036, AC-12; infosec M-1): never forced and never a direct deletion. Git removes
    /// the worktree only if it finds it clean itself (ignored files go with it); a worktree with changes, untracked files or a submodule,
    /// a configuration Saffron refuses, a rewritten link, a repository that cannot be reached or a <c>HEAD</c> with commits its branch lacks
    /// (<see cref="WorktreeCodes.HeadElsewhere"/>) keeps everything, its lock put back. Once
    /// removed, the branch is deleted only at <see cref="WorktreeRecord.BranchTip"/>.
    /// </summary>
    Task<GitOutcome> RemoveCleanAsync(WorktreeRecord worktree, CancellationToken cancellationToken);

    /// <summary>
    /// Brings the thread's private index up to the working folder and writes its tree into the thread's store, making the
    /// store first when it is not there (feature 0005, section 3.4, steps 1 to 8). Writes no commit and no ref, and nothing
    /// in the user's repository or work tree. One thread's calls never overlap: the engine holds the thread's gate.
    /// </summary>
    /// <exception cref="GitOperationException">With one of <see cref="SnapshotCodes"/>.</exception>
    Task<TreeCapture> CaptureTreeAsync(SnapshotPlace place, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the snapshot commit of <paramref name="tree"/> and its ref <c>refs/saffron/threads/&lt;thread&gt;/&lt;number&gt;</c>
    /// in the thread's store, and returns the commit's id (section 3.4, steps 9 and 10). The same tree, parent, number,
    /// kind and time give the same id.
    /// </summary>
    /// <param name="kind">One of <see cref="SnapshotKinds"/>.</param>
    /// <param name="parent">The thread's previous snapshot commit; null for the first.</param>
    /// <exception cref="GitOperationException">With one of <see cref="SnapshotCodes"/>; <see cref="SnapshotCodes.RefExists"/> when the ref is already there.</exception>
    Task<string> WriteSnapshotAsync(SnapshotPlace place, int number, string kind, string tree, string? parent, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>Deletes every snapshot ref of the thread whose number is not in <paramref name="keep"/>, and returns how many went (section 6.3).</summary>
    /// <exception cref="GitOperationException">With one of <see cref="SnapshotCodes"/>.</exception>
    Task<int> PruneSnapshotRefsAsync(SnapshotPlace place, IReadOnlySet<int> keep, CancellationToken cancellationToken);

    /// <summary>The files that differ between two snapshot commits, within the place's scope; at most <paramref name="mostFiles"/> entries, and the count of all (section 8.1).</summary>
    /// <exception cref="GitOperationException">With one of <see cref="SnapshotCodes"/>.</exception>
    Task<ChangeList> ListChangesAsync(SnapshotPlace place, string fromCommit, string toCommit, int mostFiles, CancellationToken cancellationToken);

    /// <summary>
    /// Clones a public <c>https</c> repository into <paramref name="folder"/> (which must not exist), shallow, with no
    /// credential, no global or system config, no hook, no submodule and no link checked out, within
    /// <paramref name="limits"/>; returns the commit (feature 0012, section 3). Only an address <c>GitAddress.Check</c>
    /// accepts is cloned. On any failure the folder is removed.
    /// </summary>
    /// <exception cref="GitOperationException">With one of <see cref="CloneCodes"/>.</exception>
    Task<string> CloneAsync(string address, string folder, CloneLimits limits, CancellationToken cancellationToken);

    /// <summary>One listed file's patch between the same two commits, within <paramref name="limits"/> (sections 8.2 and 8.3).</summary>
    /// <exception cref="GitOperationException">With one of <see cref="SnapshotCodes"/>.</exception>
    Task<FilePatch> ReadPatchAsync(SnapshotPlace place, string fromCommit, string toCommit, ChangedEntry entry, DiffLimits limits, CancellationToken cancellationToken);

    /// <summary>
    /// Stages exactly <paramref name="paths"/> (bytes as git printed them, relative to the work tree's top) and commits them with
    /// <paramref name="message"/>, in the user's repository, with the user's identity and signing, and their hooks only as
    /// <paramref name="options"/> says (feature 0020, AC-6; ADR 0063, point 9). Refused when anything else is already staged, the
    /// index has unmerged entries, or <see cref="CommitOptions.StillTheTree"/> says the folder changed once staged. On any refusal
    /// nothing is committed and what this call staged is unstaged. Never throws for git's answer: only the caller's cancellation.
    /// </summary>
    Task<GitCommitOutcome> CommitAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, CommitOptions options, CancellationToken cancellationToken);

    /// <summary>
    /// The place's commit hooks (ADR 0063, point 9): whether one would run, and a fingerprint of a hooks folder inside the work
    /// tree, which an agent could write. Reads only; never runs a hook. Never throws for git's answer.
    /// </summary>
    Task<HooksFacts> ReadHooksAsync(CommitPlace place, CancellationToken cancellationToken);

    /// <summary>
    /// <paramref name="path"/> (relative to the work tree's top, '/'-separated, plain: no '.', '..' or empty part, no leading
    /// ':', backslash or NUL, or git is never run) as the place's <c>HEAD</c> holds it (feature 0026, rounds 3 and 4): what the
    /// last commit holds, never the working file, and whether that commit could be read. Reads only; never throws for git's
    /// answer. Contents are never logged.
    /// </summary>
    Task<CommittedFile> ReadCommittedFileAsync(SnapshotPlace place, string path, int mostBytes, CancellationToken cancellationToken);

    /// <summary>
    /// Every file name of <paramref name="repository"/>'s last commit in the folder that was opened (feature 0051, AC-2 and AC-3), each
    /// relative to that folder: one call that reads the commit's trees and never the index, in a partial clone with no fetch. At most
    /// <paramref name="mostBytes"/> within <paramref name="limit"/>; a list that was cut, late or failed gives no name. Names are never
    /// logged. Never throws for git's answer.
    /// </summary>
    Task<CommittedPaths> ListCommittedPathsAsync(RepositoryFacts repository, int mostBytes, TimeSpan limit, CancellationToken cancellationToken);

    /// <summary>
    /// Where the place's branch would be pushed (feature 0035, AC-5; ADR 0075, point 2), read locally with no network: the branch's
    /// upstream (<c>branch.&lt;b&gt;.remote</c> and <c>branch.&lt;b&gt;.merge</c>, when that remote is configured and the merge ref is a
    /// branch); otherwise the only remote; otherwise <c>origin</c>; each of these two to a branch of the same name. Otherwise
    /// unavailable, with a code from <see cref="PushUnavailableCodes"/>. A detached <c>HEAD</c> is unavailable. Reads only; never
    /// throws for git's answer.
    /// </summary>
    Task<PushDestinationRead> ReadPushDestinationAsync(CommitPlace place, CancellationToken cancellationToken);

    /// <summary>
    /// Pushes <see cref="PushDestination.Branch"/> to <see cref="PushDestination.DestinationBranch"/> on <see cref="PushDestination.Remote"/>
    /// (feature 0035, AC-6 and AC-7; ADR 0075, points 2, 3 and 6): <c>git push --porcelain</c> with an explicit
    /// <c>refs/heads/&lt;b&gt;:refs/heads/&lt;dest&gt;</c>, <c>--set-upstream</c> when <see cref="PushDestination.UpstreamSet"/> is false, and
    /// never forced in any form. This one call has the network and the user's own credentials, SSH agent and git configuration; it
    /// runs with no terminal and gives up after <c>GitOptions.PushTimeout</c>. Refused before git runs when the place's branch is no
    /// longer the destination's or has moved from <see cref="PushDestination.Commit"/>, or, with hooks to run, a hooks folder in the
    /// work tree changed. Cancelling kills git and answers <see cref="PushCodes.Cancelled"/>. Never throws for git's answer.
    /// </summary>
    Task<GitPushOutcome> PushAsync(CommitPlace place, PushDestination destination, PushOptions options, CancellationToken cancellationToken);

    /// <summary>
    /// Asks the user's git credential helper for an https credential (feature 0036, AC-2; ADR 0076, point 3): <c>git credential fill</c>
    /// in the place's repository, so it asks the helper the push uses. Its standard input is <c>protocol=https</c>, the host and the path,
    /// then a blank line, and is then closed. The one call besides the push that keeps the user's <c>credential.helper</c>; every
    /// <c>protocol.*.allow=never</c> pair and <c>GIT_NO_LAZY_FETCH</c> stay, so git itself transfers nothing. It runs in a session of its
    /// own with no terminal, <c>GIT_TERMINAL_PROMPT=0</c> and <c>GIT_ASKPASS</c> empty (so no askpass program answers in a helper's place),
    /// with the variables a helper needs to reach the user's keyring or show its own window, never <c>SSH_AUTH_SOCK</c>. Refused before git
    /// runs when the configuration it would use reaches into the work tree. Only <c>password</c> is taken, and only when the reply is for the
    /// host asked about, over https. Saffron never runs <c>approve</c> or <c>reject</c>: it never stores or erases the user's credentials. Never
    /// throws for git's answer or the caller's cancellation.
    /// </summary>
    /// <param name="quiet">
    /// A check the user did not start (the merge watch's timer): none of <c>DISPLAY</c>, <c>WAYLAND_DISPLAY</c>,
    /// <c>DBUS_SESSION_BUS_ADDRESS</c> or <c>XDG_RUNTIME_DIR</c>, so a helper can neither draw a window nor ask the keyring to unlock (whose
    /// prompter would), <c>GCM_INTERACTIVE=never</c>, and a shorter limit. A helper that needs the session then has no token, and the
    /// caller falls back to the saved one or says it could not check.
    /// </param>
    Task<CredentialFill> FillCredentialAsync(CommitPlace place, CredentialRequest request, bool quiet, CancellationToken cancellationToken);

    /// <summary>
    /// The whole message of the commit the place's branch is at (feature 0036, AC-5): what a pull request's title and body are drafted from
    /// when there is nothing to commit and the thread made no commit. Read locally, as UTF-8, with the trailing line ends removed. Null
    /// when it cannot be read. Never logged.
    /// </summary>
    Task<string?> ReadTipMessageAsync(CommitPlace place, CancellationToken cancellationToken);

    /// <summary>
    /// Every name the commits from <paramref name="fromCommit"/> to <paramref name="toCommit"/> change, a rename by both its names (feature 0036,
    /// AC-17): read locally, so the panel can warn when the commits waiting to be pushed touch GitHub Actions. Both must be object ids; from none, every name
    /// of <paramref name="toCommit"/>.
    /// Null when they are not, or the names cannot be read. Never logged.
    /// </summary>
    Task<IReadOnlyList<ReadOnlyMemory<byte>>?> ReadNamesChangedAsync(CommitPlace place, string? fromCommit, string toCommit, CancellationToken cancellationToken);

    /// <summary>
    /// The paths of those of <paramref name="changes"/> in which git itself finds nothing that a commit could take (feature 0057, AC-1), though a snapshot differs from <c>HEAD</c> there:
    /// git may keep a file in another form than the disk's (git-lfs, line ends); a snapshot leaves out a file that is ignored or large, and doesn't look into a submodule; and a file outside a
    /// sparse checkout isn't there. A file that is there and that git was told not to look at is never among them. No program of a filter is run: a file only that program could tell is
    /// left out. Empty when it can't be told, or the configuration is one Saffron refuses.
    /// </summary>
    /// <param name="changes">Each of one path: a rename is asked about as the two files it is.</param>
    Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListSameAsHeadAsync(CommitPlace place, IReadOnlyList<ChangedEntry> changes, CancellationToken cancellationToken);

    /// <summary>
    /// The paths of those of <paramref name="changes"/> whose file is there while the thread's private index doesn't hold it as it is (feature 0057, AC-1): the snapshots passed it over, as
    /// one that is ignored, too large, unreadable, or that git was told not to look at. Nobody was shown what is in it, so it is not Saffron's to commit. A submodule that is said to go and
    /// is there is one too. Behind the thread's snapshot gate, after a capture.
    /// </summary>
    /// <param name="changes">Each of one path, as for <see cref="ListSameAsHeadAsync"/>.</param>
    /// <exception cref="GitOperationException">It can't be told.</exception>
    Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListNotHeldAsync(SnapshotPlace place, IReadOnlyList<ChangedEntry> changes, CancellationToken cancellationToken);

    /// <summary>The whole name of the ref that <c>HEAD</c> names; null when it names none, or it can't be told. Reads only. Never logged.</summary>
    Task<string?> ReadHeadRefAsync(CommitPlace place, CancellationToken cancellationToken);

    /// <summary>
    /// The commits of the branch since the thread started, and those a push to <paramref name="destination"/> would send (feature 0057, AC-2). Null when they can't be read. Reads only, no network.
    /// </summary>
    /// <param name="start">The commit the thread started from; null when there was none.</param>
    /// <param name="pushed">Commits that Saffron itself pushed before: they, and all that they have, are left out of the count from the start. One git no longer has is passed over.</param>
    Task<CommitsToSend?> ListCommitsToSendAsync(CommitPlace place, PushDestination destination, string? start, IReadOnlyList<string> pushed, CancellationToken cancellationToken);

    /// <summary>
    /// What each of <paramref name="commits"/> says and changes, in their order, beside <paramref name="tip"/>'s files (feature 0057, AC-2). All are object ids. Null when they can't be
    /// read. Reads only: no signature is checked, and no external diff or text conversion runs.
    /// </summary>
    Task<IReadOnlyList<CommitDetails>?> DescribeCommitsAsync(CommitPlace place, string tip, IReadOnlyList<string> commits, CancellationToken cancellationToken);

    /// <summary>
    /// The files that are there and that git was told not to look at (<c>assume-unchanged</c>, <c>skip-worktree</c>), by the place's own index or the thread's private one (feature 0057,
    /// AC-2). Null when it can't be told. Behind the thread's snapshot gate.
    /// </summary>
    Task<IReadOnlyList<ReadOnlyMemory<byte>>?> ListNotLookedAtAsync(CommitPlace place, SnapshotPlace snapshots, CancellationToken cancellationToken);
}

/// <summary>
/// How long a clone may take, how large its folder may grow, and how many files and folders it may hold (feature 0012,
/// section 3; infosec 3e step 2, L-1).
/// </summary>
public sealed record CloneLimits(TimeSpan Timeout, long MostBytes, int MostEntries = CloneLimits.DefaultMostEntries)
{
    public const int DefaultMostEntries = 10_000;

    public static CloneLimits Default { get; } = new(TimeSpan.FromSeconds(60), 64L * 1024 * 1024);
}

/// <summary>Why a clone failed (feature 0012, section 3): fixed codes, never git's words.</summary>
public static class CloneCodes
{
    public const string NotHttps = "not_https";
    public const string Failed = "clone_failed";
    public const string NeedsCredentials = "needs_credentials";
    public const string TimedOut = "timed_out";
    public const string TooLarge = "too_large";

    /// <summary>More files and folders than <see cref="CloneLimits.MostEntries"/> (infosec 3e step 2, L-1).</summary>
    public const string TooManyEntries = "too_many_entries";

    /// <summary>The pinned git is older than 2.32, or its version unknown: it reads the user's <c>~/.gitconfig</c> whatever it is told (infosec 3e step 2, M-1).</summary>
    public const string GitTooOld = "git_too_old";
    public const string Unavailable = "git_unavailable";
}

/// <summary>A git operation failed. <see cref="Code"/> is fixed; git's own words are never carried.</summary>
public sealed class GitOperationException : Exception
{
    public GitOperationException()
        : this("git_failed")
    {
    }

    public GitOperationException(string code)
        : base(code) => Code = code;

    public GitOperationException(string code, Exception innerException)
        : base(code, innerException) => Code = code;

    public string Code { get; }

    /// <summary>The git setting it is about, by its name, for the user's eyes: never in the message and never logged. Null for most.</summary>
    public string? Setting { get; init; }
}

/// <summary>
/// A file as the last commit holds it (feature 0026, round 4). <paramref name="HeadRead"/>: <c>HEAD</c> named a commit Saffron
/// read; false when there is no commit, it cannot be read, or the path was not plain. <paramref name="Bytes"/>: the file;
/// null when that commit does not hold it as a file, or it is over the limit.
/// </summary>
public sealed record CommittedFile(bool HeadRead, byte[]? Bytes)
{
    public static CommittedFile NoCommit { get; } = new(HeadRead: false, Bytes: null);
}
