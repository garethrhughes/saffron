using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0004, sections 3.4, 4.1 and 4.5 against real git (AC-2, AC-6, AC-7).</summary>
[HostOnly(HostNeed.RealGit)]
public sealed class GitToolTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    [Fact]
    public async Task Git_is_found_and_its_version_is_read()
    {
        GitTool tool = await _sandbox.ToolAsync();

        tool.Availability.Status.ShouldBe(GitStatus.Found);
        GitRuntime.ParseVersion("git version " + tool.Availability.Version).ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(GitRuntime.Floor);
    }

    [Fact]
    public async Task A_project_at_a_subfolder_is_probed_with_its_top_level_and_relative_folder()
    {
        string repository = _sandbox.Repository();
        Directory.CreateDirectory(Path.Combine(repository, "src", "app"));
        GitTool tool = await _sandbox.ToolAsync();

        ProbeResult result = await tool.ProbeAsync(Path.Combine(repository, "src", "app"), Token);

        RepositoryFacts facts = result.ShouldBeOfType<Repository>().Facts;
        facts.ShouldBe(new RepositoryFacts(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), "src/app", "main", HooksInsideTree: null));
    }

    [Fact]
    public async Task A_committed_file_is_read_as_the_last_commit_holds_it_not_as_it_is_now()
    {
        // Feature 0026, round 3 (infosec R2-1): what HEAD holds, so an uncommitted edit earns nothing.
        string repository = _sandbox.Repository();
        Directory.CreateDirectory(Path.Combine(repository, ".saffron"));
        File.WriteAllText(Path.Combine(repository, ".saffron", "commands.yml"), "check: make\n");
        _sandbox.Commit(repository, "commands");
        File.WriteAllText(Path.Combine(repository, ".saffron", "commands.yml"), "check: rm -rf x\n");
        GitTool tool = await _sandbox.ToolAsync();

        CommittedFile read = await tool.ReadCommittedFileAsync(Place(repository), ".saffron/commands.yml", 1024, Token);

        System.Text.Encoding.UTF8.GetString(read.Bytes.ShouldNotBeNull()).ShouldBe("check: make\n");
    }

    [Fact]
    public async Task A_file_the_last_commit_does_not_hold_reads_as_none()
    {
        string repository = _sandbox.Repository();
        Directory.CreateDirectory(Path.Combine(repository, ".saffron"));
        File.WriteAllText(Path.Combine(repository, ".saffron", "commands.yml"), "check: make\n");
        GitTool tool = await _sandbox.ToolAsync();

        // Round 4: the last commit was read, and it does not hold the file.
        (await tool.ReadCommittedFileAsync(Place(repository), ".saffron/commands.yml", 1024, Token)).ShouldBe(new CommittedFile(HeadRead: true, Bytes: null));
    }

    [Fact]
    public async Task A_committed_file_over_the_limit_reads_as_none()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadCommittedFileAsync(Place(repository), "README.md", 3, Token)).Bytes.ShouldBeNull();
    }

    [Fact]
    public async Task A_repository_with_no_commit_has_no_committed_file()
    {
        string folder = _sandbox.Combine("empty");
        Directory.CreateDirectory(folder);
        _sandbox.Git(folder, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(folder, "README.md"), "hello\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ReadCommittedFileAsync(Place(folder), "README.md", 1024, Token)).ShouldBe(CommittedFile.NoCommit);
    }

    [Theory]
    [InlineData("./README.md")]
    [InlineData("sub/../README.md")]
    [InlineData("..")]
    [InlineData("sub//README.md")]
    [InlineData("")]
    [InlineData(":README.md")]
    [InlineData("sub\\README.md")]
    [InlineData("README.md\0")]
    public async Task A_committed_file_path_that_is_not_plain_reads_as_none_without_running_git(string path)
    {
        // Feature 0026, round 4 (infosec): git would resolve some of these (./ against its folder), so none is handed to it.
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        CommittedFile read = await tool.ReadCommittedFileAsync(Place(repository), path, 1024, Token);

        (read.Bytes, _sandbox.Logger.Lines.Count(line => line.Text.StartsWith("Git committed_file", StringComparison.Ordinal))).ShouldBe((null, 0));
    }

    [Fact]
    public async Task A_plain_committed_file_path_runs_git_once()
    {
        // The other side of the test above: a plain path is read, and the read is seen in the log.
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        await tool.ReadCommittedFileAsync(Place(repository), "README.md", 1024, Token);

        _sandbox.Logger.Lines.Count(line => line.Text.StartsWith("Git committed_file", StringComparison.Ordinal)).ShouldBe(1);
    }

    private static SnapshotPlace Place(string repository) =>
        new("t1", Path.Combine(repository, "store"), Path.Combine(repository, "index"), repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), string.Empty);

    [Fact]
    public async Task A_folder_that_is_not_a_repository_is_said_to_be_one()
    {
        string folder = _sandbox.Combine("plain");
        Directory.CreateDirectory(folder);
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ProbeAsync(folder, Token)).ShouldBe(new NotUsable(WorktreeUnavailable.NotARepository, GitTool.NotARepositoryCode));
    }

    [Fact]
    public async Task A_repository_with_no_commits_offers_no_worktree()
    {
        string folder = _sandbox.Combine("empty");
        Directory.CreateDirectory(folder);
        _sandbox.Git(folder, "init", "-q", "-b", "main");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ProbeAsync(folder, Token)).ShouldBe(new NotUsable(WorktreeUnavailable.NoCommits, GitTool.NoCommitsCode));
    }

    [Fact]
    public async Task A_bare_repository_is_unsupported()
    {
        string folder = _sandbox.Combine("bare.git");
        Directory.CreateDirectory(folder);
        _sandbox.Git(folder, "init", "-q", "--bare");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ProbeAsync(folder, Token)).ShouldBe(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, GitTool.BareCode));
    }

    [Fact]
    public async Task A_dubious_ownership_repository_is_unsupported()
    {
        string repository = _sandbox.Repository();
        // The probe reads the system configuration on purpose (a user's safe.directory is theirs to set); GitHub's runner
        // images set safe.directory=* there, which trusts every repository. The test is about git's own check, so the
        // system file is left out here (CI run 46993507914).
        GitTool tool = await _sandbox.ToolAsync(new Dictionary<string, string> { ["GIT_TEST_ASSUME_DIFFERENT_OWNER"] = "1", ["GIT_CONFIG_NOSYSTEM"] = "1" });

        (await tool.ProbeAsync(repository, Token)).ShouldBe(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, GitTool.DubiousOwnershipCode));
    }

    [Fact]
    public async Task A_repository_whose_config_sets_core_worktree_is_unsupported()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "config", "core.worktree", repository);
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ProbeAsync(repository, Token)).ShouldBe(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, GitTool.CoreWorktreeCode));
    }

    [Fact]
    public async Task A_hooks_folder_inside_the_tree_is_reported()
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "config", "core.hooksPath", ".husky");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts.HooksInsideTree.ShouldBe(".husky");
    }

    [Fact]
    public async Task Bases_are_local_then_remote_and_skip_the_remote_head()
    {
        string repository = _sandbox.Repository();
        string sha = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        _sandbox.Git(repository, "branch", "feature");
        _sandbox.Git(repository, "update-ref", "refs/remotes/origin/main", sha);
        _sandbox.Git(repository, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = ((Repository)await tool.ProbeAsync(repository, Token)).Facts;

        IReadOnlyList<BaseBranch> bases = await tool.ListBasesAsync(facts, Token);

        bases.Where(listed => !listed.IsRemote).Select(listed => listed.Name).Order(StringComparer.Ordinal).ShouldBe(["feature", "main"]);
        bases.Where(listed => listed.IsRemote).Select(listed => listed.Name).ShouldBe(["origin/main"]);
        bases.TakeWhile(listed => !listed.IsRemote).Count().ShouldBe(2);
    }

    [Fact]
    public async Task Each_base_carries_when_its_tip_was_committed()
    {
        // DQ-48: the base list shows each branch's age.
        string repository = _sandbox.Repository();
        long committed = long.Parse(_sandbox.Git(repository, "log", "-1", "--format=%ct").Trim(), System.Globalization.CultureInfo.InvariantCulture);
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = ((Repository)await tool.ProbeAsync(repository, Token)).Facts;

        IReadOnlyList<BaseBranch> bases = await tool.ListBasesAsync(facts, Token);

        bases.ShouldHaveSingleItem().CommittedAt.ShouldBe(DateTimeOffset.FromUnixTimeSeconds(committed));
    }

    [Fact]
    public async Task Adding_a_worktree_makes_the_branch_from_the_base_commit_and_locks_it()
    {
        string repository = _sandbox.Repository();
        string baseSha = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        _sandbox.Git(repository, "switch", "-q", "-c", "other");
        _sandbox.Commit(repository, "second");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = ((Repository)await tool.ProbeAsync(repository, Token)).Facts;
        string path = _sandbox.Combine("data", "worktrees", "p1", "t1");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", path, "saffron/tidy-0193a6", "refs/heads/main", Token);

        made.ShouldBe(new WorktreeRecord("t1", facts.CommonDirectory, path, "saffron/tidy-0193a6", baseSha) { Checkout = repository });
        File.ReadAllText(Path.Combine(path, "README.md")).ShouldBe("hello\n");
        _sandbox.Git(repository, "rev-parse", "saffron/tidy-0193a6").Trim().ShouldBe(baseSha);
        string list = _sandbox.Git(repository, "worktree", "list", "--porcelain");
        list.ShouldContain("worktree " + path + "\nHEAD " + baseSha + "\nbranch refs/heads/saffron/tidy-0193a6\nlocked " + GitCommands.LockReason + "\n");
    }

    [Fact]
    public async Task A_base_that_does_not_exist_is_base_gone_and_makes_nothing()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        string path = _sandbox.Combine("wt");

        GitOperationException failure = await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", path, "saffron/x-000000", "gone", Token));

        failure.Code.ShouldBe("base_gone");
        Directory.Exists(path).ShouldBeFalse();
    }

    [Fact]
    public async Task A_base_that_looks_like_an_option_is_never_read_as_one()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        string written = _sandbox.Combine("written-by-an-option");

        GitOperationException failure = await Should.ThrowAsync<GitOperationException>(
            () => tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "--output=" + written, Token));

        failure.Code.ShouldBe("base_gone");
        File.Exists(written).ShouldBeFalse();
    }

    [Fact]
    public async Task A_branch_that_exists_is_branch_exists_and_a_path_that_exists_is_path_exists()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        _sandbox.Git(facts.TopLevel, "branch", "saffron/taken-000000");
        string occupied = _sandbox.Combine("occupied");
        Directory.CreateDirectory(occupied);

        (await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt1"), "saffron/taken-000000", "refs/heads/main", Token))).Code.ShouldBe("branch_exists");
        (await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t2", occupied, "saffron/free-000000", "refs/heads/main", Token))).Code.ShouldBe("path_exists");
        _sandbox.Git(facts.TopLevel, "branch", "--list", "saffron/free-000000").ShouldBeEmpty();
    }

    [Fact]
    public async Task Inspecting_a_worktree_counts_uncommitted_changes_and_commits_beyond_its_base()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token);
        (await tool.InspectAsync(made, Token)).ShouldBe(new WorktreeFacts(Present: true, UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true));
        _sandbox.Commit(made.Path, "one");
        _sandbox.Commit(made.Path, "two");
        File.WriteAllText(Path.Combine(made.Path, "new.txt"), "x");
        File.WriteAllText(Path.Combine(made.Path, "other.txt"), "y");
        _sandbox.Git(made.Path, "mv", "README.md", "READ ME.md");

        // DQ-62: a count, one per path git lists; a rename is one change though git prints both its names.
        (await tool.InspectAsync(made, Token)).ShouldBe(new WorktreeFacts(Present: true, UncommittedChanges: 3, CommitsAhead: 2, RepositoryReachable: true));
    }

    [Fact]
    public async Task Inspecting_a_worktree_counts_the_commits_at_its_head_that_are_on_no_branch()
    {
        // Feature 0057, AC-3: a removal loses these; it leaves the ones on another branch.
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token);
        _sandbox.Commit(made.Path, "on the branch");
        _sandbox.Git(made.Path, "checkout", "-q", "--detach");
        (await tool.InspectAsync(made, Token)).CommitsOnNoBranch.ShouldBe(0);
        _sandbox.Commit(made.Path, "one");
        _sandbox.Commit(made.Path, "two");

        WorktreeFacts looked = await tool.InspectAsync(made, Token);
        _sandbox.Git(made.Path, "checkout", "-q", "-b", "kept");
        WorktreeFacts named = await tool.InspectAsync(made, Token);

        (looked.CommitsAhead, looked.CommitsOnNoBranch, looked.ChangesChecked).ShouldBe((1, 2, true));
        (named.CommitsAhead, named.CommitsOnNoBranch).ShouldBe((1, 0));
    }

    [Theory]
    [InlineData(HistoryForgery.Grafts)]
    [InlineData(HistoryForgery.Shallow)]
    [InlineData(HistoryForgery.CommitGraph)]
    public async Task A_commit_that_a_file_of_the_repository_hides_from_git_is_counted_before_a_deletion(string by)
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token);
        _sandbox.Git(made.Path, "checkout", "-q", "--detach");
        _sandbox.Commit(made.Path, "one");
        _sandbox.Commit(made.Path, "two");
        HistoryForgery.Forge(_sandbox, facts.TopLevel!, by, _sandbox.Git(made.Path, "rev-parse", "HEAD").Trim(), made.BaseCommit!);
        _sandbox.Git(made.Path, "rev-list", "--count", "HEAD", "^main").Trim().ShouldBe("1", "git itself is taken in");

        (await tool.InspectAsync(made, Token)).CommitsOnNoBranch.ShouldBe(2);
    }

    [Theory]
    [InlineData(HistoryForgery.Grafts)]
    [InlineData(HistoryForgery.Shallow)]
    [InlineData(HistoryForgery.CommitGraph)]
    public async Task A_commit_of_the_branch_that_a_file_of_the_repository_hides_from_git_is_counted_before_a_deletion(string by)
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token);
        _sandbox.Commit(made.Path, "one");
        _sandbox.Commit(made.Path, "two");
        HistoryForgery.Forge(_sandbox, facts.TopLevel, by, _sandbox.Git(made.Path, "rev-parse", "HEAD").Trim(), made.BaseCommit);

        WorktreeFacts looked = await tool.InspectAsync(made, Token);

        (looked.CommitsAhead, looked.CommitsAheadUnknown).ShouldBe((2, false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Commits_that_cannot_be_counted_before_a_deletion_are_not_known_rather_than_none(bool onBranch)
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token);
        if (!onBranch)
        {
            _sandbox.Git(made.Path, "checkout", "-q", "--detach");
        }

        _sandbox.Commit(made.Path, "one");
        string lost = _sandbox.Git(made.Path, "rev-parse", "HEAD").Trim();
        _sandbox.Commit(made.Path, "two");
        File.Delete(Path.Combine(facts.CommonDirectory, "objects", lost[..2], lost[2..]));

        WorktreeFacts looked = await tool.InspectAsync(made, Token);

        (looked.CommitsAheadUnknown, looked.ChangesChecked).ShouldBe((onBranch, onBranch));
    }

    [Fact]
    public async Task Removing_a_dirty_worktree_with_force_and_deleting_its_branch()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token);
        File.WriteAllText(Path.Combine(made.Path, "README.md"), "changed\n");

        GitOutcome outcome = await tool.RemoveAsync(made, deleteBranch: true, Token);

        outcome.ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, Code: null));
        Directory.Exists(made.Path).ShouldBeFalse();
        _sandbox.Git(facts.TopLevel, "branch", "--list", "saffron/*").ShouldBeEmpty();
        _sandbox.Git(facts.TopLevel, "worktree", "list", "--porcelain").ShouldNotContain(made.Path);
    }

    [Fact]
    public async Task Removing_keeps_the_branch_when_not_asked_and_leaves_other_worktrees()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord mine = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt1"), "saffron/a-000000", "refs/heads/main", Token);
        WorktreeRecord other = await tool.AddWorktreeAsync(facts, "t2", _sandbox.Combine("wt2"), "saffron/b-000000", "refs/heads/main", Token);
        Directory.Delete(other.Path, recursive: true);

        (await tool.RemoveAsync(mine, deleteBranch: false, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: false, Code: null));

        _sandbox.Git(facts.TopLevel, "branch", "--list", "saffron/a-000000").ShouldNotBeEmpty();
        _sandbox.Git(facts.TopLevel, "worktree", "list", "--porcelain").ShouldContain(other.Path);
    }

    [Fact]
    public async Task Unlocking_keeps_the_worktree_and_its_branch()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token);

        (await tool.UnlockAsync(made, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, Code: null));

        Directory.Exists(made.Path).ShouldBeTrue();
        string list = _sandbox.Git(facts.TopLevel, "worktree", "list", "--porcelain");
        list.ShouldContain("worktree " + made.Path);
        list.ShouldNotContain("locked");
    }

    [Fact]
    public async Task A_worktree_whose_repository_is_gone_is_deleted_directly_and_its_branch_left()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000000", "refs/heads/main", Token);
        Directory.Move(facts.TopLevel, _sandbox.Combine("moved"));

        (await tool.InspectAsync(made, Token)).RepositoryReachable.ShouldBeFalse();
        (await tool.RemoveAsync(made, deleteBranch: true, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: false, GitTool.UnreachableCode));

        Directory.Exists(made.Path).ShouldBeFalse();
    }

    [Fact]
    public async Task A_branch_that_moved_since_the_users_choice_is_kept_and_the_worktree_removed()
    {
        // Review E (reviewer 7): an interrupted Remove finished later deletes the branch only at the tip the user saw.
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000006", "refs/heads/main", Token);
        string? tip = await tool.BranchTipAsync(made, Token);
        _sandbox.Commit(made.Path, "moved on");

        GitOutcome outcome = await tool.RemoveAsync(made with { BranchTip = tip }, deleteBranch: true, Token);

        tip.ShouldBe(_sandbox.Git(repository, "rev-parse", "main").Trim());
        outcome.ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: false, GitTool.BranchMovedCode));
        _sandbox.Git(repository, "branch", "--list", "saffron/x-000006").ShouldNotBeEmpty();
    }

    [Fact]
    public async Task A_branch_still_at_the_users_tip_is_deleted()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000007", "refs/heads/main", Token);
        string? tip = await tool.BranchTipAsync(made, Token);

        (await tool.RemoveAsync(made with { BranchTip = tip }, deleteBranch: true, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, null));
    }

    [Fact]
    public async Task A_base_is_its_branch_by_full_ref_not_a_tag_of_the_same_name()
    {
        // Review C (reviewer 5, F5): a short name resolves to a tag before a branch.
        string repository = _sandbox.Repository();
        string branchTip = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        _sandbox.Commit(repository, "second");
        _sandbox.Git(repository, "tag", "main", "HEAD");
        _sandbox.Git(repository, "reset", "-q", "--hard", branchTip);
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;

        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000003", "refs/heads/main", Token);

        made.BaseCommit.ShouldBe(branchTip);
    }

    [Fact]
    public async Task A_remote_base_is_the_remote_tracking_ref_not_a_local_branch_shadowing_it()
    {
        string repository = _sandbox.Repository();
        string remoteTip = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        _sandbox.Git(repository, "update-ref", "refs/remotes/origin/main", remoteTip);
        _sandbox.Commit(repository, "second");
        _sandbox.Git(repository, "branch", "origin/main", "HEAD");
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;

        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000004", "refs/remotes/origin/main", Token);

        made.BaseCommit.ShouldBe(remoteTip);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("origin/main")]
    [InlineData("refs/tags/main")]
    [InlineData("HEAD")]
    public async Task A_base_that_is_not_a_full_branch_ref_is_refused(string baseRef)
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;

        (await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/x-000005", baseRef, Token))).Code.ShouldBe("base_gone");
        Directory.Exists(_sandbox.Combine("wt")).ShouldBeFalse();
    }

    [Fact]
    public async Task The_canary_repository_is_one_commit_of_everything_in_its_folder_and_takes_a_worktree()
    {
        string folder = _sandbox.Combine("canary");
        Directory.CreateDirectory(Path.Combine(folder, "nested"));
        File.WriteAllText(Path.Combine(folder, "CLAUDE.md"), "canary\n");
        File.WriteAllText(Path.Combine(folder, "nested", "file.txt"), "x\n");
        GitTool tool = await _sandbox.ToolAsync();

        RepositoryFacts facts = await tool.MakeCanaryRepositoryAsync(folder, Token);

        facts.TopLevel.ShouldBe(folder);
        facts.CurrentBranch.ShouldBe("main");
        _sandbox.Git(folder, "log", "--format=%an <%ae>").Trim().ShouldBe("Saffron <saffron@localhost>");
        _sandbox.Git(folder, "ls-files").Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe(["CLAUDE.md", "nested/file.txt"]);
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("canary-wt"), "saffron/canary-000000", "refs/heads/main", Token);
        File.Exists(Path.Combine(made.Path, "CLAUDE.md")).ShouldBeTrue();
        (await tool.RemoveAsync(made, deleteBranch: true, Token)).Code.ShouldBeNull();
        await Should.ThrowAsync<GitOperationException>(() => tool.MakeCanaryRepositoryAsync(folder, Token));
    }

    [Fact]
    public async Task The_inherited_environment_never_reaches_git()
    {
        string mine = _sandbox.Repository("mine");
        string other = _sandbox.Repository("other");
        GitTool tool = await _sandbox.ToolAsync();
        string? before = Environment.GetEnvironmentVariable("GIT_DIR");
        Environment.SetEnvironmentVariable("GIT_DIR", Path.Combine(other, ".git"));
        try
        {
            RepositoryFacts facts = (await tool.ProbeAsync(mine, Token)).ShouldBeOfType<Repository>().Facts;
            facts.GitDirectory.ShouldBe(Path.Combine(mine, ".git"));
            facts.CommonDirectory.ShouldBe(Path.Combine(mine, ".git"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_DIR", before);
        }
    }

    [Fact]
    public async Task No_path_branch_or_git_output_is_logged()
    {
        (GitTool tool, RepositoryFacts facts) = await ProbedAsync();
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), "saffron/canary-branch-000000", "refs/heads/main", Token);
        await tool.InspectAsync(made, Token);
        await Should.ThrowAsync<GitOperationException>(() => tool.AddWorktreeAsync(facts, "t2", _sandbox.Combine("wt2"), "saffron/other-000000", "canary-base", Token));
        await tool.RemoveAsync(made, deleteBranch: true, Token);

        _sandbox.Logger.Lines.ShouldNotBeEmpty();
        _sandbox.Logger.Lines.ShouldAllBe(line => !line.Text.Contains(_sandbox.Root) && !line.Text.Contains("canary") && !line.Text.Contains("fatal"));
    }

    private async Task<(GitTool Tool, RepositoryFacts Facts)> ProbedAsync()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        return (tool, ((Repository)await tool.ProbeAsync(repository, Token)).Facts);
    }
}
