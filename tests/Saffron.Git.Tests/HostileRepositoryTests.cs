using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0004, section 3.2 and V2c-7 as a test (AC-2's <c>A_hostile_config_runs_nothing</c>): two repositories whose own
/// configuration names a program in every way section 3.2's table lists. Every command Saffron runs on a repository
/// leaves no marker; then plain git, as a positive control, shows the plants are live.
/// </summary>
public sealed class HostileRepositoryTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    [Fact]
    public async Task A_hostile_config_runs_nothing()
    {
        string first = HostileWithHooksPath();
        string second = HostileWithGitHooks();
        GitTool tool = await _sandbox.ToolAsync();

        foreach ((string repository, string label) in new[] { (first, "h1"), (second, "h2") })
        {
            RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
            await tool.ListBasesAsync(facts, Token);
            WorktreeRecord made = await tool.AddWorktreeAsync(facts, label, _sandbox.Combine("wt-" + label), "saffron/x-" + label + "0000", "main", Token);
            File.WriteAllText(Path.Combine(made.Path, "README.md"), "changed\n");
            await tool.InspectAsync(made, Token);
            await tool.UnlockAsync(made, Token);
            (await tool.RemoveAsync(made, deleteBranch: true, Token)).Code.ShouldBeNull();
        }

        _sandbox.MarkersLeft().ShouldBeEmpty();

        // Positive control: the same plants fire through plain git.
        _sandbox.Git(first, "worktree", "add", "-q", "-b", "control1", _sandbox.Combine("control1"), "main");
        _sandbox.Git(second, "worktree", "add", "-q", "-b", "control2", _sandbox.Combine("control2"), "main");
        File.WriteAllText(Path.Combine(_sandbox.Combine("control2"), "README.md"), "changed\n");
        _sandbox.Git(_sandbox.Combine("control2"), "status");
        _sandbox.MarkersLeft().ShouldBe(["filter-clean", "filter-smudge", "fsmonitor", "githooks-post-checkout", "hookspath-post-checkout", "include-fsmonitor"], ignoreOrder: true);
    }

    /// <summary>h1: <c>core.hooksPath</c> to a folder with a post-checkout hook, and an included file that sets <c>core.fsmonitor</c>.</summary>
    private string HostileWithHooksPath()
    {
        string repository = Planted("h1");
        string hooks = Path.Combine(repository, ".hk");
        Directory.CreateDirectory(hooks);
        File.Copy(_sandbox.MarkerScript("hookspath-post-checkout"), Path.Combine(hooks, "post-checkout"));
        _sandbox.Git(repository, "config", "core.hooksPath", hooks);
        string included = _sandbox.Combine("included.cfg");
        File.WriteAllText(included, "[core]\n\tfsmonitor = " + _sandbox.MarkerScript("include-fsmonitor") + "\n");
        _sandbox.Git(repository, "config", "include.path", included);
        return repository;
    }

    /// <summary>h2: a hook in <c>.git/hooks</c> and <c>core.fsmonitor</c> in the repository's own config.</summary>
    private string HostileWithGitHooks()
    {
        string repository = Planted("h2");
        File.Copy(_sandbox.MarkerScript("githooks-post-checkout"), Path.Combine(repository, ".git", "hooks", "post-checkout"));
        _sandbox.Git(repository, "config", "core.fsmonitor", _sandbox.MarkerScript("fsmonitor"));
        return repository;
    }

    /// <summary>Both: a required filter driver named by a committed <c>.gitattributes</c>, recursion, gc, a transport program and aliases.</summary>
    private string Planted(string name)
    {
        string repository = _sandbox.Repository(name);
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "* filter=evil\n");
        _sandbox.Commit(repository, "attributes");
        _sandbox.Git(repository, "config", "filter.evil.smudge", _sandbox.MarkerScript("filter-smudge"));
        _sandbox.Git(repository, "config", "filter.evil.clean", _sandbox.MarkerScript("filter-clean"));
        _sandbox.Git(repository, "config", "filter.evil.required", "true");
        _sandbox.Git(repository, "config", "submodule.recurse", "true");
        _sandbox.Git(repository, "config", "gc.auto", "1");
        _sandbox.Git(repository, "config", "core.sshCommand", _sandbox.MarkerScript("ssh-command"));
        _sandbox.Git(repository, "config", "credential.helper", "!" + _sandbox.MarkerScript("credential-helper"));
        _sandbox.Git(repository, "config", "alias.worktree", "!" + _sandbox.MarkerScript("alias"));
        _sandbox.Git(repository, "config", "alias.status", "!" + _sandbox.MarkerScript("alias"));
        _sandbox.Git(repository, "config", "core.pager", _sandbox.MarkerScript("pager"));
        return repository;
    }
}
