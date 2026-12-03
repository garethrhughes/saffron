using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Diagnostics;

/// <summary>The in-memory git the engine tests of feature 0004 stand on (section 8.3): it must behave as git does where they rely on it.</summary>
public sealed class FakeGitToolTests
{
    private static readonly RepositoryFacts Repo = new("/home/someone/project", "/home/someone/project/.git", "/home/someone/project/.git", string.Empty, "main", null);

    private readonly FakeGitTool _git = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_folder_it_was_not_told_about_is_not_a_repository()
    {
        (await _git.ProbeAsync("/home/someone/notes", Token)).ShouldBe(new NotUsable(WorktreeUnavailable.NotARepository, "not_a_repository"));
    }

    [Fact]
    public async Task A_repository_it_was_given_is_probed_with_its_bases()
    {
        _git.AddRepository("/home/someone/project", Repo, [new BaseBranch("main", false), new BaseBranch("origin/main", true)]);

        (await _git.ProbeAsync("/home/someone/project", Token)).ShouldBe(new Repository(Repo));
        (await _git.ListBasesAsync(Repo, Token)).Select(branch => branch.Name).ShouldBe(["main", "origin/main"]);
    }

    [Fact]
    public async Task A_worktree_is_made_from_a_listed_base_and_a_base_that_is_gone_fails_with_its_code()
    {
        _git.AddRepository("/home/someone/project", Repo, [new BaseBranch("main", false)]);

        WorktreeRecord made = await _git.AddWorktreeAsync(Repo, "t1", "/data/worktrees/p1/t1", "saffron/x-000000", "refs/heads/main", Token);
        GitOperationException gone = await Should.ThrowAsync<GitOperationException>(() => _git.AddWorktreeAsync(Repo, "t2", "/data/worktrees/p1/t2", "saffron/y-000000", "refs/heads/feature", Token));

        made.ShouldBe(new WorktreeRecord("t1", Repo.CommonDirectory, "/data/worktrees/p1/t1", "saffron/x-000000", FakeGitTool.CommitOf("main")));
        gone.Code.ShouldBe("base_gone");
        _git.Worktrees.ShouldBe([made]);
    }

    [Fact]
    public async Task A_branch_that_exists_cannot_be_made_again()
    {
        _git.AddRepository("/home/someone/project", Repo, [new BaseBranch("main", false)]);
        await _git.AddWorktreeAsync(Repo, "t1", "/data/worktrees/p1/t1", "saffron/x-000000", "refs/heads/main", Token);

        (await Should.ThrowAsync<GitOperationException>(() => _git.AddWorktreeAsync(Repo, "t2", "/data/worktrees/p1/t2", "saffron/x-000000", "refs/heads/main", Token))).Code.ShouldBe("branch_exists");
    }

    [Fact]
    public async Task Removing_takes_the_worktree_and_its_branch_only_when_asked()
    {
        _git.AddRepository("/home/someone/project", Repo, [new BaseBranch("main", false)]);
        WorktreeRecord kept = await _git.AddWorktreeAsync(Repo, "t1", "/data/worktrees/p1/t1", "saffron/x-000000", "refs/heads/main", Token);
        WorktreeRecord removed = await _git.AddWorktreeAsync(Repo, "t2", "/data/worktrees/p1/t2", "saffron/y-000000", "refs/heads/main", Token);

        GitOutcome withBranch = await _git.RemoveAsync(removed, deleteBranch: true, Token);
        GitOutcome withoutBranch = await _git.RemoveAsync(kept, deleteBranch: false, Token);

        withBranch.ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: true, null));
        withoutBranch.ShouldBe(new GitOutcome(WorktreeRemoved: true, BranchDeleted: false, null));
        _git.Worktrees.ShouldBeEmpty();
        _git.Branches.ShouldBe(["saffron/x-000000"]);
        (await _git.InspectAsync(removed, Token)).Present.ShouldBeFalse();
    }

    [Fact]
    public async Task Without_git_every_probe_says_git_is_missing_and_every_call_is_recorded()
    {
        _git.Available = false;

        (await _git.ProbeAsync("/home/someone/project", Token)).ShouldBe(new NotUsable(WorktreeUnavailable.GitMissing, "git_missing"));
        (await _git.ResolveAsync(null, Token)).Status.ShouldBe(GitStatus.Missing);
        _git.Calls.ShouldBe(["probe", "resolve"]);
    }
}
