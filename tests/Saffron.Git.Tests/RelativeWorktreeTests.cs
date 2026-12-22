using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Issue #57: with <c>worktree.useRelativePaths</c> on (git 2.48 and later) git writes a worktree's two link files relative, and
/// Saffron runs nothing in a worktree whose link is not the absolute one. Saffron's own git always writes the absolute one. An older
/// git ignores the key, and these pass there without the fix.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class RelativeWorktreeTests : IDisposable
{
    private const string Branch = "saffron/m-000001";
    private const string Key = "worktree.useRelativePaths";

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    [Theory]
    [InlineData("--global")]
    [InlineData("--local")]
    public async Task A_worktree_is_made_with_the_absolute_link_whatever_the_configuration_asks(string scope)
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "config", scope, Key, "true");

        // The user's own worktree is relative, and marks the repository as holding such links (extensions.relativeWorktrees).
        _sandbox.Git(repository, "worktree", "add", "-q", "-b", "mine", _sandbox.Combine("mine"));
        string mine = File.ReadAllText(_sandbox.Combine("mine", ".git"));

        (GitTool tool, WorktreeRecord made) = await MadeAsync(repository);

        GitTool.LinkIntact(made).ShouldBeTrue();
        File.ReadAllText(_sandbox.Combine("mine", ".git")).ShouldBe(mine);
        (await tool.RemoveAsync(made, deleteBranch: true, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, Code: null));
    }

    [Theory]
    [InlineData("repair")]
    [InlineData("move")]
    public async Task Repair_and_move_in_Saffrons_environment_write_the_absolute_link(string verb)
    {
        // Saffron runs neither today; a call added later carries the same pairs.
        string repository = _sandbox.Repository();
        (_, WorktreeRecord made) = await MadeAsync(repository);
        _sandbox.Git(repository, "config", "--global", Key, "true");
        _sandbox.Git(repository, "worktree", "unlock", made.Path);
        Dictionary<string, string> environment = GitEnvironment.Build(
            new Dictionary<string, string> { ["PATH"] = _sandbox.PathValue, ["HOME"] = _sandbox.Home }, readOnly: false, []);
        string path = verb == "move" ? _sandbox.Combine("moved", "t1") : made.Path;
        Directory.CreateDirectory(_sandbox.Combine("moved"));
        if (verb == "repair")
        {
            // The worktree an earlier Saffron made with the key on: the user's way out is this repair.
            _sandbox.Git(repository, "worktree", "repair", path);
            GitTool.LinkIntact(made).ShouldBeFalse();
        }

        (int exit, _, string error) = _sandbox.PlainGitWith(environment, repository, verb == "move" ? ["worktree", "move", made.Path, path] : ["worktree", "repair", path]);

        exit.ShouldBe(0, error);
        GitTool.LinkIntact(made with { Path = path }).ShouldBeTrue();
    }

    private async Task<(GitTool Tool, WorktreeRecord Made)> MadeAsync(string repository)
    {
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        return (tool, await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("data", "worktrees", "t1"), Branch, "refs/heads/main", Token));
    }
}
