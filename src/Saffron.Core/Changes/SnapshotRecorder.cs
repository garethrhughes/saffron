using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Storage;

namespace Saffron.Core.Changes;

/// <summary>What one attempt at a snapshot came to.</summary>
internal abstract record SnapshotAttempt;

/// <summary>A commit and its ref are in the thread's store; the row and the event are still to be written.</summary>
/// <param name="Changed">The tree differs from the snapshot before it; null when there is none to compare with.</param>
/// <param name="Gap">An attempt failed since the snapshot before, or the store was lost and made again.</param>
internal sealed record SnapshotTaken(int N, string Kind, string Commit, TreeCapture Capture, bool? Changed, bool Gap, DateTimeOffset At) : SnapshotAttempt;

/// <summary>Before a turn, the folder is as the newest snapshot has it: nothing is written and no event is appended (section 6.1).</summary>
internal sealed record SnapshotNotNeeded : SnapshotAttempt;

/// <param name="Code">One of <see cref="SnapshotCodes"/>, never <see cref="SnapshotCodes.RefExists"/>.</param>
internal sealed record SnapshotFailed(string Kind, string Code) : SnapshotAttempt;

/// <summary>
/// Takes one snapshot of a thread's folder with Saffron's git (feature 0005, sections 3.4 and 6.3): the capture, the
/// decision to write, the commit and its ref. Whatever git, the file system or the clock does, the answer is a
/// <see cref="SnapshotAttempt"/>: a snapshot never changes a turn (AC-7). Only the caller's own cancellation is thrown.
/// The caller holds the thread's gate, and writes the row and the event.
/// </summary>
/// <param name="snapshotRoot">The folder that holds every thread's snapshot folder, in the data folder.</param>
internal sealed partial class SnapshotRecorder(IGitTool git, TimeProvider time, ChangesOptions options, string snapshotRoot, ILogger<SnapshotRecorder> logger)
{
    /// <summary>The codes a failed <c>snapshot</c> event may carry (section 6.3). Anything else git fails with is <c>git_failed</c>.</summary>
    private static readonly HashSet<string> EventCodes = new(StringComparer.Ordinal)
    {
        SnapshotCodes.GitMissing, SnapshotCodes.GitChanged, SnapshotCodes.TimedOut, SnapshotCodes.StoreFailed, SnapshotCodes.StoreChanged,
        SnapshotCodes.RepositoryUnreachable, SnapshotCodes.RepositoryUnsupported, SnapshotCodes.WorkspaceMissing, SnapshotCodes.TooManyFiles, SnapshotCodes.TooMuchData,
        SnapshotCodes.TooManyFilters, SnapshotCodes.TreeChanging, SnapshotCodes.GitFailed, SnapshotCodes.StoreWriteFailed,
    };

