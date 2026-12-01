using System.Runtime.CompilerServices;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Changes;

/// <summary>
/// The Changes service before snapshots are built (feature 0005, section 15, step 0): every thread has nothing recorded,
/// which is true, and no file can be opened because no list ever names one. Slice 2d's engine stream replaces it with
/// <c>ChangesService</c>.
/// </summary>
internal sealed class UnrecordedChangesService : IChangesService
{
    private static readonly ChangesNotes NoNotes = new(RecordedFrom: null, OutsideChanges: false, Gap: false, SkippedLarge: 0, SkippedNested: 0, SkippedOther: 0);

    public async IAsyncEnumerable<ChangesBatch> ObserveAsync(ThreadId thread, ChangesScope scope, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new ChangesBatch([new ChangesReset(new ChangesSnapshot(
            scope, ChangesEmpty.NothingRecorded, [], MoreFiles: 0, NoNotes, RecordingState.Idle, ThreadIsWorking: false, SharedFolder: false))]);

        // Nothing is ever recorded here, so nothing follows: the stream ends when the reader cancels.
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
    }

    public IAsyncEnumerable<FileDiffBatch> ObserveFileAsync(ThreadId thread, ChangesScope scope, string fileId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("File diffs are built by slice 2d's engine stream (feature 0005, section 15).");
}
