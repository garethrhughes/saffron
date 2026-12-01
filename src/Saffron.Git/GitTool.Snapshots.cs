using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// Snapshots in the thread's own store (feature 0005, section 3). Step 0 of slice 2d declares the members; stream A
/// builds them here, with their argument lists in <see cref="GitCommands"/>.
/// </summary>
public sealed partial class GitTool
{
    private const string SnapshotsNotBuilt = "Snapshots are built by slice 2d's stream A (feature 0005, section 15).";

    public Task<TreeCapture> CaptureTreeAsync(SnapshotPlace place, CancellationToken cancellationToken) =>
        throw new NotSupportedException(SnapshotsNotBuilt);

    public Task<string> WriteSnapshotAsync(SnapshotPlace place, int number, string kind, string tree, string? parent, DateTimeOffset at, CancellationToken cancellationToken) =>
        throw new NotSupportedException(SnapshotsNotBuilt);

    public Task<int> PruneSnapshotRefsAsync(SnapshotPlace place, IReadOnlySet<int> keep, CancellationToken cancellationToken) =>
        throw new NotSupportedException(SnapshotsNotBuilt);
}
