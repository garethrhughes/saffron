using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Changes;

/// <summary>
/// What a thread changed, from its snapshots (feature 0005). Both streams end when cancelled or the thread is removed; a
/// file's stream also ends once it has sent the whole file.
/// </summary>
public interface IChangesService
{
    /// <summary>The thread's changed files in <paramref name="scope"/>, or why there is no list. The first batch starts with a <see cref="ChangesReset"/>.</summary>
    IAsyncEnumerable<ChangesBatch> ObserveAsync(ThreadId thread, ChangesScope scope, CancellationToken cancellationToken);

    /// <summary>
    /// One file's change: a <see cref="FileDiffOpened"/>, its lines in batches (none for a file that is not rendered),
    /// then a <see cref="FileDiffCompleted"/>, after which the stream ends. A file that can no longer be read opens
    /// as <see cref="FileDiffKind.Unreadable"/>.
    /// </summary>
    /// <param name="fileId">A <see cref="ChangedFile.Id"/> from a list of the same thread and scope.</param>
    IAsyncEnumerable<FileDiffBatch> ObserveFileAsync(ThreadId thread, ChangesScope scope, string fileId, CancellationToken cancellationToken);
}
