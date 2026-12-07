using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Core.Changes;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0005, section 11.1 (AC-8): a thread's snapshots are one folder and its rows, and both go with the thread in
/// every way a thread is deleted, with or without the repository.
/// </summary>
public sealed class SnapshotDeletionTests : IAsyncDisposable
{
    private readonly SnapshotWorld _world = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Theory]
    [InlineData(WorkspaceRemoval.Keep)]
    [InlineData(WorkspaceRemoval.Remove)]
    public async Task Deleting_a_thread_removes_its_snapshot_store_whether_the_worktree_is_kept_or_removed(WorkspaceRemoval removal)
    {
        await _world.StartAsync();
        ThreadId kept = await RecordedThreadAsync();
        ThreadId doomed = await RecordedThreadAsync();
        SnapshotPlace place = _world.Place(doomed);
        string worktree = Fixture.Paths.WorktreeDirectory(_world.ProjectId, doomed.Value);
        Directory.Exists(place.StoreDirectory).ShouldBeTrue();
        _world.Git.SnapshotRefs(place).Count.ShouldBe(2);
        int calls = _world.Git.Calls.Count;

        await _world.Threads.DeleteAsync(doomed, removal, Token);

        // The refs, the objects and the private index are the folder; the rows went with the thread.
        Directory.Exists(_world.StoreFolder(doomed)).ShouldBeFalse();
        _world.Git.SnapshotRefs(place).ShouldBeEmpty();
        Fixture.Column("SELECT DISTINCT thread_id FROM git_snapshot").ShouldBe([kept.Value]);
        Fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{doomed.Value}'").ShouldBe(["0"]);
        Fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
        Directory.Exists(worktree).ShouldBe(removal == WorkspaceRemoval.Keep);

        // No git ran on the store to delete it (section 11.1), and the other thread's store is untouched.
        _world.Git.Calls.Skip(calls).ShouldBe([removal == WorkspaceRemoval.Keep ? "unlock" : "remove"]);
        Directory.Exists(_world.Place(kept).StoreDirectory).ShouldBeTrue();
        _world.Git.SnapshotRefs(_world.Place(kept)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_deletion_cut_short_removes_the_store_at_start()
    {
        await _world.StartAsync();
        ThreadId thread = await RecordedThreadAsync();
        _world.Git.UnlockWaitsFor = new TaskCompletionSource().Task;
        Task deleting = _world.Threads.DeleteAsync(thread, WorkspaceRemoval.Keep, Token);
        await Fixture.CommittedAsync(() => Fixture.Column("SELECT count(*) FROM thread")[0] == "0", "the thread's rows going");

        // Killed after the rows went and before any folder did: the record names the thread, and its folder is found from the id.
        Directory.Exists(_world.StoreFolder(thread)).ShouldBeTrue();
        deleting.IsCompleted.ShouldBeFalse();
        Fixture.Column("SELECT key FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["deletion.pending." + thread.Value]);
        await Fixture.StartAfterAKillAsync();

        Directory.Exists(_world.StoreFolder(thread)).ShouldBeFalse();
        Fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
        Fixture.Column("SELECT count(*) FROM git_snapshot").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_thread_of_a_moved_repository_still_loses_its_snapshots()
    {
        await _world.StartAsync();
        ThreadId thread = await RecordedThreadAsync();

        // The repository moved or was deleted (R-040): git can do nothing for the worktree.
        _world.Git.RemoveThrows = new GitOperationException(SnapshotCodes.RepositoryUnreachable);
        await _world.Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

        Directory.Exists(_world.StoreFolder(thread)).ShouldBeFalse();
        Fixture.Column("SELECT count(*) FROM git_snapshot").ShouldBe(["0"]);

        // The worktree's removal stays pending, as in 2c; nothing of the snapshots does.
        Fixture.Column("SELECT key FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["deletion.pending." + thread.Value]);
    }

    [Fact]
    public async Task An_orphan_snapshot_folder_is_swept()
    {
        const string Orphan = "0193a6f0c0de7000a0000000000000aa";
        await _world.StartAsync();
        ThreadId live = await RecordedThreadAsync();
        string orphaned = Path.Combine(Fixture.Paths.SnapshotDirectory(Orphan), "store.git", "objects", "ab", "cdef");
        Directory.CreateDirectory(Path.GetDirectoryName(orphaned)!);
        await File.WriteAllTextAsync(orphaned, "left by a thread that no longer exists", Token);

        await Fixture.RestartAsync();

        Directory.Exists(Fixture.Paths.SnapshotDirectory(Orphan)).ShouldBeFalse();
        Directory.Exists(_world.Place(live).StoreDirectory).ShouldBeTrue();
        await Fixture.CloseAsync();
        string log = string.Concat(Directory.GetFiles(Fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Orphans\":1,");
        log.ShouldNotContain(Orphan);
    }

    [Fact]
    public async Task Deleting_during_a_snapshot_cancels_it()
    {
        await _world.StartAsync();
        Fixture.Provider.Enqueue(_world.Editing(folder =>
        {
            SnapshotWorld.Write(folder, "notes.txt", "one\n");
            _world.Git.CaptureWaitsFor = new TaskCompletionSource().Task;
        }));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.Git.CalledAsync("capture", 2).WaitAsync(Patience.Limit, Token);

        await _world.Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

        _world.Git.CapturesCancelled.ShouldBe(1);
        Directory.Exists(_world.StoreFolder(thread)).ShouldBeFalse();
        Fixture.Column("SELECT count(*) FROM git_snapshot").ShouldBe(["0"]);
        Fixture.Column("SELECT count(*) FROM event").ShouldBe(["0"]);
        _world.Git.Calls.Count(call => call == "snapshot").ShouldBe(1, "the baseline's: no commit is written for a thread that is gone");
    }

    [Fact]
    public async Task Deleting_while_a_file_is_being_read_ends_the_read_and_both_streams()
    {
        await _world.StartAsync();
        ThreadId thread = await RecordedThreadAsync();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using IAsyncEnumerator<ChangesBatch> list = _world.Changes.ObserveAsync(thread, ChangesScope.ThisRound, stop.Token).GetAsyncEnumerator(stop.Token);
        (await list.MoveNextAsync()).ShouldBeTrue();
        ChangedFile file = ((ChangesReset)list.Current.Deltas[0]).Snapshot.Files.ShouldHaveSingleItem();
        _world.Git.PatchWaitsFor = new TaskCompletionSource().Task;
        await using IAsyncEnumerator<FileDiffBatch> lines = _world.Changes.ObserveFileAsync(thread, ChangesScope.ThisRound, file.Id, stop.Token).GetAsyncEnumerator(stop.Token);
        Task<bool> reading = lines.MoveNextAsync().AsTask();
        await _world.Git.CalledAsync("patch").WaitAsync(Patience.Limit, Token);

        try
        {
            await _world.Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

            // Both streams end when the thread is removed (section 9.1); the git that was reading was killed first.
            (await reading.WaitAsync(Patience.Limit, Token)).ShouldBeFalse();
            (await list.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeFalse();
            _world.Git.PatchesCancelled.ShouldBe(1);
            Directory.Exists(_world.StoreFolder(thread)).ShouldBeFalse();
            (await _world.OpenAsync(thread, ChangesScope.ThisRound, file.Id)).ShouldBeEmpty();
        }
        finally
        {
            // Review R3: a read this test left held (the patch never answers) is let go whatever was asserted.
            await stop.CancelAsync();
            await EndedAsync(reading);
        }
    }

    [Fact]
    public async Task Deleting_waits_for_a_git_that_is_slow_to_die_before_anything_is_removed()
    {
        await _world.StartAsync();
        ThreadId thread = await RecordedThreadAsync();
        ChangedFile file = (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.ShouldHaveSingleItem();
        _world.Git.PatchWaitsFor = new TaskCompletionSource().Task;

        // The git dies only once the deletion has begun to wait for it: a deletion that does not wait finds it still dying.
        TaskCompletionSource dies = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Git.PatchDiesWhen = dies.Task;
        Fixture.Signals.DeletionGateAwaited = () => dies.TrySetResult();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using IAsyncEnumerator<FileDiffBatch> lines = _world.Changes.ObserveFileAsync(thread, ChangesScope.ThisRound, file.Id, stop.Token).GetAsyncEnumerator(stop.Token);
        Task<bool> reading = lines.MoveNextAsync().AsTask();
        try
        {
            await _world.Git.CalledAsync("patch").WaitAsync(Patience.Limit, Token);

            await _world.Threads.DeleteAsync(thread, WorkspaceRemoval.Remove, Token);

            // The gate is held from the cancelling to the last folder (section 11.1): the git in the store had ended first.
            _world.Git.DyingAtSettle.ShouldBe([0]);
            (await reading.WaitAsync(Patience.Limit, Token)).ShouldBeFalse();
        }
        finally
        {
            dies.TrySetResult();
            await stop.CancelAsync();
            await EndedAsync(reading);
        }
    }

    [Theory]
    [InlineData(WorkspaceRemoval.Keep)]
    [InlineData(WorkspaceRemoval.Remove)]
    public async Task Deleting_does_not_wait_for_ever_for_a_git_that_will_not_end_and_the_next_start_removes_what_is_left(WorkspaceRemoval removal)
    {
        // Infosec F-2: the wait for the thread's gate has a bound. Past it the rows go, the folders stay while something
        // may still be in the store, and the record of what is still to be removed carries the work to the next start.
        Fixture.Changes = new ChangesOptions { DeletionGateWait = TimeSpan.FromMilliseconds(100) };
        await _world.StartAsync();
        ThreadId thread = await RecordedThreadAsync();
        string folder = _world.StoreFolder(thread);
        ChangedFile file = (await _world.ListAsync(thread, ChangesScope.ThisRound)).Files.ShouldHaveSingleItem();
        _world.Git.PatchWaitsFor = new TaskCompletionSource().Task;

        // A git that does not die until the deletion has returned: only the bound, the thing under test, ends the wait.
        TaskCompletionSource dies = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Git.PatchDiesWhen = dies.Task;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using IAsyncEnumerator<FileDiffBatch> lines = _world.Changes.ObserveFileAsync(thread, ChangesScope.ThisRound, file.Id, stop.Token).GetAsyncEnumerator(stop.Token);
        Task<bool> reading = lines.MoveNextAsync().AsTask();
        try
        {
            await _world.Git.CalledAsync("patch").WaitAsync(Patience.Limit, Token);

            // A hang guard only: without the bound the deletion would wait for ever.
            await _world.Threads.DeleteAsync(thread, removal, Token).WaitAsync(Patience.Limit, Token);

            _world.Git.Dying.ShouldBe(1);
            Fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
            Directory.Exists(folder).ShouldBeTrue();
            Fixture.Column("SELECT key FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["deletion.pending." + thread.Value]);
            dies.SetResult();
            (await reading.WaitAsync(Patience.Limit, Token)).ShouldBeFalse();
        }
        finally
        {
            dies.TrySetResult();
            await stop.CancelAsync();
            await EndedAsync(reading);
        }

        await Fixture.RestartAsync();

        Directory.Exists(folder).ShouldBeFalse();
        Fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_snapshot_folder_that_could_not_be_removed_is_said_in_the_log_and_removed_at_the_next_start()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Folder modes are set on Unix only.");
        await _world.StartAsync();
        ThreadId thread = await RecordedThreadAsync();
        string folder = _world.StoreFolder(thread);
        await File.WriteAllTextAsync(Path.Combine(folder, "index"), "the private index", Token);
        UnixFileMode usual = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        await _world.Threads.DeleteAsync(thread, WorkspaceRemoval.Keep, Token);

        Fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
        Directory.Exists(folder).ShouldBeTrue();
        Fixture.Column("SELECT key FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["deletion.pending." + thread.Value]);
        File.SetUnixFileMode(folder, usual);
        await Fixture.RestartAsync();

        Directory.Exists(folder).ShouldBeFalse();
        Fixture.Column("SELECT count(*) FROM setting WHERE key LIKE 'deletion.pending.%'").ShouldBe(["0"]);
        await Fixture.CloseAsync();
        string log = string.Concat(Directory.GetFiles(Fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"What\":\"snapshot folder\"");
    }

    /// <summary>A worktree thread whose one turn changed a file: a baseline and the turn's end are recorded.</summary>
    private async Task<ThreadId> RecordedThreadAsync()
    {
        Fixture.Provider.Enqueue(_world.Editing(folder => SnapshotWorld.Write(folder, "notes.txt", "one\n")));
        ThreadId thread = await _world.RunAsync(SnapshotWorld.Worktree);
        await _world.AttemptsAsync(thread, 2);
        return thread;
    }

    /// <summary>
    /// Review R3 and feature 0014: a read this test held is seen to its end before its stream is disposed, so a failed
    /// assertion above is reported as itself, not as a dispose of a stream whose read is still running.
    /// </summary>
    private static async Task EndedAsync(Task<bool> reading)
    {
        try
        {
            await reading.WaitAsync(Patience.Limit, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // Cancelled: ended.
        }
    }
}
