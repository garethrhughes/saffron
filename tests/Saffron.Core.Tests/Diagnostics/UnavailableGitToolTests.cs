using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Diagnostics;

/// <summary>Where Saffron has no git of its own (a head that does not wire one), every project is My checkout only (feature 0004, section 8.2).</summary>
public sealed class UnavailableGitToolTests
{
    private readonly UnavailableGitTool _git = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Resolving_says_git_is_missing()
    {
        (await _git.ResolveAsync(Token)).Status.ShouldBe(GitStatus.Missing);
    }

    [Fact]
    public async Task Every_folder_is_unusable_because_git_is_missing()
    {
        (await _git.ProbeAsync("/home/someone/project", Token)).ShouldBe(new NotUsable(WorktreeUnavailable.GitMissing, "git_missing"));
    }

    [Fact]
    public async Task Making_a_worktree_fails_with_a_code_and_runs_nothing()
    {
        RepositoryFacts repository = new("/r", "/r/.git", "/r/.git", string.Empty, "main", null);

        GitOperationException failure = await Should.ThrowAsync<GitOperationException>(() => _git.AddWorktreeAsync(repository, "t1", "/w", "saffron/x-000000", "main", Token));

        failure.Code.ShouldBe("git_missing");
    }

    [Fact]
    public async Task Removing_a_worktree_removes_nothing_and_says_why()
    {
        GitOutcome outcome = await _git.RemoveAsync(new WorktreeRecord("t1", "/r/.git", "/w", "saffron/x-000000", "abc"), deleteBranch: true, Token);

        outcome.ShouldBe(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, "git_missing"));
    }
}
