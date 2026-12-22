using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Issue #48 (infosec over feature 0035, R-086): git 2.54 runs hooks defined in the user's configuration at any ref update, so making and
/// removing a worktree, its checkout (<c>reset --hard</c>) and its branch's deletion could run one that reaches into a folder an agent can
/// write. Each is refused before git is asked to change anything. The git these tests run may have no configuration hooks (2.53 has not):
/// what is tested is Saffron's reading of the keys, its refusal, and that nothing is left half done.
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
        Hook(command);
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();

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

        (await CanaryRepository.Maker(tool)(repository, _sandbox.Combine("canary", "wt"), "saffron-canary", Token)).ShouldBeTrue();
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
