namespace Saffron.Core.Changes;

/// <summary>
/// The engine's bounds for snapshots and the diff (feature 0005, sections 6.1 and 8.3, O-8 and O-9). What git itself is
/// held to (a file's size in a snapshot, the number of new paths, each command's timeout) is Saffron.Git's own options.
/// </summary>
public sealed record ChangesOptions
{
    private const int Mebibyte = 1024 * 1024;

    /// <summary>How long a thread's first turn waits for its baseline before it starts without one.</summary>
    public TimeSpan BaselineBudget { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>How long any later turn waits for its before-turn snapshot, or for a late baseline.</summary>
    public TimeSpan BeforeTurnBudget { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long a snapshot of a turn's end may take. Nobody waits for it but the thread's next turn.</summary>
    public TimeSpan AfterTurnBudget { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>The wait before the one retry of a capture that failed because the tree was changing (Z2d-2).</summary>
    public TimeSpan TreeChangingRetryDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a snapshot that is running when the app quits is given before it is killed (section 6.1).</summary>
    public TimeSpan QuitGrace { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a deletion waits for the thread's snapshot gate (section 11.1, infosec F-2). Past it the rows are deleted
    /// and the folders are left to the record of what is still to be removed, which the next start works through: a git
    /// that will not end must not keep a thread from being deleted.
    /// </summary>
    public TimeSpan DeletionGateWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Files listed; the rest are counted.</summary>
    public int MostFiles { get; init; } = 2000;

    /// <summary>
    /// More files changed than this is too many to list, and the panel names this bound (DQ-95). 20,000, as a capture's
    /// most paths (<c>GitOptions.MostSnapshotPaths</c>): one round never passes it, a whole thread can.
    /// </summary>
    public int MostListedFiles { get; init; } = 20_000;

    /// <summary>A file larger than this on either side is named with its size and not rendered.</summary>
    public long MostBlobBytes { get; init; } = Mebibyte;

    /// <summary>Lines of one file shown; the rest are counted.</summary>
    public int MostLines { get; init; } = 20_000;

    /// <summary>Where reading one file's patch stops.</summary>
    public int MostPatchBytes { get; init; } = 8 * Mebibyte;

    /// <summary>Characters of one line, and of a path, before it is cut.</summary>
    public int MostLineCharacters { get; init; } = 2000;

    /// <summary>The first batch of a file's lines is this small, so it is on screen sooner.</summary>
    public int FirstBatchLines { get; init; } = 500;

    /// <summary>The most lines in one batch: what the UI thread applies in one go (AC-6).</summary>
    public int BatchLines { get; init; } = 2000;

    /// <summary>The most batches of a file's lines in one second.</summary>
    public int BatchesPerSecond { get; init; } = 30;

    /// <summary>Throws when a bound is not positive: checked once, when the engine is made.</summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(BaselineBudget, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(BeforeTurnBudget, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(AfterTurnBudget, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(TreeChangingRetryDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(QuitGrace, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(DeletionGateWait, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MostFiles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MostListedFiles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MostBlobBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MostLines);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MostPatchBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MostLineCharacters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(FirstBatchLines);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BatchLines);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BatchesPerSecond);
    }
}
