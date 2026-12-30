using Saffron.Contracts.Changes;
using Saffron.Core.Git;
using Saffron.Core.Storage;

namespace Saffron.Core.Changes;

/// <summary>The two snapshots a scope compares (feature 0005, section 5, D-10).</summary>
internal sealed record SnapshotPair(SnapshotRecord From, SnapshotRecord To);

/// <summary>
/// Which two snapshots "This round" and "Whole thread" compare: the one place a round is defined, so a later slice can
/// make it a workflow round here and nowhere else.
/// </summary>
internal static class SnapshotPairs
{
    /// <summary>The pair for <paramref name="scope"/>, or null when the thread has no such pair yet. <paramref name="rows"/> are in <c>n</c> order.</summary>
    public static SnapshotPair? For(ChangesScope scope, IReadOnlyList<SnapshotRecord> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return scope == ChangesScope.WholeThread ? WholeThread(rows) : ThisRound(rows);
    }

    /// <summary>
    /// The thread's baseline and the snapshot that is its folder as a step begins, or null when either is missing. A first row that isn't the baseline (it failed) misses what changed
    /// before it; a newest row that isn't the step's own, when it wrote one, isn't the folder as it began.
    /// </summary>
    /// <param name="writtenBy">The step, when its own snapshot was written; null when none was needed, as the newest row is the folder already.</param>
    public static SnapshotPair? AtStart(IReadOnlyList<SnapshotRecord> rows, string? writtenBy)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows is [{ Kind: SnapshotKinds.Baseline } first, ..] && (writtenBy is null || rows[^1].StepExecutionId == writtenBy) ? new SnapshotPair(first, rows[^1]) : null;
    }

    /// <summary>The first snapshot against the newest of any kind.</summary>
    private static SnapshotPair? WholeThread(IReadOnlyList<SnapshotRecord> rows) => rows.Count < 2 ? null : new SnapshotPair(rows[0], rows[^1]);

    /// <summary>
    /// The newest turn's end against the snapshot numbered one below it: the before-turn marker when the folder moved
    /// between turns, else the turn before's end, else the baseline. A marker newer than every turn's end belongs to a
    /// turn that is still running, and is no round's end.
    /// </summary>
    private static SnapshotPair? ThisRound(IReadOnlyList<SnapshotRecord> rows)
    {
        for (int index = rows.Count - 1; index > 0; index--)
        {
            if (rows[index].Kind == SnapshotKinds.AfterTurn)
            {
                return rows[index - 1].N == rows[index].N - 1 ? new SnapshotPair(rows[index - 1], rows[index]) : null;
            }
        }

        return null;
    }
}
