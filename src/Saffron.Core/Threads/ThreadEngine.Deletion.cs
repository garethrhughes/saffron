using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Workspace;

namespace Saffron.Core.Threads;

/// <summary>
/// Deleting a thread, and finishing at start-up what a deletion could not finish (feature brief 0001, section
/// 3.5). The rows go first, in one transaction that also records that the thread's folders are still to go.
/// From then on the thread does not exist: it is gone from the list, because nothing of it can be shown. Its
/// folders are removed next; if one cannot be (its process slow to die and holding a file) or the app is
/// killed first, the record stays, the failure is in the log, and the next start removes them. The record is
/// what makes that certain: a folder with no row could be found by looking, but the files a runtime keeps
/// outside the data folder could not.
///
/// The rows go first, not last, because the other order fails worse: a thread whose transcript is gone but
/// whose row is still there would be shown, and sent to, with no session behind it.
/// </summary>
internal sealed partial class ThreadEngine
{
    public const string PendingDeletionPrefix = "deletion.pending.";

    private const int ThreadIdLength = 32;
    private const string ThreadsFolderProbe = "00000000000000000000000000000000";

    /// <summary>
    /// At start, before any thread can be used: finish the deletions that were cut short, then remove any folder
    /// under the scratch and provider roots that belongs to no thread (a kill while a thread was being made).
    /// A live thread's folders are never touched. Counts only are logged.
    /// </summary>
    public async Task SweepAsync(CancellationToken cancellationToken)
    {
        // Feature 0055, AC-14: no thread's kept /tmp outlives the run of the app. What is there is out of every command's reach from here on; its deletion is waited for by nobody.
        _ = commands.SweepTemporaries(paths.TemporaryRoot);

        HashSet<string> live = [.. catalog.All().Select(entry => entry.Id)];
        int stillUsed = 0;
        int unfinished = 0;
        int orphans = 0;
        int failures = 0;

        // Feature 0004, section 4.1, step 5: worktrees made for threads that were never written.
        (int workspacesFinished, int workspacesFailed) = await SweepPendingWorkspacesAsync(live, cancellationToken).ConfigureAwait(false);

        IReadOnlyDictionary<string, string> pending = await store.ReadSettingsAsync(PendingDeletionPrefix, cancellationToken).ConfigureAwait(false);
        foreach ((string key, string value) in pending)
        {
            string threadId = key[PendingDeletionPrefix.Length..];
            if (live.Contains(threadId) || !IsThreadId(threadId))
            {
                continue;
            }

            PendingDeletion record = ReadPending(value) ?? new PendingDeletion(provider.Id.Value, Session: null, At: 0);
            if (ShellHost.IsUsed(paths.ScratchDirectory(threadId)) || (record is { RemoveWorktree: true, Worktree: { } worktree } && ShellHost.IsUsed(worktree.Path)))
            {
                // Feature 0045, AC-5a: something that couldn't be ended with the thread's shell still works there. All of the thread's folders wait for the next start.
                live.Add(threadId);
                stillUsed++;
                continue;
            }

            if (await RemoveFilesAsync(threadId, record, isStart: true).ConfigureAwait(false))
            {
                await store.WriteAsync(new WriteCommand([new SetSetting(key, ValueJson: null, time.GetUtcNow())], Flush: true) { Scrub = true }, CancellationToken.None).ConfigureAwait(false);
                unfinished++;
            }
            else
            {
                failures++;
            }
        }

        foreach (string folder in Folders(paths.ScratchRoot))
        {
            if (!live.Contains(Path.GetFileName(folder)))
            {
                Count(TryDelete(folder), ref orphans, ref failures);
            }
        }

        // 4b: blob folders of threads that no longer exist (feature 0002, section 4.6).
        foreach (string folder in Folders(paths.BlobRoot))
        {
            if (!live.Contains(Path.GetFileName(folder)))
            {
                Count(TryDelete(folder), ref orphans, ref failures);
            }
        }

        // 4c: snapshot folders of threads that no longer exist (feature 0005, section 11.1).
        foreach (string folder in Folders(paths.SnapshotRoot))
        {
            if (!live.Contains(Path.GetFileName(folder)))
            {
                Count(TryDelete(folder), ref orphans, ref failures);
            }
        }

        // 4d: run folders of threads that no longer exist (feature 0007, AC-9).
        foreach (string folder in Folders(paths.RunRoot))
        {
            if (!live.Contains(Path.GetFileName(folder)))
            {
                Count(TryDelete(folder), ref orphans, ref failures);
            }
        }

        // 4e: report folders of threads that no longer exist (ADR 0063, point 10).
        foreach (string folder in Folders(paths.ReportRoot))
        {
            if (!live.Contains(Path.GetFileName(folder)))
            {
                Count(TryDelete(folder), ref orphans, ref failures);
            }
        }

        foreach (string providerFolder in Folders(paths.ProviderRoot))
        {
            string providerId = Path.GetFileName(providerFolder);
            string? threads = ThreadsFolder(providerId);
            if (threads is null)
            {
                continue;
            }

            foreach (string folder in Folders(threads))
            {
                string threadId = Path.GetFileName(folder);
                if (live.Contains(threadId))
                {
                    continue;
                }

                // Through the provider when it is this one's and the name is a thread's, so that what its
                // runtime kept outside the data folder goes too; otherwise the folder itself.
                bool removed = IsThreadId(threadId) && providerId == provider.Id.Value
                    ? await RemoveProviderFilesAsync(threadId, providerId, session: null).ConfigureAwait(false)
                    : TryDelete(folder);
                Count(removed, ref orphans, ref failures);
            }
        }

        if (stillUsed > 0)
        {
            FoldersStillUsed(logger, stillUsed);
        }

        if (unfinished + orphans + failures > 0)
        {
            Swept(logger, unfinished, orphans, failures);
        }

        if (workspacesFinished + workspacesFailed > 0)
        {
            PendingFinished(logger, workspacesFinished, workspacesFailed);
        }
    }

