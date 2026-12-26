using System.Diagnostics;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Shouldly;
using Xunit;
using ThreadState = Saffron.Contracts.Threads.ThreadState;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Feature brief 0001, section 3.3 and AC-22.</summary>
public sealed class WritePathTests : IAsyncDisposable
{
    private const int SqliteConstraint = 19;

    private static readonly TimeSpan BatchWindow = TimeSpan.FromMilliseconds(50);

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_flushed_command_is_committed_when_its_write_completes()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();

        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new AppendEvent(_fixture.Event("t1", 1))], Flush: true), Token);

        _fixture.Count("thread").ShouldBe(1);
        _fixture.Count("event").ShouldBe(1);
    }

    [Fact]
    public async Task An_ordinary_command_waits_for_the_batch_window_and_commits_with_what_arrived_in_it()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        Task<int> committed = NextBatch(store);

        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 1))], Flush: false), Token);
        _fixture.Time.Advance(BatchWindow - TimeSpan.FromMilliseconds(1));
        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 2))], Flush: false), Token);
        committed.IsCompleted.ShouldBeFalse();
        _fixture.Count("event").ShouldBe(0);
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));

        (await committed.WaitAsync(Token)).ShouldBe(2);
        _fixture.Count("event").ShouldBe(2);
    }

    [Fact]
    public async Task A_flush_commits_everything_queued_before_it()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: false), Token);
        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 1))], Flush: false), Token);

        await store.FlushAsync(Token);

        _fixture.Count("event").ShouldBe(1);
    }

    [Fact]
    public async Task Only_the_newest_checkpoint_of_a_message_in_a_batch_is_kept()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new OpenInFlight(_fixture.InFlight("t1", 2))], Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new CheckpointInFlight("t1", 2, "one", _fixture.Time.GetUtcNow())], Flush: false), Token);
        await store.WriteAsync(new WriteCommand([new CheckpointInFlight("t1", 2, "one two", _fixture.Time.GetUtcNow())], Flush: false), Token);
        await store.FlushAsync(Token);

        (await store.ReadInFlightAsync(Token)).ShouldHaveSingleItem().Text.ShouldBe("one two");
    }

    [Fact]
    public async Task Closing_a_message_puts_its_event_at_the_reserved_number_and_removes_the_in_flight_row()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new OpenInFlight(_fixture.InFlight("t1", 4, "partial"))], Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new CloseInFlight(_fixture.Event("t1", 4, payload: """{"text":"whole"}"""))], Flush: true), Token);

        (await store.ReadInFlightAsync(Token)).ShouldBeEmpty();
        (await store.ReadEventsAsync("t1", long.MaxValue, 10, [], Token)).ShouldHaveSingleItem().Seq.ShouldBe(4);
    }

    [Fact]
    public async Task What_was_not_committed_when_the_process_died_is_all_that_is_lost()
    {
        SqliteThreadStore abandoned = await _fixture.OpenAsync();
        await abandoned.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new OpenInFlight(_fixture.InFlight("t1", 2))], Flush: true), Token);
        Task<int> committed = NextBatch(abandoned);
        await abandoned.WriteAsync(new WriteCommand([new CheckpointInFlight("t1", 2, "sent before the window", _fixture.Time.GetUtcNow())], Flush: false), Token);
        _fixture.Time.Advance(BatchWindow);
        await committed.WaitAsync(Token);
        await abandoned.WriteAsync(new WriteCommand([new CheckpointInFlight("t1", 2, "sent before the window, and after it", _fixture.Time.GetUtcNow())], Flush: false), Token);

        // The writer is not closed: a second store opens the same file, as the next launch would after a kill.
        SqliteThreadStore reopened = await _fixture.OpenAsync();

        (await reopened.ReadInFlightAsync(Token)).ShouldHaveSingleItem().Text.ShouldBe("sent before the window");
    }

    [Fact]
    public async Task Deleting_a_thread_removes_its_events_and_its_in_flight_row()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertThread(_fixture.Thread("t2")), new AppendEvent(_fixture.Event("t1", 1)), new AppendEvent(_fixture.Event("t2", 1)), new OpenInFlight(_fixture.InFlight("t1", 2))], Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new DeleteThread("t1")], Flush: true), Token);

        _fixture.Count("thread").ShouldBe(1);
        _fixture.Count("event", "thread_id = 't1'").ShouldBe(0);
        _fixture.Count("event", "thread_id = 't2'").ShouldBe(1);
        _fixture.Count("message_in_flight").ShouldBe(0);
    }

    /// <summary>
    /// A deletion ends by removing the record of the folders it still had to remove, which names the worktree's branch, and so words of the thread's first
    /// message. Its bytes must go as the thread's do, and not when Saffron next closes (feature brief 0001, section 3.5).
    /// </summary>
    [Fact]
    public async Task A_setting_that_is_removed_and_scrubbed_leaves_nothing_in_the_files()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new DeleteThread("t1"), new SetSetting("pending_deletion.t1", "\"saffron/words-of-the-message\"", _fixture.Time.GetUtcNow())], Flush: true), Token);
        _fixture.Count("setting", "value_json LIKE '%words-of-the-message%'").ShouldBe(1);

        await store.WriteAsync(new WriteCommand([new SetSetting("pending_deletion.t1", ValueJson: null, _fixture.Time.GetUtcNow())], Flush: true) { Scrub = true }, Token);

        Directory.EnumerateFiles(_fixture.Directory).Where(file => File.ReadAllBytes(file).AsSpan().IndexOf("words-of-the-message"u8) >= 0).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_command_that_cannot_be_written_is_reported_and_the_rest_of_its_batch_is_kept()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        List<StoreWriteFailure> failures = [];
        store.WriteFailed = failures.Add;
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new AppendEvent(_fixture.Event("t1", 1))], Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 1))], Flush: false, ThreadId: "t1"), Token);
        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 2))], Flush: false, ThreadId: "t1"), Token);
        await store.FlushAsync(Token);

        failures.ShouldBe([new StoreWriteFailure("t1", SqliteConstraint)]);
        _fixture.Count("event").ShouldBe(2);
    }

    [Fact]
    public async Task A_flushed_command_that_cannot_be_written_throws_with_the_result_code()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();

        StoreWriteException refused = await Should.ThrowAsync<StoreWriteException>(async () =>
            await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("no-such-thread", 1))], Flush: true), Token));

        refused.ResultCode.ShouldBe(SqliteConstraint);
    }

    /// <summary>The engine's handlers run on the writer's task. Whatever one throws, the writer goes on: a later write must not wait for ever.</summary>
    [Fact]
    public async Task A_handler_that_throws_does_not_stop_the_writer()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        store.BatchCommitted = _ => throw new InvalidOperationException("a handler broke");
        store.WriteFailed = _ => throw new InvalidOperationException("another handler broke");
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new AppendEvent(_fixture.Event("t1", 1))], Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 1))], Flush: false, ThreadId: "t1"), Token);
        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 2))], Flush: true), Token).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Token);
        await store.FlushAsync(Token).WaitAsync(TimeSpan.FromSeconds(20), Token);

        _fixture.Count("event").ShouldBe(2);
    }

    [Fact]
    public async Task A_batch_that_fails_for_a_reason_that_is_not_the_databases_fails_its_callers_and_the_writer_goes_on()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);

        await Should.ThrowAsync<StoreWriteException>(async () =>
            await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 1)), null!], Flush: true), Token).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Token));
        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 2))], Flush: true), Token).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Token);

        _fixture.Count("event").ShouldBe(1);
        _fixture.Count("event", "seq = 2").ShouldBe(1);
    }

    /// <summary>If the writer's loop itself ever ends, whoever was waiting is told and every later write fails at once, with a line in the log: nothing hangs on a writer that is not there.</summary>
    [Fact]
    public async Task If_the_writer_stops_what_was_waiting_is_failed_and_later_writes_fail_at_once()
    {
        BreakableTime time = new();
        SqliteThreadStore store = await _fixture.OpenAsync(time);
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        TaskCompletionSource<StoreWriteFailure> failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.WriteFailed = failure => failed.TrySetResult(failure);

        await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 1))], Flush: false, ThreadId: "t1"), Token);
        time.Broken = true;

        (await failed.Task.WaitAsync(TimeSpan.FromSeconds(20), Token)).ThreadId.ShouldBe("t1");
        time.Broken = false;
        await Should.ThrowAsync<StoreWriteException>(async () => await store.WriteAsync(new WriteCommand([new AppendEvent(_fixture.Event("t1", 2))], Flush: true), Token));
        await Should.ThrowAsync<StoreWriteException>(() => store.FlushAsync(Token));
    }

    [Fact]
    public async Task Settings_are_read_by_the_start_of_their_key()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        DateTimeOffset now = _fixture.Time.GetUtcNow();
        await store.WriteAsync(new WriteCommand([new SetSetting("deletion.pending.a", "1", now), new SetSetting("deletion.pending.b", "2", now), new SetSetting("deletion%pending.c", "3", now), new SetSetting("other", "4", now)], Flush: true), Token);

        (await store.ReadSettingsAsync("deletion.pending.", Token)).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ShouldBe(new Dictionary<string, string> { ["deletion.pending.a"] = "1", ["deletion.pending.b"] = "2" });
    }

    [Fact]
    public async Task A_threads_session_can_be_forgotten()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new SetThreadSession("t1", "session-1", _fixture.Time.GetUtcNow())], Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new SetThreadSession("t1", null, _fixture.Time.GetUtcNow())], Flush: true), Token);

        (await store.ReadThreadsAsync(Token)).ShouldHaveSingleItem().ProviderSession.ShouldBeNull();
    }

    [Fact]
    public async Task A_threads_title_can_be_replaced_without_moving_its_last_activity()
    {
        // Feature 0029: the small model's title replaces the first-line title; the thread's place in the lists stays.
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        ThreadRecord before = (await store.ReadThreadsAsync(Token)).ShouldHaveSingleItem();

        await store.WriteAsync(new WriteCommand([new SetThreadTitle("t1", "Fix the login redirect")], Flush: true), Token);

        ThreadRecord thread = (await store.ReadThreadsAsync(Token)).ShouldHaveSingleItem();
        thread.Title.ShouldBe("Fix the login redirect");
        thread.UpdatedAt.ShouldBe(before.UpdatedAt);
    }

    [Fact]
    public async Task Thread_rows_keep_their_state_reason_and_session()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new UpdateThreadState("t1", ThreadState.Stopped, ThreadStateReason.Paused, _fixture.Time.GetUtcNow()), new SetThreadSession("t1", "session-1", _fixture.Time.GetUtcNow())], Flush: true), Token);

        ThreadRecord thread = (await store.ReadThreadsAsync(Token)).ShouldHaveSingleItem();
        thread.State.ShouldBe(ThreadState.Stopped);
        thread.Reason.ShouldBe(ThreadStateReason.Paused);
        thread.ProviderSession.ShouldBe("session-1");
    }

    [Fact]
    public async Task Events_are_read_newest_first_by_page_and_returned_oldest_first()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        List<WriteOp> ops = [new InsertThread(_fixture.Thread("t1"))];
        for (int seq = 1; seq <= 6; seq++)
        {
            ops.Add(new AppendEvent(_fixture.Event("t1", seq, seq % 2 == 0 ? "usage" : "message")));
        }

        await store.WriteAsync(new WriteCommand(ops, Flush: true), Token);

        (await store.ReadEventsAsync("t1", long.MaxValue, 2, [], Token)).Select(stored => stored.Seq).ShouldBe([5, 6]);
        (await store.ReadEventsAsync("t1", 5, 10, [], Token)).Select(stored => stored.Seq).ShouldBe([1, 2, 3, 4]);
        (await store.ReadEventsAsync("t1", long.MaxValue, 2, ["message"], Token)).Select(stored => stored.Seq).ShouldBe([3, 5]);
    }

    [Fact]
    public async Task The_highest_sequence_number_counts_the_in_flight_row()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new AppendEvent(_fixture.Event("t1", 1)), new OpenInFlight(_fixture.InFlight("t1", 2))], Flush: true), Token);

        (await store.ReadHighestSeqAsync(Token)).ShouldBe(new Dictionary<string, long> { ["t1"] = 2 });
    }

    [Fact]
    public async Task Settings_and_drafts_are_set_replaced_and_removed()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        DateTimeOffset now = _fixture.Time.GetUtcNow();

        await store.WriteAsync(new WriteCommand([new SetSetting("k", "1", now), new SetSetting("k", "2", now), new SetDraft("scratchpad", "half a thought", now)], Flush: true), Token);
        (await store.ReadSettingAsync("k", Token)).ShouldBe("2");
        (await store.ReadDraftAsync("scratchpad", Token)).ShouldBe("half a thought");

        await store.WriteAsync(new WriteCommand([new SetSetting("k", null, now), new SetDraft("scratchpad", "", now)], Flush: true), Token);
        (await store.ReadSettingAsync("k", Token)).ShouldBeNull();
        (await store.ReadDraftAsync("scratchpad", Token)).ShouldBeNull();
    }

    /// <summary>AC-22: the caller's cost of an ordinary append is the enqueue. Measured on the real clock; the figure is reported, the bound is the budget.</summary>
    [Fact]
    public async Task The_callers_cost_of_an_append_is_under_a_millisecond_at_the_95th_percentile()
    {
        const int Appends = 2000;
        SqliteThreadStore store = await _fixture.OpenAsync(TimeProvider.System);
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        double[] milliseconds = new double[Appends];

        for (int index = 0; index < Appends; index++)
        {
            WriteCommand command = new([new AppendEvent(_fixture.Event("t1", index + 1))], Flush: false);
            long started = Stopwatch.GetTimestamp();
            await store.WriteAsync(command, Token);
            milliseconds[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }

        await store.FlushAsync(Token);
        Array.Sort(milliseconds);
        double p95 = milliseconds[(int)(Appends * 0.95)];
        TestContext.Current.TestOutputHelper?.WriteLine($"append enqueue: p50 {milliseconds[Appends / 2]:F4} ms, p95 {p95:F4} ms, max {milliseconds[^1]:F4} ms over {Appends} appends");

        p95.ShouldBeLessThan(1.0);
        _fixture.Count("event").ShouldBe(Appends);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The system clock, until it is broken: then reading it throws, which is a fault no part of the writer expects.</summary>
    private sealed class BreakableTime : TimeProvider
    {
        private volatile bool _broken;

        public bool Broken
        {
            get => _broken;
            set => _broken = value;
        }

        public override long GetTimestamp() => _broken ? throw new InvalidOperationException("the clock broke") : base.GetTimestamp();
    }

    private static Task<int> NextBatch(SqliteThreadStore store)
    {
        TaskCompletionSource<int> committed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BatchCommitted = count => committed.TrySetResult(count);
        return committed.Task;
    }
}
