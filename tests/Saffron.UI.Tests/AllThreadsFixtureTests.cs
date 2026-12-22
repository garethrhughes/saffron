using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0037: the fakes' side of All threads (AC-5, AC-7, AC-8, AC-11), which the UI stream builds against until the engine's
/// arrives, and the WsAll fixture with the frame's own rows.
/// </summary>
public sealed class AllThreadsFixtureTests
{
    private readonly FakeWorld _world = Fixtures.Create(Fixtures.WsAll)!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_fixture_opens_on_all_threads_with_the_frames_rows()
    {
        Fixtures.Names.ShouldContain(Fixtures.WsAll);
        _world.Workspace.Snapshot.Selection.ShouldBe(new AllThreadsSelected());

        AllThreadsReset reset = await ResetAsync();

        reset.RunningCap.ShouldBe(2);
        reset.Rows.Select(row => (row.Title, row.ProjectId, row.State, row.Reason)).ShouldBe(
        [
            ("Model calls behind a Provider", "saffron", ThreadState.NeedsYou, ThreadStateReason.Approval),
            ("Cover photo for the spring issue", null, ThreadState.NeedsYou, ThreadStateReason.HeldSend),
            ("Tighten the storage meter copy", "squirrel-notes", ThreadState.Failed, ThreadStateReason.None),
            ("Document the workflow file", "saffron", ThreadState.Working, ThreadStateReason.None),
            ("Infosec sweep of the provider layer", "saffron", ThreadState.Queued, ThreadStateReason.None),
            ("Print order question", null, ThreadState.Done, ThreadStateReason.None),
        ]);
        reset.Rows[0].Step.ShouldBe(new AllThreadsStep(2, "developer"));
        (reset.Rows[2].Failure, reset.Rows[2].CanRetry).ShouldBe((RunErrorKind.ProviderError, true));
        reset.Rows[4].QueueBlock.ShouldBe(SendBlock.None);
    }

    [Fact]
    public async Task Every_row_of_the_fixture_is_a_thread_that_opens_in_the_same_state()
    {
        foreach (AllThreadsRow row in (await ResetAsync()).Rows)
        {
            ThreadHeader header = _world.Threads.HeaderOf(row.Id).ShouldNotBeNull();
            (header.Title, header.State, header.Reason).ShouldBe((row.Title, row.State, row.Reason));
        }
    }

    [Fact]
    public async Task The_paused_fixture_has_two_threads_of_the_last_run_paused_until_a_resume_and_one_of_this_run_that_is_not()
    {
        FakeWorld world = Fixtures.Create(Fixtures.AllThreadsPaused)!;
        Blocks().ShouldBe([(Fixtures.QueuedThread, SendBlock.PausedSinceReopened), (Fixtures.PausedThread, SendBlock.PausedSinceReopened), (Fixtures.WaitingThread, SendBlock.None)]);

        await world.Threads.ResumeQueueAsync(Cancel);

        world.Threads.Resumes.ShouldBe(1);
        Blocks().Select(row => row.Item2).ShouldAllBe(block => block == SendBlock.None);

        List<(ThreadId, SendBlock)> Blocks() => [.. world.Workspace.AllThreads.Where(row => row.State == ThreadState.Queued).Select(row => (row.Id, row.QueueBlock))];
    }

    [Fact]
    public async Task Start_now_begins_a_queued_thread_once_and_stays_on_all_threads()
    {
        (await _world.Threads.StartNowAsync(Fixtures.QueuedThread, Cancel)).ShouldBe(SendBlock.None);
        (await _world.Threads.StartNowAsync(Fixtures.QueuedThread, Cancel)).ShouldBe(SendBlock.ThreadBusy);

        _world.Threads.NowStarts.ShouldBe([Fixtures.QueuedThread, Fixtures.QueuedThread]);
        (await RowAsync(Fixtures.QueuedThread)).State.ShouldBe(ThreadState.Working);
        _world.Workspace.Snapshot.Selection.ShouldBe(new AllThreadsSelected());
    }

    [Fact]
    public async Task A_refused_start_now_leaves_the_thread_queued()
    {
        _world.Threads.StartNowResult = SendBlock.SecretStoreLocked;

        (await _world.Threads.StartNowAsync(Fixtures.QueuedThread, Cancel)).ShouldBe(SendBlock.SecretStoreLocked);

        (await RowAsync(Fixtures.QueuedThread)).State.ShouldBe(ThreadState.Queued);
    }

