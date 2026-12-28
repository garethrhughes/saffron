using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// What a thread's commit, push, credential fill and worktree removal run is looked for in every folder of the repository an agent can
/// write: the thread's own worktree, the project's checkout and any other worktree, each of which another thread may be working in.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class OtherTreesTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private sealed record Set(string Checkout, string Bare, WorktreeRecord Mine, WorktreeRecord Other, CommitPlace Place, GitTool Tool);

    /// <summary>A repository with a remote and two threads' worktrees; the first has a change to commit.</summary>
    private async Task<Set> MadeAsync(string? gitFolder = null)
    {
        string checkout = _sandbox.Repository();
        string common = Path.Combine(checkout, ".git");
        if (gitFolder is not null)
        {
            Directory.Move(common, gitFolder);
            File.WriteAllText(common, "gitdir: " + gitFolder + "\n");
            common = gitFolder;
        }

        string bare = _sandbox.Combine("remote.git");
        _sandbox.Git(checkout, "init", "-q", "--bare", bare);
        _sandbox.Git(checkout, "remote", "add", "origin", bare);
        _sandbox.Git(checkout, "config", "--global", "user.name", "Ada Example");
        _sandbox.Git(checkout, "config", "--global", "user.email", "ada@example.invalid");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(checkout, Token)).ShouldBeOfType<Repository>().Facts;
        WorktreeRecord mine = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("t1"), "saffron/a-000001", "refs/heads/main", Token) with { Checkout = checkout };
        WorktreeRecord other = await tool.AddWorktreeAsync(facts, "t2", _sandbox.Combine("t2"), "saffron/b-000002", "refs/heads/main", Token) with { Checkout = checkout };
        File.WriteAllText(Path.Combine(mine.Path, "a.dat"), "one\n");
        File.WriteAllText(Path.Combine(mine.Path, ".gitattributes"), "*.dat filter=mine\n");
        CommitPlace place = new(mine.Path, Path.Combine(common, "worktrees", "t1"), common, mine.Branch) { Checkout = checkout };
        return new Set(checkout, bare, mine, other, place, tool);
    }

    private static Task<GitCommitOutcome> CommitAsync(Set set, CommitOptions options) =>
        set.Tool.CommitAsync(set.Place, [Encoding.UTF8.GetBytes("a.dat"), Encoding.UTF8.GetBytes(".gitattributes")], "Change", options, Token);

    [Theory]
    [InlineData("checkout", "filter.mine.clean")]
    [InlineData("other", "filter.mine.clean")]
    [InlineData("checkout", "credential.helper")]
    [InlineData("other", "gpg.program")]
    public async Task A_program_in_the_checkout_or_another_worktree_refuses_the_commit_the_push_and_the_fill(string where, string key)
    {
        Set set = await MadeAsync();
        string program = _sandbox.MarkerScript("filter-other", Path.Combine(where == "checkout" ? set.Checkout : set.Other.Path, "tools", "x.sh"));
        _sandbox.Git(set.Checkout, "config", "--global", key, program);

        await RefusedEverywhereAsync(set, "program_in_tree", key, commits: key == "credential.helper");
    }

    [Fact]
    public async Task The_checkout_of_a_worktree_is_found_from_its_git_folder_when_none_is_named()
    {
        Set set = await MadeAsync();

        AgentTrees.Of(set.Place with { Checkout = null }).Contains(Path.Combine(set.Checkout, "x.sh")).ShouldBeTrue();
    }

    /// <summary>ADR 0075, amendment 4: the user's git configuration is then a file of the checkout, which a thread of another placement can write.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_project_that_is_the_home_folder_can_commit_from_neither_the_checkout_nor_a_worktree(bool inWorktree)
    {
        string home = _sandbox.Home;
        _sandbox.Repository("home");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(home, Token)).ShouldBeOfType<Repository>().Facts;
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("t1"), "saffron/a-000001", "refs/heads/main", Token);

        // Once their settings are there, no new worktree is made (SettingsInProjectTests), but this one stays.
        _sandbox.Git(home, "config", "--global", "user.name", "Ada Example");
        _sandbox.Git(home, "config", "--global", "user.email", "ada@example.invalid");
        string common = Path.Combine(home, ".git");
        CommitPlace place = inWorktree ? new(made.Path, Path.Combine(common, "worktrees", "t1"), common, made.Branch) { Checkout = home } : new(home, common, common, "main");
        File.WriteAllText(Path.Combine(place.WorkTree, "a.txt"), "one\n");

        GitCommitOutcome outcome = await tool.CommitAsync(place, [Encoding.UTF8.GetBytes("a.txt")], "Change", new CommitOptions(RunHooks: false), Token);

        outcome.ShouldBeOfType<GitCommitRefused>().Code.ShouldBe(CommitCodes.ConfigurationInTree);
    }

    /// <summary>What the refusal of the home folder suggests instead.</summary>
    [Fact]
    public async Task A_repository_of_its_own_inside_a_home_folder_that_is_one_too_can_commit()
    {
        string home = _sandbox.Home;
        _sandbox.Git(home, "config", "--global", "user.name", "Ada Example");
        _sandbox.Git(home, "config", "--global", "user.email", "ada@example.invalid");
        _sandbox.Git(home, "init", "-q", "-b", "main");
        string inside = Path.Combine(home, "work");
        _sandbox.Git(home, "init", "-q", "-b", "main", inside);
        _sandbox.Git(inside, "commit", "-q", "--allow-empty", "-m", "first");
        string git = Path.Combine(inside, ".git");
        File.WriteAllText(Path.Combine(inside, "a.txt"), "one\n");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(new CommitPlace(inside, git, git, "main"), [Encoding.UTF8.GetBytes("a.txt")], "Change", new CommitOptions(RunHooks: false), Token);

        outcome.ShouldBeOfType<GitCommitMade>();
    }

    [Fact]
    public async Task A_program_in_the_checkout_of_a_repository_whose_git_folder_is_elsewhere_refuses_them_too()
    {
        Set set = await MadeAsync(gitFolder: _sandbox.Combine("git-folder"));
        _sandbox.Git(set.Checkout, "config", "--global", "filter.mine.clean", _sandbox.MarkerScript("filter-other", Path.Combine(set.Checkout, "tools", "x.sh")));

        await RefusedEverywhereAsync(set, "program_in_tree", "filter.mine.clean");
    }

    [Fact]
    public async Task A_configuration_file_the_user_includes_from_the_checkout_refuses_them()
    {
        Set set = await MadeAsync();
        File.WriteAllText(Path.Combine(set.Checkout, "team.gitconfig"), "[core]\n\tabbrev = 12\n");
        _sandbox.Git(set.Checkout, "config", "--global", "include.path", Path.Combine(set.Checkout, "team.gitconfig"));

        await RefusedEverywhereAsync(set, "configuration_in_tree");
    }

    private async Task RefusedEverywhereAsync(Set set, string code, string? setting = null, bool commits = false)
    {
        GitCommitOutcome commit = await CommitAsync(set, new CommitOptions(RunHooks: false));
        if (commits)
        {
            // A commit runs no credential helper.
            commit.ShouldBeOfType<GitCommitMade>();
        }
        else
        {
            commit.ShouldBe(new GitCommitRefused(code, Reason: null) { Setting = setting });
        }

        (await set.Tool.ReadPushDestinationAsync(set.Place, Token)).ShouldBe(new PushDestinationUnavailable(code) { Setting = setting });
        (await set.Tool.FillCredentialAsync(set.Place, new CredentialRequest("example.invalid", "a/b.git"), quiet: false, Token))
            .ShouldBe(new CredentialNotFound(CredentialCodes.RepositoryUnsupported));
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_push_to_a_folder_in_the_checkout_is_refused()
    {
        Set set = await MadeAsync();
        string inner = Path.Combine(set.Checkout, "inner.git");
        _sandbox.Git(set.Checkout, "init", "-q", "--bare", inner);
        _sandbox.Git(set.Checkout, "remote", "set-url", "origin", inner);

        (await set.Tool.ReadPushDestinationAsync(set.Place, Token)).ShouldBe(new PushDestinationUnavailable(PushUnavailableCodes.RepositoryUnsupported));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_hooks_folder_in_the_checkout_runs_only_as_it_was_when_the_thread_started(bool changed)
    {
        Set set = await MadeAsync();
        string hooks = Path.Combine(set.Checkout, ".githooks");
        _sandbox.MarkerScript("hook", Path.Combine(hooks, "pre-commit"));
        _sandbox.Git(set.Checkout, "config", "core.hooksPath", hooks);
        HooksFacts start = await set.Tool.ReadHooksAsync(set.Place, Token);
        if (changed)
        {
            _sandbox.MarkerScript("planted", Path.Combine(hooks, "pre-commit"));
        }

        GitCommitOutcome outcome = await CommitAsync(set, new CommitOptions(RunHooks: true, start.Fingerprint));

        start.Fingerprint.ShouldNotBeNull().ShouldNotBe(HooksFacts.Outside);
        (outcome is GitCommitMade, (outcome as GitCommitRefused)?.Code).ShouldBe((!changed, changed ? CommitCodes.HooksChanged : null));
        _sandbox.MarkersLeft().ShouldBe(changed ? [] : ["hook"]);
    }

    [Fact]
    public async Task A_hooks_folder_in_the_checkout_is_checked_before_a_push_too()
    {
        Set set = await MadeAsync();
        string hooks = Path.Combine(set.Checkout, ".githooks");
        _sandbox.MarkerScript("hook", Path.Combine(hooks, "pre-push"));
        _sandbox.Git(set.Checkout, "config", "core.hooksPath", hooks);
        PushDestination destination = (await set.Tool.ReadPushDestinationAsync(set.Place, Token)).ShouldBeOfType<PushDestinationFound>().Destination;

        GitPushOutcome outcome = await set.Tool.PushAsync(set.Place, destination, new PushOptions(RunHooks: true, HooksFacts.Outside), Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.HooksChanged, Reason: null) { CanLeaveHooksOut = true });
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_git_hook_that_is_a_link_into_the_checkout_runs_only_as_it_was(bool wholeFolder)
    {
        Set set = await MadeAsync();
        string scripts = Path.Combine(set.Checkout, "scripts");
        _sandbox.MarkerScript("hook", Path.Combine(scripts, "pre-commit"));
        string hooks = Path.Combine(set.Checkout, ".git", "hooks");
        if (wholeFolder)
        {
            Directory.Delete(hooks, recursive: true);
            File.CreateSymbolicLink(hooks, scripts);
        }
        else
        {
            File.CreateSymbolicLink(Path.Combine(hooks, "pre-commit"), "../../scripts/pre-commit");
        }

        string? start = (await set.Tool.ReadHooksAsync(set.Place, Token)).Fingerprint;
        _sandbox.MarkerScript("planted", Path.Combine(scripts, "pre-commit"));
        (await CommitAsync(set, new CommitOptions(RunHooks: true, start))).ShouldBe(new GitCommitRefused(CommitCodes.HooksChanged, Reason: null) { CanLeaveHooksOut = true });
        _sandbox.MarkerScript("hook", Path.Combine(scripts, "pre-commit"));

        (await CommitAsync(set, new CommitOptions(RunHooks: true, start))).ShouldBeOfType<GitCommitMade>();

        _sandbox.MarkersLeft().ShouldBe(["hook"]);
    }

    [Fact]
    public async Task A_worktree_kept_inside_a_bare_repositorys_folder_is_a_folder_an_agent_can_write()
    {
        Set set = await MadeAsync();
        string own = Path.Combine(set.Bare, "own");
        _sandbox.Git(set.Checkout, "push", "-q", "origin", "main");
        _sandbox.Git(set.Bare, "worktree", "add", "-q", own, "main");

        AgentTrees trees = AgentTrees.Of(new CommitPlace(own, Path.Combine(set.Bare, "worktrees", "own"), set.Bare, "main"));

        (trees.Contains(Path.Combine(own, "x.sh")), trees.Contains(Path.Combine(set.Bare, "hooks", "x"))).ShouldBe((true, false));
    }

    [Fact]
    public async Task A_hooks_path_that_is_the_checkout_itself_refuses_the_commit()
    {
        Set set = await MadeAsync();
        _sandbox.Git(set.Checkout, "config", "core.hooksPath", set.Checkout);

        (await CommitAsync(set, new CommitOptions(RunHooks: true, "sha256:any"))).ShouldBe(new GitCommitRefused(CommitCodes.RepositoryUnsupported, Reason: null));
    }

    [Fact]
    public async Task Removing_a_worktree_looks_for_the_users_hooks_in_the_other_worktrees_and_a_checkout_git_cannot_name()
    {
        Set set = await MadeAsync(gitFolder: _sandbox.Combine("git-folder"));
        _sandbox.Git(set.Checkout, "config", "--global", "hook.tx.command", Path.Combine(set.Other.Path, "hook.sh"));
        (await set.Tool.InspectAsync(set.Mine, Token)).RemovalRefused.ShouldBeTrue();
        _sandbox.Git(set.Checkout, "config", "--global", "hook.tx.command", Path.Combine(set.Checkout, "hook.sh"));

        (await set.Tool.RemoveAsync(set.Mine, deleteBranch: true, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.HooksReachTree));
        Directory.Exists(set.Mine.Path).ShouldBeTrue();
    }

    [Fact]
    public async Task Programs_and_hooks_outside_every_tree_still_run_and_the_commit_and_push_go()
    {
        Set set = await MadeAsync();
        // A file of the checkout named as a word of the command is not what git would open from the worktree.
        File.WriteAllText(Path.Combine(set.Checkout, "clean"), "#!/bin/sh\n");
        _sandbox.Git(set.Checkout, "config", "--global", "filter.mine.clean", _sandbox.MarkerScript("filter-user") + " clean");
        _sandbox.MarkerScript("hook", Path.Combine(set.Checkout, ".git", "hooks", "pre-commit"));

        (await CommitAsync(set, new CommitOptions(RunHooks: true, HooksFacts.Outside))).ShouldBeOfType<GitCommitMade>();
        PushDestination destination = (await set.Tool.ReadPushDestinationAsync(set.Place, Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        (await set.Tool.PushAsync(set.Place, destination, new PushOptions(RunHooks: false), Token)).ShouldBeOfType<GitPushed>();

        _sandbox.MarkersLeft().ShouldBe(["filter-user", "hook"]);
    }
}