    private static void Count(bool removed, ref int done, ref int failed)
    {
        if (removed)
        {
            done++;
        }
        else
        {
            failed++;
        }
    }

    private static bool IsThreadId(string name) => name.Length == ThreadIdLength && name.All(char.IsAsciiHexDigitLower);

    private static PendingDeletion? ReadPending(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, EventJson.Default.PendingDeletion);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string[] Folders(string parent)
    {
        try
        {
            return Directory.Exists(parent) ? Directory.GetDirectories(parent) : [];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool TryDelete(string folder)
    {
        try
        {
            PrivateFiles.DeleteDirectory(folder);
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The folder that holds one provider's per-thread folders, or null when the name is not one a provider id can be.</summary>
    private string? ThreadsFolder(string providerId)
    {
        try
        {
            return Path.GetDirectoryName(paths.ProviderStateDirectory(providerId, ThreadsFolderProbe));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Everything a thread owned, in the order of feature brief 0001, section 3.5.</summary>
    private async Task<DeletionResult> DeleteCoreAsync(ThreadEntry entry, WorkspaceRemoval removal)
    {
        ActiveTurn? turn;
        string? notification;
        using (entry.Enter())
        {
            if (entry.Deleted)
            {
                return DeletionResult.Done;
            }

            entry.Deleted = true;
            if (entry.State == ThreadState.Queued)
            {
                // Feature 0037, AC-7: it holds no place while its folders are being removed; those behind it need not wait for that.
                Slots.Remove(entry);
            }

            // Feature 0036, AC-11: deleting the thread stops its checks wait; its row goes with the thread's (ON DELETE CASCADE).
            entry.ChecksWait?.Cancel();
            turn = entry.Turn;
            notification = TakeNotification(entry);
        }

        // Feature 0045, AC-5a: its shells end while the rest does, and before any folder is removed. No new one starts.
        Task<Contracts.Shells.ShellPrograms> shells = Shells.EndThreadAsync(new ThreadId(entry.Id));

        // Feature 0016, feature 0037: its notification goes with the thread.
        Withdraw(entry, notification);

        // 1. The running turn. Its completion is the provider's own: every process it started is dead by then,
        // so nothing is still writing the files that are about to be removed.
        if (turn is not null)
        {
            turn.Stop(StopReason.Delete);
            await new Hosting.SignalledAwait(turn.Completion, Signals.TurnEndAwaited);
        }

        // 1a (feature 0029). Its title call is stopped and waited for: a late answer then finds the thread deleted.
        await StopNamingAsync(entry).ConfigureAwait(false);

        // Feature 0046, AC-12b: a safeguard. The turn's end has already waited for its check.
        await StopCheckingAsync(entry).ConfigureAwait(false);

        // 1b (feature 0005, section 11.1). A snapshot or a diff of the thread that is running is cancelled, and the gate
        // is held until the thread's folders have gone, so no git of Saffron's is in the store while it is removed.
        CancellationTokenSource snapshots;
        using (entry.Enter())
        {
            snapshots = entry.SnapshotStop;
        }

        await snapshots.CancelAsync().ConfigureAwait(false);

        // Infosec F-2: the wait has a bound. Whatever still holds the gate past it (a git that will not end) may be in
        // the store, so the folders are not touched now: the rows go, and the record written with them carries the
        // folders to the next start, when nothing of the old process is left.
        bool held = entry.SnapshotGate.Wait(0);
        if (!held)
        {
            Signals.DeletionGateAwaited?.Invoke();
            held = await entry.SnapshotGate.WaitAsync(changes.DeletionGateWait).ConfigureAwait(false);
        }

        try
        {
            Contracts.Shells.ShellPrograms left = await shells.ConfigureAwait(false);
            await DeleteRowsAndFilesAsync(entry, removal, removeFiles: held && !left.Any).ConfigureAwait(false);
            return new DeletionResult(left);
        }
        finally
        {
            if (held)
            {
                entry.SnapshotGate.Release();
            }
        }
    }

    private async Task DeleteRowsAndFilesAsync(ThreadEntry entry, WorkspaceRemoval removal, bool removeFiles)
    {
        // 2 and 3. The rows (the foreign keys cascade), and in the same transaction the record that its folders are still to be
        // removed.
        DateTimeOffset now = time.GetUtcNow();
        string pendingKey = PendingDeletionPrefix + entry.Id;
        // 0 (feature 0003, section 5.3). A recorded process tree of the thread is killed and forgotten, so no command is
        // still writing into a folder that is about to go.
        List<WriteOp> ops = await KillThreadTreesAsync(entry.Id).ConfigureAwait(false);

        // Review E: Remove deletes the branch only at the tip it has now, when the user chose; recorded for a removal cut short.
        string? tip = removal == WorkspaceRemoval.Remove && WorktreeLeft(entry) is WorktreeRecord chosen
            ? await BranchTipQuietlyAsync(chosen).ConfigureAwait(false)
            : null;
        PendingDeletion pending = Pending(entry, removal, now, tip);
        ops.AddRange(
        [
            new DeleteThread(entry.Id),
            new SetSetting(pendingKey, JsonSerializer.Serialize(pending, EventJson.Default.PendingDeletion), now),
        ]);
        try
        {
            await store.WriteAsync(new WriteCommand(ops, Flush: true), CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Nothing was deleted: the thread is still there, whole, and can be deleted again.
            using (entry.Enter())
            {
                entry.Deleted = false;
                entry.TakePlaceAgain();

                // Its snapshots and diffs can run again. The cancelled source is left to the collector: a reader may still hold its token.
                entry.SnapshotStop = new CancellationTokenSource();
            }

            Shells.AllowAgain(new ThreadId(entry.Id));

            throw;
        }

        // The rows are gone, so the thread is: the list and every observer are told now, whatever becomes of
        // the folders.
        catalog.Remove(entry);
        Slots.Remove(entry);
        Shells.Forget(new ThreadId(entry.Id));
        projects.Publish(entry.ProjectId);
        using (entry.Enter())
        {
            foreach (ThreadSubscription subscriber in entry.Subscribers)
            {
                subscriber.Post(new ThreadRemoved());
                subscriber.Complete();
            }
        }

        entry.LogRows.CompleteAll();
        entry.StageEvents.CompleteAll();
        entry.ChangeTicks.CompleteAll();

        if (!removeFiles)
        {
            FilesLeftForNextStart(logger, entry.Id);
            return;
        }

        // 4, 5 and 6. The working directory, and what the provider's runtime wrote in its state folder and outside it.
        if (await RemoveFilesAsync(entry.Id, pending, isStart: false).ConfigureAwait(false))
        {
            // The record names the branch, and so words of the first message: it goes as the thread's rows did.
            await store.WriteAsync(new WriteCommand([new SetSetting(pendingKey, ValueJson: null, time.GetUtcNow())], Flush: true) { Scrub = true }, CancellationToken.None).ConfigureAwait(false);
            ThreadDeleted(logger, entry.Id);
        }
    }

    /// <summary>What a deletion must still do, recorded with the row delete (feature 0004, section 4.5, step 1).</summary>
    private static PendingDeletion Pending(ThreadEntry entry, WorkspaceRemoval removal, DateTimeOffset at, string? branchTip) => new(
        entry.ProviderId, entry.Session, at.ToUnixTimeMilliseconds(),
        WorktreeLeft(entry) is WorktreeRecord worktree ? worktree with { BranchTip = branchTip } : null,
        RemoveWorktree: removal == WorkspaceRemoval.Remove,
        entry.Workspace?.WorkingDirectory,
        WorkingDirectoryShared: entry.Workspace is { Kind: WorkspaceKind.Checkout });

    /// <summary>
    /// The thread's worktree, or null when it has none: a Scratchpad or My checkout thread, or one whose worktree was removed after its pull
    /// request merged (feature 0036, AC-12), whose branch name a new branch may have since taken.
    /// </summary>
    private static WorktreeRecord? WorktreeLeft(ThreadEntry entry) =>
        entry.Workspace is { Kind: WorkspaceKind.Worktree } worktree && entry.PullRequest is not { State: PullRequestStates.Removed } ? WorktreeOf(worktree) : null;

    /// <summary>The branch's tip, or null when git cannot say: a removal then deletes the branch as before.</summary>
    private async Task<string?> BranchTipQuietlyAsync(WorktreeRecord worktree)
    {
        try
        {
            return await git.BranchTipAsync(worktree, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is GitOperationException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Removes a thread's folders, and settles its worktree as the user chose (feature 0004, section 4.5). Each is tried
    /// whatever became of the others; a failure is logged with the thread's id and the kind of exception, never its
    /// message. True when nothing is left.
    /// </summary>
    private async Task<bool> RemoveFilesAsync(string threadId, PendingDeletion record, bool isStart)
    {
        bool worktreeSettled = record.Worktree is not WorktreeRecord worktree || await SettleWorktreeAsync(threadId, worktree, record.RemoveWorktree).ConfigureAwait(false);
        string providerId = record.ProviderId;
        string? session = record.Session;
        bool scratchGone;
        try
        {
            PrivateFiles.DeleteDirectory(paths.ScratchDirectory(threadId));
            scratchGone = true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FilesNotRemoved(logger, threadId, "working folder", failure.GetType().Name);
            scratchGone = false;
        }

        // 4b. Its blobs: one folder (feature 0002, section 4.6).
        bool blobsGone;
        try
        {
            PrivateFiles.DeleteDirectory(paths.BlobDirectory(threadId));
            blobsGone = true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FilesNotRemoved(logger, threadId, "blob folder", failure.GetType().Name);
            blobsGone = false;
        }

        // 4c. Its snapshots: the store, its refs and objects, and the private index are one folder (feature 0005, section
        // 11.1, AC-8). No git runs and the repository is not needed; the path comes from the thread's id alone.
        bool snapshotsGone;
        try
        {
            PrivateFiles.DeleteDirectory(paths.SnapshotDirectory(threadId));
            snapshotsGone = true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FilesNotRemoved(logger, threadId, "snapshot folder", failure.GetType().Name);
            snapshotsGone = false;
        }

        // 4d. Its run folder: the instructions and skill files written from its copy (feature 0007, AC-9).
        bool runGone;
        try
        {
            PrivateFiles.DeleteDirectory(paths.RunDirectory(threadId));
            runGone = true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FilesNotRemoved(logger, threadId, "run folder", failure.GetType().Name);
            runGone = false;
        }

        // 4e. Its reports, kept in Saffron's store (ADR 0063, point 10). One saved to the project by hand is the user's.
        bool reportsGone;
        try
        {
            PrivateFiles.DeleteDirectory(paths.ReportDirectory(threadId));
            reportsGone = true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FilesNotRemoved(logger, threadId, "report folder", failure.GetType().Name);
            reportsGone = false;
        }

        // 4f. Its kept /tmp (feature 0055, AC-14): at start the sweep under way has it, and so has each later one while any of it is left.
        bool temporaryGone = isStart || await commands.DeleteTemporaryAsync(paths.TemporaryDirectory(threadId)).ConfigureAwait(false);
        if (!temporaryGone)
        {
            FilesNotRemoved(logger, threadId, "temporary folder", nameof(IOException));
        }

        return await RemoveProviderFilesAsync(threadId, providerId, session, record.WorkingDirectory, record.WorkingDirectoryShared).ConfigureAwait(false) && scratchGone && blobsGone
            && snapshotsGone && runGone && reportsGone && temporaryGone && worktreeSettled;
    }

    private async Task<bool> RemoveProviderFilesAsync(string threadId, string providerId, string? session, string? workingDirectory = null, bool shared = false)
    {
        try
        {
            // The folder is under the id of the provider the thread was made with, whichever provider is
            // current. Only that provider knows what else its runtime wrote; another's folder is removed as it is.
            string state = paths.ProviderStateDirectory(providerId, threadId);
            if (providerId == provider.Id.Value)
            {
                await provider.DeleteSessionDataAsync(new SessionDataRef(session, workingDirectory ?? paths.ScratchDirectory(threadId), state, threadId, shared), CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                PrivateFiles.DeleteDirectory(state);
            }

            return true;
        }
#pragma warning disable CA1031 // Whatever an adapter throws while removing its files, the outcome is the same: they are still to be removed, and that is recorded.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            FilesNotRemoved(logger, threadId, "provider files", failure.GetType().Name);
            return false;
        }
    }
}
