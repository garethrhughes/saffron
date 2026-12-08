using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0004, section 7.1 (X2c-B7): the delegate the heads give the adapter for the isolation canary, against real git.
/// It makes the repository with one commit of what is planted, then a linked worktree on the named branch, and a file planted
/// after it stays out of both.
/// </summary>
// Needs the host: the real git, which Saffron refuses where its files are not root's, as in the sandbox's user namespace. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class CanaryRepositoryTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    [Fact]
    public async Task The_maker_commits_the_planted_files_and_adds_the_worktree_on_the_branch()
    {
        string canary = _sandbox.Combine("canary");
        string repository = Path.Combine(canary, "repo");
        string worktree = Path.Combine(canary, "wt");
        Directory.CreateDirectory(Path.Combine(repository, "nested"));
        File.WriteAllText(Path.Combine(repository, "CLAUDE.md"), "canary\n");
        File.WriteAllText(Path.Combine(repository, "nested", "CLAUDE.md"), "nested\n");
        GitTool tool = await _sandbox.ToolAsync();

        bool made = await CanaryRepository.Maker(tool)(repository, worktree, "saffron-canary", Token);

        made.ShouldBeTrue();
        File.ReadAllText(Path.Combine(worktree, ".git")).Trim().ShouldBe("gitdir: " + Path.Combine(repository, ".git", "worktrees", "wt"));
        File.Exists(Path.Combine(worktree, "nested", "CLAUDE.md")).ShouldBeTrue();
        _sandbox.Git(worktree, "rev-parse", "--abbrev-ref", "HEAD").Trim().ShouldBe("saffron-canary");
    }

    [Fact]
    public async Task A_file_planted_after_the_maker_stays_uncommitted_and_out_of_the_worktree()
    {
        string canary = _sandbox.Combine("canary");
        string repository = Path.Combine(canary, "repo");
        string worktree = Path.Combine(canary, "wt");
        Directory.CreateDirectory(Path.Combine(repository, ".claude"));
        File.WriteAllText(Path.Combine(repository, ".claude", "settings.json"), "{}\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await CanaryRepository.Maker(tool)(repository, worktree, "saffron-canary", Token)).ShouldBeTrue();
        File.WriteAllText(Path.Combine(repository, ".claude", "settings.local.json"), "{}\n");

        _sandbox.Git(repository, "ls-files").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe([".claude/settings.json"]);
        File.Exists(Path.Combine(worktree, ".claude", "settings.local.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task Without_git_the_maker_makes_nothing()
    {
        string canary = _sandbox.Combine("canary");
        string repository = Path.Combine(canary, "repo");
        Directory.CreateDirectory(repository);

        bool made = await CanaryRepository.Maker(new UnavailableGitTool())(repository, Path.Combine(canary, "wt"), "saffron-canary", Token);

        made.ShouldBeFalse();
        Directory.Exists(Path.Combine(repository, ".git")).ShouldBeFalse();
    }
}