    [Fact]
    public async Task A_queued_thread_takes_no_message_retry_or_pause()
    {
        SendBlock sent = await _world.Threads.SendAsync(Fixtures.QueuedThread, "hello", Cancel);
        SendBlock retried = await _world.Threads.RetryAsync(Fixtures.QueuedThread, note: null, Cancel);
        await _world.Threads.PauseAsync(Fixtures.QueuedThread, Cancel);

        (sent, retried).ShouldBe((SendBlock.Queued, SendBlock.Queued));
        _world.Threads.HeaderOf(Fixtures.QueuedThread)!.State.ShouldBe(ThreadState.Queued);
    }

    [Fact]
    public async Task Retry_sets_the_failed_row_working_with_no_failure()
    {
        await _world.Threads.RetryAsync(Fixtures.StorageMeterThread, note: null, Cancel);

        AllThreadsRow row = await RowAsync(Fixtures.StorageMeterThread);
        (row.State, row.Failure, row.CanRetry).ShouldBe((ThreadState.Working, null, false));
    }

    [Fact]
    public async Task A_deleted_thread_leaves_the_rows()
    {
        await _world.Threads.DeleteAsync(Fixtures.QueuedThread, Cancel);

        (await ResetAsync()).Rows.ShouldNotContain(row => row.Id == Fixtures.QueuedThread);
    }

    [Fact]
    public async Task A_started_thread_is_a_row_and_the_selection()
    {
        ThreadStarted started = (await _world.Threads.StartAsync(new ProjectSource("fragile"), "Check the glass", Cancel)).ShouldBeOfType<ThreadStarted>();

        AllThreadsRow row = await RowAsync(started.Id);
        (row.Title, row.ProjectId, row.State).ShouldBe(("Check the glass", "fragile", ThreadState.Working));
        _world.Workspace.Snapshot.Selection.ShouldBe(new ThreadSelected(started.Id));
    }

    [Fact]
    public async Task An_observer_gets_a_reset_and_then_each_change()
    {
        await using IAsyncEnumerator<AllThreadsDeltaBatch> rows = _world.Workspace.ObserveAllThreadsAsync(Cancel).GetAsyncEnumerator(Cancel);
        await rows.MoveNextAsync();
        rows.Current.Deltas.ShouldHaveSingleItem().ShouldBeOfType<AllThreadsReset>();

        await _world.RunSettings.SetRunningCapAsync(3, Cancel);
        await rows.MoveNextAsync();
        rows.Current.Deltas.ShouldBe([new RunningCapChanged(3)]);

        await _world.Threads.DeleteAsync(Fixtures.QueuedThread, Cancel);
        await rows.MoveNextAsync();
        rows.Current.Deltas.ShouldBe([new AllThreadsRowRemoved(Fixtures.QueuedThread)]);
        (await ResetAsync()).RunningCap.ShouldBe(3);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    [InlineData(11, 2)]
    public async Task The_cap_is_one_to_ten_and_any_other_is_refused(int cap, int kept)
    {
        RunSettings after = await _world.RunSettings.SetRunningCapAsync(cap, Cancel);

        after.ShouldBe(new RunSettings(kept, Notifications: true));
        (await _world.RunSettings.ReadAsync(Cancel)).ShouldBe(after);
    }

    [Fact]
    public async Task The_notifications_switch_is_kept()
    {
        await _world.RunSettings.SetNotificationsAsync(false, Cancel);

        (await _world.RunSettings.ReadAsync(Cancel)).ShouldBe(new RunSettings(RunSettings.DefaultCap, Notifications: false));
    }

    private async Task<AllThreadsReset> ResetAsync()
    {
        await foreach (AllThreadsDeltaBatch batch in _world.Workspace.ObserveAllThreadsAsync(Cancel))
        {
            return batch.Deltas.ShouldHaveSingleItem().ShouldBeOfType<AllThreadsReset>();
        }

        throw new InvalidOperationException("No reset.");
    }

    private async Task<AllThreadsRow> RowAsync(ThreadId id) => (await ResetAsync()).Rows.Single(row => row.Id == id);
}
