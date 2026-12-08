using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0004, section 3.2 and V2c-7 as a test (AC-2's <c>A_hostile_config_runs_nothing</c>): two repositories whose own
/// configuration names a program in every way section 3.2's table lists. Every command Saffron runs on a repository
/// leaves no marker; then plain git, as a positive control, shows the plants are live.
/// </summary>
// Needs the host: the real git, which Saffron refuses where its files are not root's, as in the sandbox's user namespace. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed partial class HostileRepositoryTests : IDisposable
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
            WorktreeRecord made = await tool.AddWorktreeAsync(facts, label, _sandbox.Combine("wt-" + label), "saffron/x-" + label + "0000", "refs/heads/main", Token);
            File.WriteAllText(Path.Combine(made.Path, "README.md"), "changed\n");

            // F1: what an agent command can plant in the worktree: a nested repository with a filter of its own.
            PlantNestedRepository(made.Path, "sub-filter-clean-" + label);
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

        // In h1: h2's planted fsmonitor answers "nothing changed", so plain git would not look into the submodule there.
        PlantNestedRepository(_sandbox.Combine("control1"), "sub-filter-clean-control");
        _sandbox.Git(_sandbox.Combine("control1"), "status");
        _sandbox.MarkersLeft().ShouldBe(["filter-clean", "filter-smudge", "fsmonitor", "githooks-post-checkout", "hookspath-post-checkout", "sub-filter-clean-control"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("include.path")]
    [InlineData("includeIf.gitdir:**/worktrees/**.path")]
    [InlineData("includeIf.onbranch:saffron/**.path")]
    public async Task A_repository_whose_config_includes_a_file_is_unsupported_and_runs_nothing(string key)
    {
        // Reviewer 1: a conditional include is not evaluated at the top level, so its filter escaped the scan and ran in worktree add.
        string repository = _sandbox.Repository("inc");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "* filter=hidden\n");
        File.WriteAllText(Path.Combine(repository, "hostile.cfg"), "[filter \"hidden\"]\n\tsmudge = " + _sandbox.MarkerScript("filter-smudge") + "\n\tclean = " + _sandbox.MarkerScript("filter-clean") + "\n\trequired = true\n");
        _sandbox.Commit(repository, "tracked include file");
        _sandbox.Git(repository, "config", key, "../hostile.cfg");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ProbeAsync(repository, Token)).ShouldBe(new NotUsable(Contracts.Workspace.WorktreeUnavailable.RepositoryUnsupported, GitTool.IncludesCode));
        RepositoryFacts facts = new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), string.Empty, "main", null);
        (await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token))).Code.ShouldBe(GitTool.UnsupportedCode);
        Directory.Exists(_sandbox.Combine("wt")).ShouldBeFalse();
        _sandbox.MarkersLeft().ShouldBeEmpty();

        // Positive control: plain git makes the same worktree and the included filter runs.
        _sandbox.Git(repository, "worktree", "add", "-q", "-b", "saffron/control", _sandbox.Combine("control"), "main");
        _sandbox.MarkersLeft().ShouldContain("filter-smudge");
    }

    [Fact]
    public async Task A_worktree_whose_git_link_was_rewritten_runs_no_git_and_is_removed_by_saffron()
    {
        // F3: an agent rewrites the worktree's .git to a git folder of its own whose config runs a program.
        string repository = _sandbox.Repository("linked");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000001", "refs/heads/main", Token);
        string hostile = _sandbox.Combine("hostile-gitdir");
        _sandbox.Git(_sandbox.Root, "init", "-q", "--bare", hostile);
        _sandbox.Git(hostile, "config", "core.bare", "false");
        _sandbox.Git(hostile, "config", "core.fsmonitor", _sandbox.MarkerScript("rewritten-fsmonitor"));
        File.WriteAllText(Path.Combine(made.Path, ".git"), "gitdir: " + hostile + "\n");

        WorktreeFacts inspected = await tool.InspectAsync(made, Token);
        GitOutcome removed = await tool.RemoveAsync(made, deleteBranch: true, Token);

        inspected.ChangesChecked.ShouldBeFalse();
        removed.WorktreeRemoved.ShouldBeTrue();
        Directory.Exists(made.Path).ShouldBeFalse();
        Directory.Exists(Path.Combine(repository, ".git", "worktrees", "wt")).ShouldBeFalse();
        Directory.Exists(hostile).ShouldBeTrue();
        _sandbox.Git(repository, "branch", "--list", "saffron/x-000001").ShouldBeEmpty();
        _sandbox.MarkersLeft().ShouldBeEmpty();

        // Positive control: plain git in a folder so linked runs the planted program.
        string control = _sandbox.Combine("control");
        Directory.CreateDirectory(control);
        File.WriteAllText(Path.Combine(control, ".git"), "gitdir: " + hostile + "\n");
        _sandbox.PlainGit(control, "status");
        _sandbox.MarkersLeft().ShouldContain("rewritten-fsmonitor");
    }

    [Fact]
    public async Task An_include_in_the_worktrees_own_config_stops_git_in_it_and_the_prompt_says_changes_are_unknown()
    {
        // Only git run inside the worktree reads its config.worktree; the scan there refuses, and nothing runs.
        string repository = _sandbox.Repository("wtconfig");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000002", "refs/heads/main", Token);
        _sandbox.Git(repository, "config", "extensions.worktreeConfig", "true");
        string included = _sandbox.Combine("wt-include.cfg");
        File.WriteAllText(included, "[core]\n\tfsmonitor = " + _sandbox.MarkerScript("worktree-include-fsmonitor") + "\n");
        File.WriteAllText(Path.Combine(repository, ".git", "worktrees", "wt", "config.worktree"), "[include]\n\tpath = " + included + "\n");

        WorktreeFacts inspected = await tool.InspectAsync(made, Token);

        inspected.ChangesChecked.ShouldBeFalse();
        _sandbox.MarkersLeft().ShouldBeEmpty();
        _sandbox.PlainGit(made.Path, "status");
        _sandbox.MarkersLeft().ShouldContain("worktree-include-fsmonitor");
    }

    [Fact]
    public async Task A_worktree_git_will_not_remove_is_removed_by_saffron_when_its_record_names_it()
    {
        // Infosec, round 2 (Low): git's own removal fails part way (here an agent made a folder read-only; on git 2.53 a
        // submodule's .git folder at a gitlink path does not stop --force). The folder is Saffron's, in its data folder.
        string repository = _sandbox.Repository("stuck");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000008", "refs/heads/main", Token);
        string locked = Path.Combine(made.Path, "locked");
        Directory.CreateDirectory(locked);
        File.WriteAllText(Path.Combine(locked, "f"), "x");
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        GitOutcome outcome = await tool.RemoveAsync(made, deleteBranch: true, Token);

        outcome.ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, null));
        Directory.Exists(made.Path).ShouldBeFalse();
        Directory.Exists(Path.Combine(repository, ".git", "worktrees", "wt")).ShouldBeFalse();
        _sandbox.Git(repository, "branch", "--list", "saffron/x-000008").ShouldBeEmpty();
    }

    /// <summary>
    /// F1's plant: a committed gitlink <c>sub</c>, and in the worktree <c>sub/.git</c> naming <c>.x</c>, a git folder whose
    /// own config has a required clean filter that a committed <c>.gitattributes</c> applies to a modified file.
    /// </summary>
    private void PlantNestedRepository(string worktree, string marker)
    {
        string source = _sandbox.Combine("nested-" + marker);
        Directory.CreateDirectory(source);
        _sandbox.Git(source, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(source, ".gitattributes"), "* filter=nested\n");
        File.WriteAllText(Path.Combine(source, "a.txt"), "one\n");
        _sandbox.Commit(source, "nested");
        _sandbox.Git(source, "config", "filter.nested.clean", _sandbox.MarkerScript(marker));
        _sandbox.Git(source, "config", "filter.nested.required", "true");
        string sub = Path.Combine(worktree, "sub");
        Directory.CreateDirectory(sub);
        Directory.Move(Path.Combine(source, ".git"), Path.Combine(worktree, ".x"));
        File.WriteAllText(Path.Combine(sub, ".git"), "gitdir: ../.x\n");
        _sandbox.Git(sub, "config", "core.worktree", sub);
        File.Copy(Path.Combine(source, ".gitattributes"), Path.Combine(sub, ".gitattributes"));
        File.WriteAllText(Path.Combine(sub, "a.txt"), "two\n");
    }

    /// <summary>h1: <c>core.hooksPath</c> to a folder with a post-checkout hook. (An include is refused outright: the test above.)</summary>
    private string HostileWithHooksPath()
    {
        string repository = Planted("h1");
        string hooks = Path.Combine(repository, ".hk");
        Directory.CreateDirectory(hooks);
        _sandbox.MarkerScript("hookspath-post-checkout", Path.Combine(hooks, "post-checkout"));
        _sandbox.Git(repository, "config", "core.hooksPath", hooks);
        return repository;
    }

    /// <summary>h2: a hook in <c>.git/hooks</c> and <c>core.fsmonitor</c> in the repository's own config.</summary>
    private string HostileWithGitHooks()
    {
        string repository = Planted("h2");
        _sandbox.MarkerScript("githooks-post-checkout", Path.Combine(repository, ".git", "hooks", "post-checkout"));
        _sandbox.Git(repository, "config", "core.fsmonitor", _sandbox.MarkerScript("fsmonitor"));
        return repository;
    }

    /// <summary>Both: a required filter driver named by a committed <c>.gitattributes</c>, recursion, gc, a transport program and aliases.</summary>
    private string Planted(string name)
    {
        string repository = _sandbox.Repository(name);
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "* filter=evil\n");
        File.WriteAllText(Path.Combine(repository, ".gitmodules"), "[submodule \"sub\"]\n\tpath = sub\n\turl = ./sub\n");
        string head = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        _sandbox.Git(repository, "update-index", "--add", "--cacheinfo", "160000," + head + ",sub");
        _sandbox.Git(repository, "add", ".gitattributes", ".gitmodules");

        // Not Commit (add -A): with no sub folder on disk it would stage the gitlink's removal.
        _sandbox.Git(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit", "-q", "-m", "attributes and a submodule");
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
