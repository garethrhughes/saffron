using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0004, section 3.3: the argument list of each command Saffron runs, exactly.</summary>
public sealed class GitCommandsTests
{
    private const string Top = "/home/someone/project";
    private const string Common = "/home/someone/project/.git";
    private const string Worktree = "/home/someone/.local/share/saffron/worktrees/p1/t1";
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
            "bases", [.. GitCommands.Bases(Top)],
            ["--no-pager", "-C", Top, "for-each-ref", "--sort=-committerdate", "--count=200", "--format=%(refname)%00%(objectname)", "refs/heads", "refs/remotes"]
        },
        { "base commit", [.. GitCommands.BaseCommit(Top, "origin/main")], ["--no-pager", "-C", Top, "rev-parse", "--verify", "--end-of-options", "origin/main^{commit}"] },
        {
            "add worktree", [.. GitCommands.AddWorktree(Top, "saffron/tidy-notes-0193a6", Worktree, Sha)],
            ["--no-pager", "-C", Top, "worktree", "add", "--lock", "--reason", "saffron", "-b", "saffron/tidy-notes-0193a6", Worktree, Sha]
        },
        { "status", [.. GitCommands.Status(Worktree)], ["--no-pager", "-C", Worktree, "status", "--porcelain=v1", "-z", "--untracked-files=normal"] },
        { "commits ahead", [.. GitCommands.CommitsAhead(Top, Sha, "saffron/x-000000")], ["--no-pager", "-C", Top, "rev-list", "--count", "--end-of-options", Sha + "..saffron/x-000000"] },
        { "unlock", [.. GitCommands.Unlock(Common, Worktree)], ["--no-pager", "--git-dir=" + Common, "worktree", "unlock", Worktree] },
        { "remove", [.. GitCommands.Remove(Common, Worktree)], ["--no-pager", "--git-dir=" + Common, "worktree", "remove", "--force", Worktree] },
        { "init", [.. GitCommands.Init(Top)], ["--no-pager", "-C", Top, "init", "-q", "-b", "main"] },
        { "add all", [.. GitCommands.AddAll(Top)], ["--no-pager", "-C", Top, "add", "-A"] },
        {
            "canary commit", [.. GitCommands.CanaryCommit(Top)],
            ["--no-pager", "-c", "user.name=Saffron", "-c", "user.email=saffron@localhost", "-C", Top, "commit", "-q", "--no-verify", "--no-gpg-sign", "-m", "saffron canary"]
        },
        { "delete branch", [.. GitCommands.DeleteBranch(Common, "saffron/x-000000")], ["--no-pager", "--git-dir=" + Common, "branch", "-D", "--end-of-options", "saffron/x-000000"] },
    };

    [Theory]
    [MemberData(nameof(Commands))]
    public void Each_command_has_exactly_the_arguments_the_design_lists(string command, string[] actual, string[] expected)
    {
        actual.ShouldBe(expected, command);
    }

    [Fact]
    public void A_ref_that_looks_like_an_option_stays_a_ref()
    {
        string[] arguments = [.. GitCommands.BaseCommit(Top, "--output=/tmp/x")];

        arguments[^2].ShouldBe("--end-of-options");
        arguments[^1].ShouldBe("--output=/tmp/x^{commit}");
    }
}
