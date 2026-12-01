using Saffron.Contracts.Workspace;

namespace Saffron.Core.Git;

/// <summary>No git of Saffron's own: every probe says git is missing, so every project is My checkout only (feature 0004, section 8.2).</summary>
public sealed class UnavailableGitTool : IGitTool
{
    private const string Code = "git_missing";

    private static readonly GitAvailability Missing = new(GitStatus.Missing, null, Code);

    public GitAvailability Availability => Missing;

    public Task<GitAvailability> ResolveAsync(CancellationToken cancellationToken) => Task.FromResult(Missing);

    public Task<ProbeResult> ProbeAsync(string folder, CancellationToken cancellationToken) =>
        Task.FromResult<ProbeResult>(new NotUsable(WorktreeUnavailable.GitMissing, Code));

    public Task<IReadOnlyList<BaseBranch>> ListBasesAsync(RepositoryFacts repository, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BaseBranch>>([]);

    public Task<WorktreeRecord> AddWorktreeAsync(RepositoryFacts repository, string threadId, string path, string branch, string baseRef, CancellationToken cancellationToken) =>
        Task.FromException<WorktreeRecord>(new GitOperationException(Code));

    public Task<WorktreeFacts> InspectAsync(WorktreeRecord worktree, CancellationToken cancellationToken) =>
        Task.FromResult(new WorktreeFacts(Present: false, HasUncommittedChanges: false, CommitsAhead: 0, RepositoryReachable: false));

    public Task<RepositoryFacts> MakeCanaryRepositoryAsync(string folder, CancellationToken cancellationToken) =>
        Task.FromException<RepositoryFacts>(new GitOperationException(Code));

    public Task<GitOutcome> UnlockAsync(WorktreeRecord worktree, CancellationToken cancellationToken) =>
        Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, Code));

    public Task<string?> BranchTipAsync(WorktreeRecord worktree, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<GitOutcome> RemoveAsync(WorktreeRecord worktree, bool deleteBranch, CancellationToken cancellationToken) =>
        Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, Code));
}
