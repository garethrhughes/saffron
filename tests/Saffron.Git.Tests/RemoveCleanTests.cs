using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Infosec over feature 0036, M-1: the removal after a merge is never forced. Git removes the worktree only when it finds it clean
/// itself (ignored files still go); every refusal, and everything that would have led to a direct deletion, keeps the worktree, its
/// lock and its branch. Thread deletion's own forced removal is <see cref="GitTool.RemoveAsync"/>, unchanged.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class RemoveCleanTests : IDisposable
{
    private const string Branch = "saffron/m-000001";

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    [Fact]
    public async Task A_clean_worktree_is_removed_with_its_ignored_files_and_its_branch_at_the_pushed_tip()
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        File.AppendAllText(Path.Combine(repository, ".git", "info", "exclude"), "*.log\n");
        File.WriteAllText(Path.Combine(made.Path, "build.log"), "ignored\n");

        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        (outcome, Directory.Exists(made.Path), _sandbox.Git(repository, "branch", "--list", Branch)).ShouldBe((new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, Code: null), false, ""));
    }

    [Fact]
    public async Task An_untracked_file_is_kept_with_the_worktree_its_lock_and_its_branch()
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        string notes = Path.Combine(made.Path, "notes.txt");
        File.WriteAllText(notes, "mine\n");

        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        (outcome.WorktreeRemoved, outcome.BranchDeleted, File.ReadAllText(notes)).ShouldBe((false, false, "mine\n"));
        KeptAndLocked(made, repository);
    }

    [Fact]
    public async Task A_changed_tracked_file_is_kept()
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        File.WriteAllText(Path.Combine(made.Path, "README.md"), "changed\n");

        (await tool.RemoveCleanAsync(made, Token)).WorktreeRemoved.ShouldBeFalse();

        File.ReadAllText(Path.Combine(made.Path, "README.md")).ShouldBe("changed\n");
        KeptAndLocked(made, repository);
    }

    [Fact]
    public async Task A_submodule_with_uncommitted_work_is_kept()
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        string library = _sandbox.Repository("library");
        _sandbox.Git(made.Path, "-c", "protocol.file.allow=always", "submodule", "add", "-q", library, "lib");
        _sandbox.Commit(made.Path, "add lib");
        string work = Path.Combine(made.Path, "lib", "README.md");
        File.WriteAllText(work, "work in the submodule\n");
        string tip = _sandbox.Git(repository, "rev-parse", Branch).Trim();

        GitOutcome outcome = await tool.RemoveCleanAsync(made with { BranchTip = tip }, Token);

        (outcome.WorktreeRemoved, File.ReadAllText(work)).ShouldBe((false, "work in the submodule\n"));
        KeptAndLocked(made, repository);
    }

    [Fact]
    public async Task A_nested_repository_committed_as_a_submodule_is_kept()
    {
        // No modules/ folder: the gitlink's own .git is in the work tree, which status with submodules ignored does not see.
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        string nested = Path.Combine(made.Path, "nested");
        Directory.CreateDirectory(nested);
        _sandbox.Git(nested, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(nested, "a.txt"), "one\n");
        _sandbox.Commit(nested, "nested");
        _sandbox.Git(made.Path, "add", "nested");
        _sandbox.Commit(made.Path, "gitlink");
        File.WriteAllText(Path.Combine(nested, "a.txt"), "uncommitted\n");
        string tip = _sandbox.Git(repository, "rev-parse", Branch).Trim();

        GitOutcome outcome = await tool.RemoveCleanAsync(made with { BranchTip = tip }, Token);

        (outcome.WorktreeRemoved, File.ReadAllText(Path.Combine(nested, "a.txt"))).ShouldBe((false, "uncommitted\n"));
        KeptAndLocked(made, repository);
    }

    [Fact]
    public async Task A_configuration_saffron_refuses_deletes_nothing()
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        File.AppendAllText(Path.Combine(repository, ".git", "config"), "[include]\n\tpath = elsewhere\n");

        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        (outcome.WorktreeRemoved, outcome.BranchDeleted, File.Exists(Path.Combine(made.Path, "README.md"))).ShouldBe((false, false, true));
        _sandbox.Git(repository, "branch", "--list", Branch).ShouldNotBeEmpty();
    }

    [Fact]
    public async Task A_worktree_whose_link_was_rewritten_is_not_deleted_directly()
    {
        (GitTool tool, WorktreeRecord made, _) = await MadeAsync();
        File.WriteAllText(Path.Combine(made.Path, ".git"), "gitdir: /elsewhere\n");

        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        (outcome.WorktreeRemoved, File.Exists(Path.Combine(made.Path, "README.md"))).ShouldBe((false, true));
    }

    [Fact]
    public async Task A_worktree_whose_repository_is_gone_is_not_deleted_directly()
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        Directory.Move(repository, _sandbox.Combine("moved"));

        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        (outcome, Directory.Exists(made.Path)).ShouldBe((new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, GitTool.UnreachableCode), true));
    }

    [Fact]
    public async Task A_branch_moved_since_the_push_is_kept_and_the_clean_worktree_removed()
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        string tip = _sandbox.Git(repository, "rev-parse", Branch).Trim();
        _sandbox.Commit(made.Path, "later");

        GitOutcome outcome = await tool.RemoveCleanAsync(made with { BranchTip = tip }, Token);

        outcome.ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: false, GitTool.BranchMovedCode));
        _sandbox.Git(repository, "branch", "--list", Branch).ShouldNotBeEmpty();
    }

    // Feature 0057, AC-3: git finds a worktree clean wherever its HEAD is.

    [Theory]
    [InlineData("--detach")]
    [InlineData("-b", "elsewhere")]
    public async Task Commits_the_branch_lacks_keep_the_worktree_its_lock_and_its_branch(params string[] where)
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        _sandbox.Git(made.Path, ["checkout", "-q", .. where]);
        _sandbox.Commit(made.Path, "by hand");
        string head = _sandbox.Git(made.Path, "rev-parse", "HEAD").Trim();

        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        outcome.ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.HeadElsewhere));
        _sandbox.Git(made.Path, "rev-parse", "HEAD").Trim().ShouldBe(head);
        KeptAndLocked(made, repository);
    }

    [Theory]
    [InlineData(HistoryForgery.Grafts)]
    [InlineData(HistoryForgery.CommitGraph)]
    public async Task A_commit_a_file_of_the_repository_puts_in_the_branch_keeps_the_worktree(string by)
    {
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        _sandbox.Commit(made.Path, "on the branch");
        string tip = _sandbox.Git(made.Path, "rev-parse", "HEAD").Trim();
        _sandbox.Git(made.Path, "checkout", "-q", "--detach", "HEAD~1");
        _sandbox.Commit(made.Path, "by hand");
        HistoryForgery.Forge(_sandbox, repository, by, tip, _sandbox.Git(made.Path, "rev-parse", "HEAD").Trim());
        _sandbox.Git(made.Path, "rev-list", "--count", "HEAD", "^" + tip).Trim().ShouldBe("0", "git itself is taken in");

        (await tool.RemoveCleanAsync(made, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.HeadElsewhere));

        KeptAndLocked(made, repository);
    }

    [Fact]
    public async Task A_detached_head_that_holds_nothing_the_branch_lacks_is_removed()
    {
        (GitTool tool, WorktreeRecord made, _) = await MadeAsync();
        _sandbox.Git(made.Path, "checkout", "-q", "--detach");

        GitOutcome outcome = await tool.RemoveCleanAsync(made, Token);

        (outcome, Directory.Exists(made.Path)).ShouldBe((new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, Code: null), false));
    }

    [Fact]
    public async Task A_head_that_cannot_be_compared_with_the_branch_keeps_the_worktree()
    {
        // A branch with no commit yet, and an empty folder: clean to git.
        (GitTool tool, WorktreeRecord made, string repository) = await MadeAsync();
        _sandbox.Git(made.Path, "checkout", "-q", "--orphan", "fresh");
        _sandbox.Git(made.Path, "rm", "-q", "-r", "-f", ".");

        (await tool.RemoveCleanAsync(made, Token)).ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, WorktreeCodes.HeadElsewhere));

        KeptAndLocked(made, repository);
    }

    /// <summary>A locked worktree on <see cref="Branch"/>, its branch tip given as the commit last pushed.</summary>
    private async Task<(GitTool Tool, WorktreeRecord Made, string Repository)> MadeAsync()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();
        RepositoryFacts facts = (await tool.ProbeAsync(repository, Token)).ShouldBeOfType<Repository>().Facts;
        WorktreeRecord made = await tool.AddWorktreeAsync(facts, "t1", _sandbox.Combine("wt"), Branch, "refs/heads/main", Token);
        return (tool, made with { BranchTip = await tool.BranchTipAsync(made, Token) }, repository);
    }

    /// <summary>The worktree is still there, still git's, still locked, and its branch is there.</summary>
    private void KeptAndLocked(WorktreeRecord made, string repository)
    {
        string list = _sandbox.Git(repository, "worktree", "list", "--porcelain");
        (Directory.Exists(made.Path), list.Contains("worktree " + made.Path, StringComparison.Ordinal), list.Contains("locked", StringComparison.Ordinal),
            _sandbox.Git(repository, "branch", "--list", Branch).Length > 0).ShouldBe((true, true, true, true));
    }
}
