using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Issue #48 (infosec over feature 0035, R-086): git 2.54 runs hooks defined in the user's configuration at any ref update, so making and
/// removing a worktree, its checkout (<c>reset --hard</c>) and its branch's deletion could run one that reaches into a folder an agent can
/// write. Each is refused before git is asked to change anything. The git these tests run may have no configuration hooks (2.53 has not):
/// what is tested is Saffron's reading of the keys, its refusal, and that nothing is left half done. That a hook does or does not really
/// run is <see cref="RunningConfigHookTests"/>'s.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class WorktreeHookTests : IDisposable
{
    private const string Branch = "saffron/h-000001";

    private static readonly string[] Changing = ["worktree", "reset", "branch", "update-ref"];

    private readonly GitSandbox _sandbox = new();
    private readonly List<(string Subcommand, IReadOnlyDictionary<string, string> Environment)> _started = [];

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private Task<GitTool> ToolAsync() => _sandbox.ToolAsync(change: options => options with
    {
        Starting = (arguments, environment) => _started.Add((GitCommands.Subcommand(arguments) ?? string.Empty, environment)),
    });

    private void Hook(string command, string file = ".gitconfig") =>
        File.AppendAllText(Path.Combine(_sandbox.Home, file), $"[hook \"tx\"]\n\tcommand = {command}\n\tevent = reference-transaction\n");

    private async Task<(GitTool Tool, RepositoryFacts Facts, string Path)> ReadyAsync()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await ToolAsync();
        return (tool, (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts, _sandbox.Combine("wt"));
    }

    private async Task<(GitTool Tool, WorktreeRecord Made, string Repository)> MadeAsync()
    {
        (GitTool tool, RepositoryFacts facts, string path) = await ReadyAsync();
        return (tool, await tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token), facts.TopLevel);
    }

    private string ListedBranches(string repository) => _sandbox.Git(repository, "branch", "--list", Branch).Trim('\n', ' ', '+', '*');

    // Making one.

    [Theory]
    [InlineData("./scripts/hook.sh")]
    [InlineData("REPOSITORY/scripts/hook.sh")]
    [InlineData("WORKTREE/scripts/hook.sh")]
    public async Task A_hook_that_reaches_the_checkout_or_the_new_worktree_refuses_it_with_nothing_made(string command)
    {
        (GitTool tool, RepositoryFacts facts, string path) = await ReadyAsync();
        Hook(command.Replace("REPOSITORY", facts.TopLevel, StringComparison.Ordinal).Replace("WORKTREE", path, StringComparison.Ordinal));
        _started.Clear();

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token));

        refused.Code.ShouldBe(WorktreeCodes.HooksReachTree);
        (Directory.Exists(path), Directory.Exists(Path.Combine(facts.CommonDirectory, "worktrees")), ListedBranches(facts.TopLevel)).ShouldBe((false, false, ""));
        _started.Select(call => call.Subcommand).ShouldNotContain(subcommand => Changing.Contains(subcommand));
    }

    [Fact]
    public async Task A_hook_only_the_new_worktrees_configuration_shows_refuses_the_checkout_and_leaves_nothing()
    {
        // A conditional include of the user's own is read only where its folder matches: from inside the worktree, not before it is there.
        (GitTool tool, RepositoryFacts facts, string path) = await ReadyAsync();
        Hook(Path.Combine(facts.TopLevel, "hook.sh"), "worktrees.gitconfig");
        File.AppendAllText(Path.Combine(_sandbox.Home, ".gitconfig"), $"[includeIf \"gitdir:{facts.CommonDirectory}/worktrees/\"]\n\tpath = worktrees.gitconfig\n");
        _started.Clear();

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token));

        refused.Code.ShouldBe(WorktreeCodes.HooksReachTree);
        (Directory.Exists(path), ListedBranches(facts.TopLevel)).ShouldBe((false, ""));
        _started.Select(call => call.Subcommand).ShouldNotContain("reset");
    }

    [Theory]
    [InlineData("/usr/bin/true")]
    [InlineData("npm run lint")]
    public async Task A_hook_outside_both_lets_a_worktree_be_made_and_removed(string command)
    {
        // The user's own npm, outside both folders: from git 2.54 the hook really runs.
        string own = _sandbox.Combine("own-bin");
        _sandbox.MarkerScript("npm", Path.Combine(own, "npm"));
        (_, RepositoryFacts facts, string path) = await ReadyAsync();
        string repository = facts.TopLevel;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = own + ":" + _sandbox.PathValue, ["HOME"] = _sandbox.Home },
        });
        Hook(command);
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token);

        (await tool.InspectAsync(made, Token)).RemovalRefused.ShouldBeFalse();
        (await tool.RemoveAsync(made, deleteBranch: true, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, Code: null));
        ListedBranches(repository).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_preflight_canary_is_made_whatever_the_users_hooks_are()
    {
        // Its repository holds only what Saffron planted; a refusal there would block the CLI for a hook that is no danger yet.
        Hook("./scripts/hook.sh");
        string repository = _sandbox.Combine("canary", "repo");
        Directory.CreateDirectory(repository);
        File.WriteAllText(Path.Combine(repository, "a.txt"), "planted\n");
        GitTool tool = await ToolAsync();
        _started.Clear();

        (await CanaryRepository.Maker(tool)(repository, _sandbox.Combine("canary", "wt"), "saffron-canary", Token)).ShouldBeTrue();

        // Whatever git this is: no call of it reads a configuration that could name a hook.
        _started.Select(call => call.Subcommand).ShouldContain("reset");
        _started.ShouldAllBe(call => call.Environment.GetValueOrDefault("GIT_CONFIG_GLOBAL") == "/dev/null" && call.Environment.GetValueOrDefault("GIT_CONFIG_NOSYSTEM") == "1");
    }

    // Removing one.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_hook_that_reaches_a_folder_an_agent_can_write_refuses_the_removal_and_everything_stays(bool clean)
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        File.WriteAllText(Path.Combine(repository, ".git", "info", "exclude"), "*.log\n");
        File.WriteAllText(Path.Combine(made.Path, "build.log"), "ignored\n");
        Hook(Path.Combine(clean ? made.Path : repository, "hook.sh"));
        _started.Clear();

        GitOutcome outcome = clean ? await tool.RemoveCleanAsync(made, Token) : await tool.RemoveAsync(made, deleteBranch: true, Token);

        outcome.ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.HooksReachTree));
        (File.Exists(Path.Combine(made.Path, "build.log")), ListedBranches(repository)).ShouldBe((true, Branch));
        _sandbox.Git(repository, "worktree", "list", "--porcelain").ShouldContain("locked " + GitCommands.LockReason);
        _started.Select(call => call.Subcommand).ShouldNotContain(subcommand => Changing.Contains(subcommand));
        (await tool.InspectAsync(made, Token)).RemovalRefused.ShouldBeTrue();
    }

    // A hook that only one of the two configurations read shows, and one that comes between them.

    /// <summary>The hook in a file the user's configuration includes only for one git folder: <c>gitdir:</c> without a last slash matches that folder alone.</summary>
    private void HookFor(string gitFolder, string command)
    {
        Hook(command, "conditional");
        File.AppendAllText(Path.Combine(_sandbox.Home, ".gitconfig"), $"[includeIf \"gitdir:{gitFolder}\"]\n\tpath = conditional\n");
    }

    [Theory]
    [InlineData(".git")]
    [InlineData(".git/worktrees/wt")]
    public async Task Each_of_the_clean_removals_two_looks_refuses_a_hook_that_it_alone_sees(string gitFolder)
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        HookFor(Path.Combine(repository, gitFolder), Path.Combine(repository, "hook.sh"));

        (await tool.RemoveCleanAsync(made, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.HooksReachTree));

        Directory.Exists(made.Path).ShouldBeTrue();
    }

    [Fact]
    public async Task A_hook_that_comes_while_the_worktree_is_made_refuses_it_and_leaves_what_git_made()
    {
        // The clean-up is refused too, by the same hook: the caller keeps its record of the folder and tries again (the engine's tests).
        // It comes once git has made the worktree, as Saffron starts its second look: earlier, a git that has such hooks would run it itself.
        (_, RepositoryFacts facts, string path) = await ReadyAsync();
        bool isMade = false;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            Starting = (arguments, _) =>
            {
                string? subcommand = GitCommands.Subcommand(arguments);
                if (isMade && subcommand == "config")
                {
                    isMade = false;
                    Directory.Exists(path).ShouldBeTrue();
                    Hook(Path.Combine(facts.TopLevel, "hook.sh"));
                }

                isMade |= subcommand == "worktree";
            },
        });

        (await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token))).Code.ShouldBe(WorktreeCodes.HooksReachTree);

        Directory.Exists(path).ShouldBeTrue();
    }

    // Filters: a checkout runs smudge, a look for changes and a clean removal run clean, and each runs process.

    private void Filter(string variable, string command) =>
        File.AppendAllText(Path.Combine(_sandbox.Home, ".gitconfig"), $"[filter \"mine\"]\n\t{variable} = {command}\n");

    /// <summary>A repository whose committed attributes put its files through the filter.</summary>
    private async Task<(GitTool Tool, RepositoryFacts Facts, string Path)> FilteredAsync()
    {
        (GitTool tool, RepositoryFacts facts, string path) = await ReadyAsync();
        File.WriteAllText(Path.Combine(facts.TopLevel, ".gitattributes"), "*.dat filter=mine\n");
        File.WriteAllText(Path.Combine(facts.TopLevel, "a.dat"), "one\n");
        _sandbox.Commit(facts.TopLevel, "filtered");
        return (tool, facts, path);
    }

    private string Planted(string folder) => _sandbox.MarkerScript("filter-tree", Path.Combine(folder, "tools", "filter.sh"));

    [Theory]
    [InlineData("smudge")]
    [InlineData("process")]
    public async Task A_filter_in_the_checkout_refuses_the_new_worktree_with_nothing_made(string variable)
    {
        (GitTool tool, RepositoryFacts facts, string path) = await FilteredAsync();
        Filter(variable, Planted(facts.TopLevel));

        (await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token))).Code.ShouldBe(WorktreeCodes.FiltersReachTree);

        (Directory.Exists(path), ListedBranches(facts.TopLevel), _sandbox.MarkersLeft().Count).ShouldBe((false, "", 0));
    }

    /// <summary>git-lfs, fetching a file it does not have, runs these; without such a filter a checkout runs neither.</summary>
    [Theory]
    [InlineData("core.sshCommand", "smudge", "PLANTED -x", true)]
    [InlineData("core.askPass", "process", "PLANTED", true)]
    [InlineData("core.sshCommand", "smudge", "python3 -m x", true)]
    [InlineData("core.sshCommand", "smudge", "ssh -i ~/.ssh/work", false)]
    [InlineData("core.sshCommand", "clean", "PLANTED", false)]
    public async Task What_a_checkouts_filter_uses_to_reach_a_server_is_looked_at_too(string key, string variable, string value, bool isRefused)
    {
        (GitTool tool, RepositoryFacts facts, string path) = await FilteredAsync();
        Filter(variable, variable == "smudge" ? "cat" : _sandbox.MarkerScript("filter-user"));
        _sandbox.Git(facts.TopLevel, "config", "--global", key, value.Replace("PLANTED", Planted(facts.TopLevel), StringComparison.Ordinal));

        Task<WorktreeRecord> making = tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token);

        if (isRefused)
        {
            (await Should.ThrowAsync<GitOperationException>(() => making)).Code.ShouldBe(WorktreeCodes.FiltersReachTree);
        }
        else
        {
            await making;
        }

        (Directory.Exists(path), _sandbox.MarkersLeft().Count).ShouldBe((!isRefused, 0));
    }

    [Fact]
    public async Task A_clean_filter_a_checkout_never_runs_does_not_refuse_the_new_worktree()
    {
        // nbstripout's own installer writes these two.
        (GitTool tool, RepositoryFacts facts, string path) = await FilteredAsync();
        Filter("clean", "python3 -m nbstripout");
        Filter("smudge", "cat");

        await tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token);

        File.ReadAllText(Path.Combine(path, "a.dat")).ShouldBe("one\n");
    }

    [Fact]
    public async Task A_smudge_program_only_found_in_a_folder_left_out_of_the_path_refuses_the_new_worktree_and_says_so()
    {
        (_, RepositoryFacts facts, string path) = await FilteredAsync();
        Planted(facts.TopLevel);
        Filter("smudge", "filter.sh");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = Path.Combine(facts.TopLevel, "tools") + ":" + _sandbox.PathValue, ["HOME"] = _sandbox.Home },
        });

        (await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token))).Code.ShouldBe(WorktreeCodes.ProgramLeftOut);

        (Directory.Exists(path), _sandbox.MarkersLeft().Count).ShouldBe((false, 0));
    }

    [Theory]
    [InlineData("clean", "checkout")]
    [InlineData("process", "checkout")]
    [InlineData("clean", "worktree")]
    [InlineData("clean", "module")]
    [InlineData("clean", "file")]
    public async Task A_filter_an_agent_could_change_leaves_a_worktrees_changes_unchecked_and_keeps_it(string variable, string where)
    {
        (GitTool tool, RepositoryFacts facts, string path) = await FilteredAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token);
        File.WriteAllText(Path.Combine(path, "a.dat"), "two\n");
        if (where == "file")
        {
            // The program is the user's; the file that names it is in the project, where the name can be changed.
            string file = Path.Combine(facts.TopLevel, "team.gitconfig");
            File.WriteAllText(file, $"[filter \"mine\"]\n\tclean = {_sandbox.MarkerScript("filter-user")}\n");
            _sandbox.Git(facts.TopLevel, "config", "--global", "include.path", file);
        }
        else
        {
            Filter(variable, where == "module" ? "python3 -m tidy" : Planted(where == "checkout" ? facts.TopLevel : path));
        }

        WorktreeFacts looked = await tool.InspectAsync(made, Token);
        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        (looked.ChangesChecked, looked.FiltersReachTree, looked.UncommittedChanges, looked.RemovalRefused).ShouldBe((false, true, 0, false));
        outcome.ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.FiltersReachTree));
        (Directory.Exists(path), _sandbox.MarkersLeft().Count).ShouldBe((true, 0));

        // The user's own delete forces, and runs no filter.
        (await tool.RemoveAsync(made, deleteBranch: true, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, Code: null));
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(".git")]
    [InlineData(".git/worktrees/wt")]
    public async Task Each_look_sees_a_filter_that_it_alone_is_shown(string gitFolder)
    {
        (GitTool tool, RepositoryFacts facts, string path) = await FilteredAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token);
        File.WriteAllText(Path.Combine(_sandbox.Home, "conditional"), $"[filter \"mine\"]\n\tclean = {Planted(facts.TopLevel)}\n");
        File.AppendAllText(Path.Combine(_sandbox.Home, ".gitconfig"), $"[includeIf \"gitdir:{Path.Combine(facts.TopLevel, gitFolder)}\"]\n\tpath = conditional\n");

        (await tool.InspectAsync(made, Token)).FiltersReachTree.ShouldBeTrue();
        (await tool.RemoveCleanAsync(made, Token)).Code.ShouldBe(WorktreeCodes.FiltersReachTree);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    /// <summary>A look for changes fetches nothing: only a checkout may.</summary>
    [Fact]
    public async Task A_look_for_changes_passes_over_what_only_a_checkout_uses()
    {
        (GitTool tool, RepositoryFacts facts, string path) = await FilteredAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token);
        Filter("clean", "cat");
        _sandbox.Git(facts.TopLevel, "config", "--global", "core.sshCommand", Planted(facts.TopLevel));

        (await tool.InspectAsync(made, Token)).FiltersReachTree.ShouldBeFalse();
    }

    [Fact]
    public async Task The_deletion_of_a_branch_is_given_no_folder_of_the_path_an_agent_can_write()
    {
        (_, RepositoryFacts facts, string path) = await ReadyAsync();
        List<string> paths = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = Path.Combine(facts.TopLevel, "bin") + ":" + _sandbox.PathValue, ["HOME"] = _sandbox.Home },
            Starting = (arguments, environment) =>
            {
                if (GitCommands.Subcommand(arguments) == "branch")
                {
                    paths.Add(environment["PATH"]);
                }
            },
        });
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token);

        (await tool.RemoveAsync(made, deleteBranch: true, Token)).BranchDeleted.ShouldBeTrue();

        paths.ShouldBe([_sandbox.PathValue]);
    }

    [Fact]
    public async Task The_users_own_filter_still_runs_in_a_checkout_a_look_and_a_clean_removal()
    {
        (GitTool tool, RepositoryFacts facts, string path) = await FilteredAsync();
        Filter("clean", _sandbox.MarkerScript("filter-clean"));
        Filter("smudge", _sandbox.MarkerScript("filter-smudge"));

        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", path, Branch, "refs/heads/main", Token);
        File.WriteAllText(Path.Combine(path, "a.dat"), "one\n");
        WorktreeFacts looked = await tool.InspectAsync(made, Token);
        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        (looked.ChangesChecked, looked.UncommittedChanges, outcome.WorktreeRemoved).ShouldBe((true, 0, true));
        _sandbox.MarkersLeft().ShouldBe(["filter-clean", "filter-smudge"]);
    }

    [Fact]
    public async Task A_snapshot_and_its_diff_run_no_filter_of_the_users()
    {
        (GitTool tool, RepositoryFacts facts, _) = await FilteredAsync();
        Filter("clean", Planted(facts.TopLevel));
        Filter("process", Planted(facts.TopLevel));
        SnapshotPlace place = _sandbox.Place(facts.TopLevel);
        File.WriteAllText(Path.Combine(facts.TopLevel, "a.dat"), "two\n");

        await GitSandbox.SnapshotAsync(tool, place, 1);
        await tool.CaptureTreeAsync(place, Token);

        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    // update-ref: only ever in the thread's own snapshot store.

    [Fact]
    public async Task A_snapshots_ref_update_reads_none_of_the_users_configuration_so_their_hook_cannot_fire()
    {
        string repository = _sandbox.Repository();
        Hook("./scripts/hook.sh");
        GitTool tool = await ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);

        await GitSandbox.SnapshotAsync(tool, place, 1);
        await tool.PruneSnapshotRefsAsync(place, new HashSet<int>(), Token);

        (string, string)[] read = [.. _started.Where(call => call.Subcommand == "update-ref").Select(call => (call.Environment["GIT_CONFIG_GLOBAL"], call.Environment["GIT_CONFIG_NOSYSTEM"]))];
        read.ShouldBe([("/dev/null", "1"), ("/dev/null", "1")]);
    }

    [Fact]
    public async Task A_hook_in_a_snapshot_stores_own_configuration_refuses_its_ref_update()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        TreeCapture capture = await tool.CaptureTreeAsync(place, Token);
        _sandbox.StoreGit(place, "config", "hook.tx.command", "/usr/bin/true");
        _started.Clear();

        GitOperationException refused = await Should.ThrowAsync<GitOperationException>(
            () => tool.WriteSnapshotAsync(place, 1, SnapshotKinds.Baseline, capture.Tree, parent: null, DateTimeOffset.UnixEpoch, Token));

        refused.Code.ShouldBe(SnapshotCodes.StoreChanged);
        _started.Select(call => call.Subcommand).ShouldNotContain("update-ref");
    }
}
