namespace Saffron.Git;

/// <summary>
/// The argument list of every git command Saffron runs in slice 2c (feature 0004, section 3.3; D-6): the one place git
/// arguments appear. Each starts with <c>--no-pager</c> and names its folder with <c>-C</c> or <c>--git-dir</c>; a value
/// that comes from a repository or a user (a ref, a branch) follows <c>--end-of-options</c> where git takes it, so it can
/// never be read as an option. The runner passes them as an argument list, never through a shell.
/// </summary>
public static class GitCommands
{
    private const string NoPager = "--no-pager";
    private const string In = "-C";
    private const string EndOfOptions = "--end-of-options";
    private const string GitDir = "--git-dir=";

    /// <summary>Marks a worktree as Saffron's in <c>git worktree list</c> (section 4.1).</summary>
    public const string LockReason = "saffron";

    /// <summary>The most bases the composer's list offers (O-6).</summary>
    public const int MostBases = 200;

    public static IReadOnlyList<string> Version() => ["--version"];

    public static IReadOnlyList<string> Probe(string folder) =>
        [NoPager, In, folder, "rev-parse", "--path-format=absolute", "--show-toplevel", "--git-dir", "--git-common-dir", "--is-bare-repository", "--show-prefix", "--abbrev-ref", "HEAD"];

    private const string WorkTree = "--work-tree=";

    public static IReadOnlyList<string> ConfigScan(string topLevel) =>
        [NoPager, In, topLevel, "config", "--list", "--includes", "--show-scope", "-z"];

    /// <summary>The configuration as git reads it for one git folder (and work tree), named explicitly: no discovery (review A).</summary>
    public static IReadOnlyList<string> ConfigScanAt(string gitDirectory, string? workTree = null) =>
        workTree is null
            ? [NoPager, GitDir + gitDirectory, "config", "--list", "--includes", "--show-scope", "-z"]
            : [NoPager, GitDir + gitDirectory, WorkTree + workTree, "config", "--list", "--includes", "--show-scope", "-z"];

    public static IReadOnlyList<string> Bases(string commonDirectory) =>
        [NoPager, GitDir + commonDirectory, "for-each-ref", "--sort=-committerdate", $"--count={MostBases}", "--format=%(refname)%00%(objectname)", "refs/heads", "refs/remotes"];

    public static IReadOnlyList<string> BaseCommit(string commonDirectory, string baseRef) =>
        [NoPager, GitDir + commonDirectory, "rev-parse", "--verify", EndOfOptions, baseRef + "^{commit}"];

    /// <summary>Without a checkout: the files come after the configuration is read as git sees it in the new worktree (review A2).</summary>
    public static IReadOnlyList<string> AddWorktree(string topLevel, string branch, string path, string baseCommit) =>
        [NoPager, In, topLevel, "worktree", "add", "--no-checkout", "--lock", "--reason", LockReason, "-b", branch, path, baseCommit];

    /// <summary>The new worktree's files, from its own commit, its git folder and work tree named.</summary>
    public static IReadOnlyList<string> CheckOut(string gitDirectory, string workTree) =>
        [NoPager, GitDir + gitDirectory, WorkTree + workTree, "reset", "--hard", "-q"];

    /// <summary>Never into a submodule or a nested repository an agent made (review F1), no optional lock.</summary>
    public static IReadOnlyList<string> Status(string gitDirectory, string workTree) =>
        [NoPager, "--no-optional-locks", GitDir + gitDirectory, WorkTree + workTree, "status", "--porcelain=v1", "-z", "--untracked-files=normal", "--ignore-submodules=all"];

    public static IReadOnlyList<string> CommitsAhead(string commonDirectory, string baseCommit, string branch) =>
        [NoPager, GitDir + commonDirectory, "rev-list", "--count", EndOfOptions, baseCommit + ".." + branch];

    public static IReadOnlyList<string> Unlock(string commonDirectory, string path) =>
        [NoPager, GitDir + commonDirectory, "worktree", "unlock", path];

    public static IReadOnlyList<string> Remove(string commonDirectory, string path) =>
        [NoPager, GitDir + commonDirectory, "worktree", "remove", "--force", path];

    public static IReadOnlyList<string> DeleteBranch(string commonDirectory, string branch) =>
        [NoPager, GitDir + commonDirectory, "branch", "-D", EndOfOptions, branch];

    /// <summary>The identity of the one commit Saffron makes in 2c: the preflight canary's, in its own throwaway repository (section 3.3).</summary>
    public const string CanaryName = "user.name=Saffron";
    public const string CanaryEmail = "user.email=saffron@localhost";

    /// <summary>The branch a new canary repository starts on.</summary>
    public const string CanaryBranch = "main";

    /// <summary>A new repository on <see cref="CanaryBranch"/> in Saffron's canary folder (section 7.1).</summary>
    public static IReadOnlyList<string> Init(string folder) => [NoPager, In, folder, "init", "-q", "-b", CanaryBranch];

    public static IReadOnlyList<string> AddAll(string folder) => [NoPager, In, folder, "add", "-A"];

    /// <summary>The canary's commit: a fixed identity, no hooks run (<c>--no-verify</c>), never signed.</summary>
    public static IReadOnlyList<string> CanaryCommit(string folder) =>
        [NoPager, "-c", CanaryName, "-c", CanaryEmail, In, folder, "commit", "-q", "--no-verify", "--no-gpg-sign", "-m", "saffron canary"];
}
