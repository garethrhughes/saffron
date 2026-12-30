namespace Saffron.Contracts.Workspace;

/// <summary>Why a folder could not be opened as a project (feature 0004, section 2.2). The UI writes the sentence.</summary>
public enum ProjectRefusal { NotAFolder, NotYours, TooBroad, SaffronData, AlreadyOpen }

public abstract record AddProjectResult;

/// <summary>The project was added and is now selected.</summary>
public sealed record ProjectAdded(string ProjectId) : AddProjectResult;

/// <param name="ExistingProjectId">For <see cref="ProjectRefusal.AlreadyOpen"/>: the project that is selected instead.</param>
public sealed record ProjectNotAdded(ProjectRefusal Reason, string? ExistingProjectId) : AddProjectResult;

public enum RemoveProjectResult
{
    Removed,
    HasThreads,
    NotFound,

    /// <summary>Removed, but the keychain didn't delete a value of one of its connections: it is still there, given to nothing, and listed on the Connections page (feature 0040, AC-23).</summary>
    RemovedValuesLeft,
}

/// <summary>What Saffron keeps for a project and deletes with it, each only as whether there is any.</summary>
/// <param name="OwnCommands">Commands the user typed for it.</param>
/// <param name="LeftOut">The user left a folder of it out of its check; also one that isn't there any more.</param>
/// <param name="ReviewRule">A review rule the user set.</param>
/// <param name="Accepted">The user accepted its commands file, an agent's commands or its connections file.</param>
/// <param name="ConnectionValues">The keychain has a value or a sign-in of one of its connections, or may; also when its connections file is no longer accepted.</param>
/// <param name="Choices">Where its new threads start, the answer about git hooks, or its push, pull request or draft switch was set.</param>
/// <param name="Draft">A message for a new thread in it was typed and not sent.</param>
public sealed record ProjectBelongings(bool OwnCommands, bool LeftOut, bool ReviewRule, bool Accepted, bool ConnectionValues, bool Choices, bool Draft);

/// <summary>Why New worktree is not offered for a project (feature 0004, sections 3.4 and 4.3; DQ-53).</summary>
public enum WorktreeUnavailable { NotARepository, GitMissing, GitRefused, RepositoryUnsupported, NoCommits, ProjectMissing }

/// <summary>What Saffron needs of git on this machine (feature 0004, section 3.1).</summary>
public static class GitRequirements
{
    /// <summary>The oldest git Saffron runs, as people write a version. Saffron.Git reads its floor from here.</summary>
    public const string Floor = "2.35.2";
}

/// <summary>A branch a worktree can be made from: local, or remote-tracking (feature 0004, section 4.1, O-6).</summary>
/// <param name="CommittedAt">When its tip was committed, for the age the base list shows (DQ-48); null when unknown.</param>
public sealed record BaseBranch(string Name, bool IsRemote, DateTimeOffset? CommittedAt = null);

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

/// <summary>
/// The OS file chooser (feature 0012): a file to open, and a file to save under a suggested name. Implemented by the platform;
/// the UI passes the path on and never reads or writes it.
/// </summary>
public interface IFileChooser
{
    /// <summary>The chosen file's absolute path, or null when cancelled or unavailable.</summary>
    Task<string?> PickFileAsync(CancellationToken cancellationToken);

    /// <summary>The absolute path to save to, starting from <paramref name="suggestedName"/>, or null when cancelled or unavailable.</summary>
    Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken cancellationToken);
}
