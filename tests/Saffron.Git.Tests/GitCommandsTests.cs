using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0004, section 3.3: the argument list of each command Saffron runs, exactly.</summary>
public sealed class GitCommandsTests
{
    private const string Top = "/home/someone/project";
    private const string Common = "/home/someone/project/.git";
    private const string Worktree = "/home/someone/.local/share/saffron/worktrees/p1/t1";
    private const string Admin = Common + "/worktrees/t1";
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    public static TheoryData<string, string[], string[]> Commands => new()
    {
        { "version", [.. GitCommands.Version()], ["--version"] },
        {
            "probe", [.. GitCommands.Probe(Top)],
            ["--no-pager", "-C", Top, "rev-parse", "--path-format=absolute", "--show-toplevel", "--git-dir", "--git-common-dir", "--is-bare-repository", "--show-prefix", "--abbrev-ref", "HEAD"]
        },
        { "config scan", [.. GitCommands.ConfigScan(Top)], ["--no-pager", "-C", Top, "config", "--list", "--includes", "--show-scope", "-z"] },
        {
            "bases", [.. GitCommands.Bases(Common)],
            ["--no-pager", "--git-dir=" + Common, "for-each-ref", "--sort=-committerdate", "--count=200", "--format=%(refname)%00%(objectname)%00%(committerdate:unix)", "refs/heads", "refs/remotes"]
        },
        { "base commit", [.. GitCommands.BaseCommit(Common, "origin/main")], ["--no-pager", "--git-dir=" + Common, "rev-parse", "--verify", "--end-of-options", "origin/main^{commit}"] },
        {
            "add worktree", [.. GitCommands.AddWorktree(Admin, Top, "saffron/tidy-notes-0193a6", Worktree, Sha)],
            ["--no-pager", "-C", Top, "--git-dir=" + Admin, "--work-tree=" + Top, "worktree", "add", "--no-checkout", "--lock", "--reason", Saffron.Contracts.Hosting.AppIdentity.WorktreeLockReason, "-b", "saffron/tidy-notes-0193a6", Worktree, Sha]
        },
        { "config scan at", [.. GitCommands.ConfigScanAt(Common)], ["--no-pager", "--git-dir=" + Common, "config", "--list", "--includes", "--show-scope", "-z"] },
        {
            "config scan in a worktree", [.. GitCommands.ConfigScanAt(Admin, Worktree)],
            ["--no-pager", "--git-dir=" + Admin, "--work-tree=" + Worktree, "config", "--list", "--includes", "--show-scope", "-z"]
        },
        { "check out", [.. GitCommands.CheckOut(Admin, Worktree)], ["--no-pager", "--git-dir=" + Admin, "--work-tree=" + Worktree, "reset", "--hard", "-q"] },
        // Feature 0020: the user's commit. Nothing overrides their identity, hooks or signing; no --no-verify.
        { "current branch", [.. GitCommands.CurrentBranch(Admin, Worktree)], ["--no-pager", "--git-dir=" + Admin, "--work-tree=" + Worktree, "symbolic-ref", "-q", "HEAD"] },
        // Feature 0026, round 3: a file as the last commit holds it, never through a filter.
        { "head commit", [.. GitCommands.HeadCommit(Admin)], ["--no-pager", "--git-dir=" + Admin, "rev-parse", "--verify", "-q", "--end-of-options", "HEAD^{commit}"] },
        { "committed file", [.. GitCommands.CommittedFile(Admin, "sub/.saffron/commands.yml")], ["--no-pager", "--git-dir=" + Admin, "cat-file", "blob", "--end-of-options", "HEAD:sub/.saffron/commands.yml"] },
        {
            "staged names", [.. GitCommands.StagedNames(Admin, Worktree)],
            ["--no-pager", "--no-optional-locks", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "diff", "--cached", "--name-only", "-z", "--no-renames"]
        },
        {
            "stage paths", [.. GitCommands.StagePaths(Admin, Worktree)],
            ["--no-pager", "--literal-pathspecs", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "add", "-A", "--pathspec-from-file=-", "--pathspec-file-nul"]
        },
        {
            "stage removals", [.. GitCommands.StageRemovals(Admin, Worktree)],
            ["--no-pager", "--literal-pathspecs", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "rm", "--cached", "-q", "--ignore-unmatch", "--pathspec-from-file=-", "--pathspec-file-nul"]
        },
        {
            "unstage paths", [.. GitCommands.UnstagePaths(Admin, Worktree)],
            ["--no-pager", "--literal-pathspecs", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "reset", "-q", "--pathspec-from-file=-", "--pathspec-file-nul"]
        },
        {
            "user commit", [.. GitCommands.UserCommit(Admin, Worktree)],
            ["--no-pager", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "commit", "-q", "--cleanup=verbatim", "-F", "-"]
        },
        {
            "user commit without hooks", [.. GitCommands.UserCommit(Admin, Worktree, runHooks: false)],
            ["--no-pager", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "commit", "-q", "--no-verify", "--cleanup=verbatim", "-F", "-"]
        },
        {
            "unmerged names", [.. GitCommands.UnmergedNames(Admin, Worktree)],
            ["--no-pager", "--no-optional-locks", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "diff", "--cached", "--name-only", "-z", "--diff-filter=U"]
        },
        {
            "staged raw", [.. GitCommands.StagedRaw(Admin, Worktree)],
            ["--no-pager", "--no-optional-locks", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "diff", "--cached", "--raw", "-z", "--no-renames", "--no-abbrev"]
        },
        { "tree of", [.. GitCommands.TreeOf(Admin, Sha)], ["--no-pager", "--git-dir=" + Admin, "rev-parse", "--verify", "--end-of-options", Sha + "^{tree}"] },
        { "commit raw", [.. GitCommands.CommitRaw(Admin, Sha, Sha)], ["--no-pager", "--git-dir=" + Admin, "diff-tree", "-r", "--raw", "-z", "--no-renames", "--no-abbrev", "--end-of-options", Sha, Sha] },
        {
            "status", [.. GitCommands.Status(Admin, Worktree)],
            ["--no-pager", "--no-optional-locks", "--git-dir=" + Admin, "--work-tree=" + Worktree, "status", "--porcelain=v1", "-z", "--untracked-files=normal", "--ignore-submodules=all"]
        },
        { "commits on no branch", [.. GitCommands.CommitsOnNoBranch(Common, Sha)], ["--no-pager", "--git-dir=" + Common, "rev-list", "--count", "HEAD", "--not", Sha, "--glob=refs/heads/*", "--glob=refs/tags/*", "--remotes"] },
        {
            "commits not of", [.. GitCommands.CommitsNotOf(Common, 10)],
            ["--no-pager", "--git-dir=" + Common, "rev-list", "--topo-order", "--max-count=10", "--ignore-missing", "--stdin"]
        },
        {
            "commits not of a remote", [.. GitCommands.CommitsNotOfRemote(Common, Sha, "origin", 10)],
            ["--no-pager", "--git-dir=" + Common, "rev-list", "--topo-order", "--max-count=10", Sha, "--not", "--remotes=origin"]
        },
        {
            "subjects", [.. GitCommands.Subjects(Common)],
            ["--no-pager", "--git-dir=" + Common, "log", "--no-walk=unsorted", "--stdin", "-z", "-s", "--no-show-signature", "--no-notes", "--no-mailmap", "--no-color", "--encoding=UTF-8", "--format=%H%x1f%P%x1f%s"]
        },
        {
            "changes of pairs", [.. GitCommands.ChangesOfPairs(Common)],
            ["--no-pager", "--git-dir=" + Common, "diff-tree", "--stdin", "--root", "-r", "--raw", "-z", "--no-renames", "--no-abbrev", "--no-ext-diff", "--no-textconv"]
        },
        {
            "changed from head", [.. GitCommands.ChangedFromHead(Common, Top)],
            ["--no-pager", "--no-optional-locks", "-C", Top, "--git-dir=" + Common, "--work-tree=" + Top, "diff-index", "-z", "--name-only", "--no-renames", "--no-ext-diff", "--no-textconv", "--ignore-submodules=all", "HEAD", "--"]
        },
        {
            "staged from head", [.. GitCommands.StagedFromHead(Common, Top)],
            ["--no-pager", "--no-optional-locks", "-C", Top, "--git-dir=" + Common, "--work-tree=" + Top, "diff-index", "--cached", "-z", "--name-only", "--no-renames", "--no-ext-diff", "--no-textconv", "--ignore-submodules=none", "HEAD", "--"]
        },
        {
            "ignored", [.. GitCommands.Ignored(Common, Top)],
            ["--no-pager", "--no-optional-locks", "-C", Top, "--git-dir=" + Common, "--work-tree=" + Top, "check-ignore", "-z", "--stdin"]
        },
        { "commits ahead", [.. GitCommands.CommitsAhead(Common, Sha, "saffron/x-000000")], ["--no-pager", "--git-dir=" + Common, "rev-list", "--count", "--end-of-options", Sha + "..saffron/x-000000"] },
        { "unlock", [.. GitCommands.Unlock(Common, Worktree)], ["--no-pager", "--git-dir=" + Common, "worktree", "unlock", Worktree] },
        { "remove", [.. GitCommands.Remove(Common, Worktree)], ["--no-pager", "--git-dir=" + Common, "worktree", "remove", "--force", Worktree] },
        { "remove if clean", [.. GitCommands.RemoveIfClean(Common, Worktree)], ["--no-pager", "--git-dir=" + Common, "worktree", "remove", Worktree] },
        { "lock", [.. GitCommands.Lock(Common, Worktree)], ["--no-pager", "--git-dir=" + Common, "worktree", "lock", "--reason", GitCommands.LockReason, Worktree] },
        { "init", [.. GitCommands.Init(Top)], ["--no-pager", "-C", Top, "init", "-q", "-b", "main"] },
        { "add all", [.. GitCommands.AddAll(Top)], ["--no-pager", "-C", Top, "add", "-A"] },
        {
            "canary commit", [.. GitCommands.CanaryCommit(Top)],
            ["--no-pager", "-c", "user.name=Saffron", "-c", "user.email=saffron@localhost", "-C", Top, "commit", "-q", "--no-verify", "--no-gpg-sign", "-m", "saffron canary"]
        },
        { "delete branch", [.. GitCommands.DeleteBranch(Common, "saffron/x-000000")], ["--no-pager", "--git-dir=" + Common, "branch", "-D", "--end-of-options", "saffron/x-000000"] },

        // Feature 0005, section 3.3: commands 1 to 16 as the table lists them (2 is "base commit" above, with HEAD).
        {
            "1 store", [.. GitCommands.InitStore(Store, Template, "sha256")],
            ["--no-pager", "init", "-q", "--bare", "--template=" + Template, "--object-format=sha256", "--initial-branch=saffron", Store]
        },
        { "2 source head", [.. GitCommands.BaseCommit(Admin, "HEAD")], ["--no-pager", "--git-dir=" + Admin, "rev-parse", "--verify", "--end-of-options", "HEAD^{commit}"] },
        { "3 seed from a tree", [.. GitCommands.SeedFromTree(Store, Sha)], ["--no-pager", "--git-dir=" + Store, "read-tree", Sha] },
        { "4 seed empty", [.. GitCommands.SeedEmpty(Store)], ["--no-pager", "--git-dir=" + Store, "read-tree", "--empty"] },
        {
            "5 changed tracked", [.. GitCommands.ChangedTracked(Store, Worktree, string.Empty)],
            ["--no-pager", "--literal-pathspecs", "-C", Worktree, "--git-dir=" + Store, "--work-tree=" + Worktree, "diff-files", "-z", "--raw", "--no-abbrev", "--no-renames", "--ignore-submodules=all"]
        },
        {
            "5 changed tracked, scoped", [.. GitCommands.ChangedTracked(Store, Worktree, "packages/app")],
            [
                "--no-pager", "--literal-pathspecs", "-C", Worktree, "--git-dir=" + Store, "--work-tree=" + Worktree, "diff-files", "-z", "--raw", "--no-abbrev", "--no-renames",
                "--ignore-submodules=all", "--", "packages/app",
            ]
        },
        {
            "5a refresh", [.. GitCommands.RefreshIndex(Store, Worktree)],
            ["--no-pager", "-C", Worktree, "--git-dir=" + Store, "--work-tree=" + Worktree, "update-index", "-q", "--unmerged", "--ignore-missing", "--ignore-submodules", "--refresh"]
        },
        {
            "6 untracked", [.. GitCommands.Untracked(Store, Worktree, string.Empty)],
            ["--no-pager", "--literal-pathspecs", "-C", Worktree, "--git-dir=" + Store, "--work-tree=" + Worktree, "ls-files", "-z", "--others", "--exclude-standard"]
        },
        {
            "6 untracked, scoped", [.. GitCommands.Untracked(Store, Worktree, "packages/app")],
            ["--no-pager", "--literal-pathspecs", "-C", Worktree, "--git-dir=" + Store, "--work-tree=" + Worktree, "ls-files", "-z", "--others", "--exclude-standard", "--", "packages/app"]
        },
        {
            "6a entries", [.. GitCommands.Entries(Store, Worktree, "packages/app")],
            ["--no-pager", "--literal-pathspecs", "-C", Worktree, "--git-dir=" + Store, "--work-tree=" + Worktree, "ls-files", "-z", "-v", "--stage", "--", "packages/app"]
        },
        {
            "7 force remove", [.. GitCommands.ForceRemove(Store, Worktree)],
            ["--no-pager", "-C", Worktree, "--git-dir=" + Store, "--work-tree=" + Worktree, "update-index", "-z", "--force-remove", "--stdin"]
        },
        {
            "8 add and update", [.. GitCommands.AddAndUpdate(Store, Worktree)],
            ["--no-pager", "-C", Worktree, "--git-dir=" + Store, "--work-tree=" + Worktree, "update-index", "-z", "--add", "--remove", "--replace", "--stdin"]
        },
        { "9 write tree", [.. GitCommands.WriteTree(Store)], ["--no-pager", "--git-dir=" + Store, "write-tree"] },
        {
            "10 first commit", [.. GitCommands.SnapshotCommit(Store, 0, "baseline", Sha, parent: null)],
            ["--no-pager", "-c", "user.name=Saffron", "-c", "user.email=saffron@localhost", "--git-dir=" + Store, "commit-tree", "--no-gpg-sign", "-m", "saffron snapshot 0 baseline", Sha]
        },
        {
            "10 a later commit", [.. GitCommands.SnapshotCommit(Store, 12, "after_turn", Sha, Other)],
            [
                "--no-pager", "-c", "user.name=Saffron", "-c", "user.email=saffron@localhost", "--git-dir=" + Store, "commit-tree", "--no-gpg-sign", "-p", Other, "-m",
                "saffron snapshot 12 after_turn", Sha,
            ]
        },
        {
            "11 ref", [.. GitCommands.WriteSnapshotRef(Store, GitCommands.SnapshotRef("t1", 12), Sha)],
            ["--no-pager", "--git-dir=" + Store, "update-ref", "--no-deref", "refs/saffron/threads/t1/12", Sha, string.Empty]
        },
        {
            "12 refs", [.. GitCommands.SnapshotRefs(Store, "t1")],
            ["--no-pager", "--git-dir=" + Store, "for-each-ref", "--format=%(refname)%00%(objectname)", "refs/saffron/threads/t1/"]
        },
        { "13 delete refs", [.. GitCommands.DeleteRefs(Store)], ["--no-pager", "--git-dir=" + Store, "update-ref", "--stdin", "-z"] },
        {
            "14 changed files", [.. GitCommands.ChangedFiles(Store, Sha, Other, string.Empty)],
            ["--no-pager", "--literal-pathspecs", "--git-dir=" + Store, "diff-tree", "-r", "-z", "--raw", "--no-abbrev", "-M", "-l100", "--no-ext-diff", "--no-textconv", Sha, Other]
        },
        {
            "14 changed files, scoped", [.. GitCommands.ChangedFiles(Store, Sha, Other, "packages/app")],
            [
                "--no-pager", "--literal-pathspecs", "--git-dir=" + Store, "diff-tree", "-r", "-z", "--raw", "--no-abbrev", "-M", "-l100", "--no-ext-diff", "--no-textconv", Sha, Other,
                "--", "packages/app",
            ]
        },
        { "15 blob size", [.. GitCommands.BlobSize(Store, Sha)], ["--no-pager", "--git-dir=" + Store, "cat-file", "-s", Sha] },
        {
            "16 patch", [.. GitCommands.Patch(Store, Sha, Other, "--output=x")],
            [
                "--no-pager", "--literal-pathspecs", "--git-dir=" + Store, "diff-tree", "-r", "-p", "-U3", "--no-renames", "--no-ext-diff", "--no-textconv", "--no-color", "--full-index",
                "--diff-algorithm=myers", Sha, Other, "--", "--output=x",
            ]
        },
        {
            "14 changed files, without renames", [.. GitCommands.ChangedFiles(Store, Sha, Other, string.Empty, findRenames: false)],
            ["--no-pager", "--literal-pathspecs", "--git-dir=" + Store, "diff-tree", "-r", "-z", "--raw", "--no-abbrev", "--no-renames", "--no-ext-diff", "--no-textconv", Sha, Other]
        },
        {
            "16 patch of a rename", [.. GitCommands.RenamePatch(Store, Sha, Other)],
            ["--no-pager", "--git-dir=" + Store, "diff", "-U3", "--no-ext-diff", "--no-textconv", "--no-color", "--full-index", "--diff-algorithm=myers", Sha, Other]
        },
    };

