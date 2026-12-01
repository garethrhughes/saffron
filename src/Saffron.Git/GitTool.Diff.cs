using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// The diff between two snapshots, read from the thread's own store (feature 0005, section 8). Step 0 of slice 2d
/// declares the members; stream A builds them here.
/// </summary>
public sealed partial class GitTool
{
    public Task<ChangeList> ListChangesAsync(SnapshotPlace place, string fromCommit, string toCommit, int mostFiles, CancellationToken cancellationToken) =>
        throw new NotSupportedException(SnapshotsNotBuilt);

    public Task<FilePatch> ReadPatchAsync(SnapshotPlace place, string fromCommit, string toCommit, ChangedEntry entry, DiffLimits limits, CancellationToken cancellationToken) =>
        throw new NotSupportedException(SnapshotsNotBuilt);
}
