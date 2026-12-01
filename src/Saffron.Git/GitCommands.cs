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

    public static IReadOnlyList<string> ConfigScan(string topLevel) =>
        [NoPager, In, topLevel, "config", "--list", "--includes", "--show-scope", "-z"];

    public static IReadOnlyList<string> Bases(string topLevel) =>
        [NoPager, In, topLevel, "for-each-ref", "--sort=-committerdate", $"--count={MostBases}", "--format=%(refname)%00%(objectname)", "refs/heads", "refs/remotes"];

    public static IReadOnlyList<string> BaseCommit(string topLevel, string baseRef) =>
        [NoPager, In, topLevel, "rev-parse", "--verify", EndOfOptions, baseRef + "^{commit}"];

    public static IReadOnlyList<string> AddWorktree(string topLevel, string branch, string path, string baseCommit) =>
        [NoPager, In, topLevel, "worktree", "add", "--lock", "--reason", LockReason, "-b", branch, path, baseCommit];

    public static IReadOnlyList<string> Status(string worktree) =>
        [NoPager, In, worktree, "status", "--porcelain=v1", "-z", "--untracked-files=normal"];

    public static IReadOnlyList<string> CommitsAhead(string topLevel, string baseCommit, string branch) =>
        [NoPager, In, topLevel, "rev-list", "--count", EndOfOptions, baseCommit + ".." + branch];

    public static IReadOnlyList<string> Unlock(string commonDirectory, string path) =>
        [NoPager, GitDir + commonDirectory, "worktree", "unlock", path];

    public static IReadOnlyList<string> Remove(string commonDirectory, string path) =>
        [NoPager, GitDir + commonDirectory, "worktree", "remove", "--force", path];

    public static IReadOnlyList<string> DeleteBranch(string commonDirectory, string branch) =>
        [NoPager, GitDir + commonDirectory, "branch", "-D", EndOfOptions, branch];
}