    private const string Store = "/home/someone/.local/share/saffron/snapshots/t1/store.git";
    private const string Template = "/home/someone/.local/share/saffron/snapshots/t1/template";
    private const string Other = "fedcba9876543210fedcba9876543210fedcba98";

    /// <summary>
    /// Feature 0005, D-29: the five subcommands that read or write an index are known as such, whatever comes before
    /// them, so the runner can refuse one that does not name the thread's private index; and no other command is.
    /// </summary>
    [Fact]
    public void Every_index_command_of_a_snapshot_names_the_private_index()
    {
        Dictionary<string, string?> subcommands = Commands.ToDictionary(row => (string)row.Data.Item1, row => GitCommands.Subcommand((string[])row.Data.Item2));

        subcommands.Where(pair => pair.Value is not null && GitCommands.IndexCommands.Contains(pair.Value)).Select(pair => pair.Key).ShouldBe(
            ["3 seed from a tree", "4 seed empty", "5 changed tracked", "5 changed tracked, scoped", "5a refresh", "6 untracked", "6 untracked, scoped", "6a entries", "7 force remove", "8 add and update", "9 write tree"],
            ignoreOrder: true);
        GitCommands.IndexCommands.ShouldBe(["read-tree", "diff-files", "ls-files", "update-index", "write-tree"], ignoreOrder: true);
        subcommands["10 a later commit"].ShouldBe("commit-tree");
        subcommands["5 changed tracked"].ShouldBe("diff-files");
        subcommands["16 patch"].ShouldBe("diff-tree");
        subcommands["version"].ShouldBeNull();
        GitCommands.Subcommand(["--no-pager", "-C", "ls-files", "-c", "update-index", "status"]).ShouldBe("status");
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public void Each_command_has_exactly_the_arguments_the_design_lists(string command, string[] actual, string[] expected)
    {
        actual.ShouldBe(expected, command);
    }

    [Fact]
    public void A_ref_that_looks_like_an_option_stays_a_ref()
    {
        string[] arguments = [.. GitCommands.BaseCommit(Common, "--output=/tmp/x")];

        arguments[^2].ShouldBe("--end-of-options");
        arguments[^1].ShouldBe("--output=/tmp/x^{commit}");
    }
}