    /// <param name="kind">One of <see cref="SnapshotKinds"/>. Only <see cref="SnapshotKinds.BeforeTurn"/> may come to nothing.</param>
    /// <param name="rows">The thread's written snapshots, in <c>n</c> order.</param>
    /// <param name="gapPending">An attempt failed since the newest of <paramref name="rows"/>.</param>
    /// <param name="budget">How long the whole attempt may take before it is killed and recorded as <c>timed_out</c>.</param>
    public async Task<SnapshotAttempt> TakeAsync(
        SnapshotPlace place, string kind, IReadOnlyList<SnapshotRecord> rows, bool gapPending, TimeSpan budget, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = new(budget, time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            // The owner's alone, as the worktrees' folder is: the git tool makes a thread's own folder so, and would leave
            // the folder above it to the umask (X2d-I5). A failure here is a failed store, as any other.
            PrivateFiles.CreateDirectory(snapshotRoot);
            TreeCapture capture = await CaptureAsync(place, either.Token).ConfigureAwait(false);
            SnapshotRecord? newest = rows.Count == 0 ? null : rows[^1];

            // Section 6.3: a store that vanished was made again by this capture. Its snapshot has no parent, is always
            // written, and is marked as covering a gap; the rows before it name commits that are gone.
            bool storeLost = capture.StoreMade && newest is not null;
            // Feature 0051: the same tree, but no longer all of the folder, is written, so nothing takes the newest row for the whole of it.
            if (kind == SnapshotKinds.BeforeTurn && !storeLost && newest is not null && newest.TreeId == capture.Tree && (capture.IsWhole || !newest.IsWhole))
            {
                return new SnapshotNotNeeded();
            }

            int number = newest is null ? 0 : newest.N + 1;
            string? parent = storeLost ? null : newest?.CommitId;
            // To the millisecond, as the row keeps it: what is held in memory is then what a restart reads back.
            DateTimeOffset at = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
            string commit = await WriteAsync(place, new SnapshotCommit(number, kind, capture.Tree, parent, at), rows, either.Token).ConfigureAwait(false);
            bool? changed = newest is null || storeLost ? null : newest.TreeId != capture.Tree;
            return new SnapshotTaken(number, kind, commit, capture, changed, (gapPending && newest is not null) || storeLost, at);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Pause, Stop, Delete or the app leaving: not a failure, and no event is written for it.
            throw;
        }
        catch (OperationCanceledException)
        {
            return new SnapshotFailed(kind, SnapshotCodes.TimedOut);
        }
        catch (GitOperationException failure)
        {
            return new SnapshotFailed(kind, EventCodes.Contains(failure.Code) ? failure.Code : SnapshotCodes.GitFailed);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new SnapshotFailed(kind, SnapshotCodes.StoreFailed);
        }
#pragma warning disable CA1031 // AC-7: whatever a snapshot throws, a defect in the git tool included, the turn it brackets is not to know. The caller logs the code (1069).
        catch (Exception)
#pragma warning restore CA1031
        {
            return new SnapshotFailed(kind, SnapshotCodes.GitFailed);
        }
    }

    /// <summary>
    /// Z2d-2: a tree that was changing under git is tried once more after a wait. The second capture begins, as every
    /// capture does, with the sweep of what a git that died left in the store.
    /// </summary>
    private async Task<TreeCapture> CaptureAsync(SnapshotPlace place, CancellationToken cancellationToken)
    {
        try
        {
            return await git.CaptureTreeAsync(place, cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException failure) when (failure.Code == SnapshotCodes.TreeChanging)
        {
            await Task.Delay(options.TreeChangingRetryDelay, time, cancellationToken).ConfigureAwait(false);
            return await git.CaptureTreeAsync(place, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed record SnapshotCommit(int Number, string Kind, string Tree, string? Parent, DateTimeOffset At);

    /// <summary>
    /// Section 3.4, step 10: a ref that is already there was left by a crash between the ref and its row. Every ref with
    /// no row is deleted and the write tried once more.
    /// </summary>
    private async Task<string> WriteAsync(SnapshotPlace place, SnapshotCommit commit, IReadOnlyList<SnapshotRecord> rows, CancellationToken cancellationToken)
    {
        try
        {
            return await git.WriteSnapshotAsync(place, commit.Number, commit.Kind, commit.Tree, commit.Parent, commit.At, cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException failure) when (failure.Code == SnapshotCodes.RefExists)
        {
            HashSet<int> keep = [.. rows.Select(row => row.N)];
            int pruned = await git.PruneSnapshotRefsAsync(place, keep, cancellationToken).ConfigureAwait(false);
            RefsPruned(logger, pruned);
            return await git.WriteSnapshotAsync(place, commit.Number, commit.Kind, commit.Tree, commit.Parent, commit.At, cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(EventId = 1071, Level = LogLevel.Warning, Message = "Snapshot refs with no row pruned: {Count}")]
    private static partial void RefsPruned(ILogger logger, int count);
}
