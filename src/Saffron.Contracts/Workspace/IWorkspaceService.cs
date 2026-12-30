using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Workspace;

public interface IWorkspaceService
{
    /// <summary>A WorkspaceReset first, then changes.</summary>
    IAsyncEnumerable<WorkspaceDeltaBatch> ObserveAsync(CancellationToken cancellationToken);

    /// <summary>Not kept across launches: at launch the selection is All threads, or a new Scratchpad thread when there are no threads (feature 0037, AC-10).</summary>
    Task SelectAsync(WorkspaceSelection selection, CancellationToken cancellationToken);

    /// <summary>
    /// What All threads shows (feature 0037, AC-11): an <see cref="AllThreadsReset"/> first, then changes, until cancelled.
    /// Observed only while the screen is open.
    /// </summary>
    IAsyncEnumerable<AllThreadsDeltaBatch> ObserveAllThreadsAsync(CancellationToken cancellationToken);

    /// <summary>The draft and what a thread from this source would start with. Changes while the form is open arrive here.</summary>
    IAsyncEnumerable<NewThreadState> ObserveNewThreadAsync(ThreadSource source, CancellationToken cancellationToken);

    /// <summary>The half-written task, one per source. The caller debounces; an empty text removes the draft.</summary>
    Task SaveDraftAsync(ThreadSource source, string text, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the folder at <paramref name="folder"/> (a full path from <see cref="IFolderPicker"/>) as a project and
    /// selects it, or says why not (feature 0004, section 2.2). The UI passes the path on and never reads the folder.
    /// </summary>
    Task<AddProjectResult> AddProjectAsync(string folder, CancellationToken cancellationToken);

    /// <summary>What <see cref="RemoveProjectAsync"/> would delete of the user's, for the dialog that asks first (DQ-503): only that it is there, never what it says.</summary>
    Task<ProjectBelongings> ReadBelongingsAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>Removes the project from the list, with its draft and all that Saffron keeps for it (<see cref="ProjectBelongings"/>); touches none of its files. Refused while it has threads (O-8).</summary>
    Task<RemoveProjectResult> RemoveProjectAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>
    /// The user closed the notice's dialog (R-056): it is not shown again on this computer's data, and the snapshot's notice
    /// is cleared. A notice that is not showing is ignored.
    /// </summary>
    Task DismissNoticeAsync(MachineNoticeKind kind, CancellationToken cancellationToken);
}
