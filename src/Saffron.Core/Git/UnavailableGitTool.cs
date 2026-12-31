using Saffron.Contracts.Workspace;

namespace Saffron.Core.Git;

/// <summary>No git of Saffron's own: every probe says git is missing, so every project is My checkout only (feature 0004, section 8.2).</summary>
public sealed class UnavailableGitTool : IGitTool
{
    private const string Code = SnapshotCodes.GitMissing;

    private static readonly GitAvailability Missing = new(GitStatus.Missing, null, Code);

    public GitAvailability Availability => Missing;

    public Task<GitAvailability> ResolveAsync(GitConsent? consent, CancellationToken cancellationToken) => Task.FromResult(Missing);

    public Task<ProbeResult> ProbeAsync(string folder, CancellationToken cancellationToken) =>
        Task.FromResult<ProbeResult>(new NotUsable(WorktreeUnavailable.GitMissing, Code));

    public Task<IReadOnlyList<BaseBranch>> ListBasesAsync(RepositoryFacts repository, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BaseBranch>>([]);

    public Task<WorktreeRecord> AddWorktreeAsync(RepositoryFacts repository, string threadId, string path, string branch, string baseRef, CancellationToken cancellationToken) =>
        Task.FromException<WorktreeRecord>(new GitOperationException(Code));

    public Task<WorktreeFacts> InspectAsync(WorktreeRecord worktree, CancellationToken cancellationToken) =>
        Task.FromResult(new WorktreeFacts(Present: false, UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: false));

    public Task<RepositoryFacts> MakeCanaryRepositoryAsync(string folder, CancellationToken cancellationToken) =>
        Task.FromException<RepositoryFacts>(new GitOperationException(Code));

    public Task<GitOutcome> UnlockAsync(WorktreeRecord worktree, CancellationToken cancellationToken) =>
        Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, Code));

    public Task<string?> BranchTipAsync(WorktreeRecord worktree, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<GitOutcome> RemoveAsync(WorktreeRecord worktree, bool deleteBranch, CancellationToken cancellationToken) =>
        Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, Code));

    public Task<GitOutcome> RemoveCleanAsync(WorktreeRecord worktree, CancellationToken cancellationToken) =>
        Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, Code));

    public Task<TreeCapture> CaptureTreeAsync(SnapshotPlace place, CancellationToken cancellationToken) =>
        Task.FromException<TreeCapture>(new GitOperationException(Code));

    public Task<string> WriteSnapshotAsync(SnapshotPlace place, int number, string kind, string tree, string? parent, DateTimeOffset at, CancellationToken cancellationToken) =>
        Task.FromException<string>(new GitOperationException(Code));

    public Task<int> PruneSnapshotRefsAsync(SnapshotPlace place, IReadOnlySet<int> keep, CancellationToken cancellationToken) =>
        Task.FromException<int>(new GitOperationException(Code));

    public Task<ChangeList> ListChangesAsync(SnapshotPlace place, string fromCommit, string toCommit, int mostFiles, CancellationToken cancellationToken) =>
        Task.FromException<ChangeList>(new GitOperationException(Code));

    public Task<FilePatch> ReadPatchAsync(SnapshotPlace place, string fromCommit, string toCommit, ChangedEntry entry, DiffLimits limits, CancellationToken cancellationToken) =>
        Task.FromException<FilePatch>(new GitOperationException(Code));

    public Task<string> CloneAsync(string address, string folder, CloneLimits limits, CancellationToken cancellationToken) =>
        Task.FromException<string>(new GitOperationException(CloneCodes.Unavailable));

    public Task<GitCommitOutcome> CommitAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, CommitOptions options, CancellationToken cancellationToken) =>
        Task.FromResult<GitCommitOutcome>(new GitCommitRefused(CommitCodes.GitUnavailable, Reason: null));

    public Task<HooksFacts> ReadHooksAsync(CommitPlace place, CancellationToken cancellationToken) => Task.FromResult(HooksFacts.Unknown);

    public Task<CommittedFile> ReadCommittedFileAsync(SnapshotPlace place, string path, int mostBytes, CancellationToken cancellationToken) => Task.FromResult(CommittedFile.NoCommit);

    public Task<CommittedPaths> ListCommittedPathsAsync(RepositoryFacts repository, int mostBytes, TimeSpan limit, CancellationToken cancellationToken) =>
        Task.FromResult(CommittedPaths.None(CommittedPathsState.NoCommit));

    public Task<PushDestinationRead> ReadPushDestinationAsync(CommitPlace place, CancellationToken cancellationToken) =>
        Task.FromResult<PushDestinationRead>(new PushDestinationUnavailable(PushUnavailableCodes.GitUnavailable));

    public Task<GitPushOutcome> PushAsync(CommitPlace place, PushDestination destination, PushOptions options, CancellationToken cancellationToken) =>
        Task.FromResult<GitPushOutcome>(new GitPushRefused(PushCodes.GitUnavailable, Reason: null));

    public Task<CredentialFill> FillCredentialAsync(CommitPlace place, CredentialRequest request, bool quiet, CancellationToken cancellationToken) =>
        Task.FromResult<CredentialFill>(new CredentialNotFound(CredentialCodes.GitUnavailable));

    public Task<string?> ReadTipMessageAsync(CommitPlace place, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<IReadOnlyList<ReadOnlyMemory<byte>>?> ReadNamesChangedAsync(CommitPlace place, string? fromCommit, string toCommit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReadOnlyMemory<byte>>?>(null);

    public Task<CommitsToSend?> ListCommitsToSendAsync(CommitPlace place, PushDestination destination, string? start, IReadOnlyList<string> pushed, CancellationToken cancellationToken) =>
        Task.FromResult<CommitsToSend?>(null);

    public Task<IReadOnlyList<CommitDetails>?> DescribeCommitsAsync(CommitPlace place, string tip, IReadOnlyList<string> commits, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CommitDetails>?>(null);

    public Task<IReadOnlyList<ReadOnlyMemory<byte>>?> ListNotLookedAtAsync(CommitPlace place, SnapshotPlace snapshots, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReadOnlyMemory<byte>>?>(null);

    public Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListNotHeldAsync(SnapshotPlace place, IReadOnlyList<ChangedEntry> changes, CancellationToken cancellationToken) =>
        Task.FromException<IReadOnlyList<ReadOnlyMemory<byte>>>(new GitOperationException(Code));

    public Task<string?> ReadHeadRefAsync(CommitPlace place, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<IReadOnlyList<ReadOnlyMemory<byte>>> ListSameAsHeadAsync(CommitPlace place, IReadOnlyList<ChangedEntry> changes, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReadOnlyMemory<byte>>>([]);
}
