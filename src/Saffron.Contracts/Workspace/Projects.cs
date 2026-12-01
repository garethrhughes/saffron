namespace Saffron.Contracts.Workspace;

/// <summary>Why a folder could not be opened as a project (feature 0004, section 2.2). The UI writes the sentence.</summary>
public enum ProjectRefusal { NotAFolder, NotYours, TooBroad, SaffronData, AlreadyOpen }

public abstract record AddProjectResult;

/// <summary>The project was added and is now selected.</summary>
public sealed record ProjectAdded(string ProjectId) : AddProjectResult;

/// <param name="ExistingProjectId">For <see cref="ProjectRefusal.AlreadyOpen"/>: the project that is selected instead.</param>
public sealed record ProjectNotAdded(ProjectRefusal Reason, string? ExistingProjectId) : AddProjectResult;

public enum RemoveProjectResult { Removed, HasThreads, NotFound }

/// <summary>Why New worktree is not offered for a project (feature 0004, sections 3.4 and 4.3; DQ-53).</summary>
public enum WorktreeUnavailable { NotARepository, GitMissing, GitRefused, RepositoryUnsupported, NoCommits, ProjectMissing }

/// <summary>A branch a worktree can be made from: local, or remote-tracking (feature 0004, section 4.1, O-6).</summary>
public sealed record BaseBranch(string Name, bool IsRemote);

/// <summary>What the location and base chips offer for a project (feature 0004, section 9.2).</summary>
/// <param name="Bases">Local branches, then remote-tracking ones, newest commit first; empty when New worktree is not offered.</param>
/// <param name="DefaultBase">The base chosen first; null when New worktree is not offered.</param>
/// <param name="Unavailable">Why New worktree is not offered; null when it is.</param>
public sealed record WorkspaceOptions(
    IReadOnlyList<Threads.WorkspaceKind> Kinds, Threads.WorkspaceKind Default, IReadOnlyList<BaseBranch> Bases, string? DefaultBase,
    WorktreeUnavailable? Unavailable);

/// <summary>The OS folder chooser. Implemented by the platform; the UI passes the path on and never reads it.</summary>
public interface IFolderPicker
{
    /// <summary>The chosen folder's absolute path, or null when cancelled or unavailable.</summary>
    Task<string?> PickFolderAsync(CancellationToken cancellationToken);
}
