using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Workspace;

public interface IWorkspaceService
{
    /// <summary>A WorkspaceReset first, then changes.</summary>
    IAsyncEnumerable<WorkspaceDeltaBatch> ObserveAsync(CancellationToken cancellationToken);

    /// <summary>Remembered across launches. At launch the selection is the last opened thread, or a new Scratchpad thread.</summary>
    Task SelectAsync(WorkspaceSelection selection, CancellationToken cancellationToken);

    /// <summary>The draft and what a thread from this source would start with. Changes while the form is open arrive here.</summary>
    IAsyncEnumerable<NewThreadState> ObserveNewThreadAsync(ThreadSource source, CancellationToken cancellationToken);

    /// <summary>The half-written task, one per source. The caller debounces; an empty text removes the draft.</summary>
    Task SaveDraftAsync(ThreadSource source, string text, CancellationToken cancellationToken);
}
