using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>One thread, one turn at a time, against a real SQLite file and the fake provider (feature brief 0001, acceptance criteria 2 to 5, 10 and 12).</summary>
public sealed class TurnTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_finished_turn_leaves_its_events_in_order()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello ", "there."));

        ThreadId thread = await _fixture.RunThreadAsync("Say hello");

        _fixture.Column("SELECT kind FROM event ORDER BY seq").ShouldBe(["message", "state_changed", "step_started", "message", "usage", "step_finished", "state_changed"]);
        _fixture.Column("SELECT seq FROM event ORDER BY seq").ShouldBe(["1", "2", "3", "4", "5", "6", "7"]);
        _fixture.Column("SELECT state FROM thread").ShouldBe(["done"]);
        _fixture.Column("SELECT count(*) FROM message_in_flight").ShouldBe(["0"]);
        _fixture.Column("SELECT payload_json FROM event WHERE seq = 4").ShouldBe(["""{"role":"agent","text":"Hello there.","model":"fake-default"}"""]);
        _fixture.Column("SELECT payload_json FROM event WHERE seq = 7").ShouldBe(["""{"from":"working","to":"done"}"""]);
        thread.Value.Length.ShouldBe(32);
    }

    [Fact]
    public async Task The_event_log_lists_the_events_with_sizes_and_names_and_no_text()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("A secret-looking reply"));
        ThreadId thread = await _fixture.RunThreadAsync("A question nobody should log");

        EventLogBatch first = await FirstAsync(_fixture.Engine.Threads.ObserveEventLogAsync(thread, 100, TestContext.Current.CancellationToken));

        first.IsReset.ShouldBeTrue();
        first.HasOlder.ShouldBeFalse();
        first.Rows.Select(row => row.Kind).ShouldBe(["message", "state_changed", "step_started", "message", "usage", "step_finished", "state_changed"]);
        first.Rows[0].Fields.ShouldBe([new EventLogField("role", "user"), new EventLogField("chars", "28")]);
        first.Rows[3].Fields.ShouldBe([new EventLogField("role", "agent"), new EventLogField("chars", "22")]);
        first.Rows[4].Fields.Select(field => field.Name).ShouldBe(["input_tokens", "output_tokens", "cache_read_tokens", "cache_write_tokens", "duration_ms", "provider_duration_ms"]);
        first.Rows[6].Fields.ShouldBe([new EventLogField("from", "working"), new EventLogField("to", "done")]);
        first.Rows.SelectMany(row => row.Fields).ShouldNotContain(field => field.Value.Contains("secret", StringComparison.Ordinal) || field.Value.Contains("question", StringComparison.Ordinal));
        first.Rows[2].StepExecutionId.ShouldNotBeNull();
    }

    [Fact]
    public async Task The_event_log_pages_backwards_and_follows_new_events()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        await using IAsyncEnumerator<EventLogBatch> log = _fixture.Engine.Threads.ObserveEventLogAsync(thread, 2, TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await log.MoveNextAsync()).ShouldBeTrue();

        log.Current.Rows.Select(row => row.Seq).ShouldBe([6, 7]);
        log.Current.HasOlder.ShouldBeTrue();
        EventLogPage older = await _fixture.Engine.Threads.ReadOlderEventsAsync(thread, 6, 3, TestContext.Current.CancellationToken);
        older.Rows.Select(row => row.Seq).ShouldBe([3, 4, 5]);
        older.HasOlder.ShouldBeTrue();

        (await _fixture.Engine.Threads.SendAsync(thread, "More", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.None);
        List<long> followed = [];
        while (followed.Count < 3)
        {
            (await log.MoveNextAsync()).ShouldBeTrue();
            log.Current.IsReset.ShouldBeFalse();
            log.Current.HasOlder.ShouldBeTrue();
            followed.AddRange(log.Current.Rows.Select(row => row.Seq));
        }

        followed[..3].ShouldBe([8, 9, 10]);
    }

    [Fact]
    public async Task Text_reaches_an_observer_while_the_turn_is_still_running()
    {
        await _fixture.StartAsync();
        TurnGate midStream = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("# Title\nFirst ")).Wait(midStream).Emit(new TextDelta("paragraph.")).Emit(new MessageCompleted("# Title\nFirst paragraph.")).Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync("Write something");
        await using ThreadView view = _fixture.Observe(thread);
        await midStream.Reached;
        await view.WaitForAsync(seen => seen.Items.OfType<AgentMessageItem>().Any(message => message.Blocks.Count == 2));

        AgentMessageItem streaming = view.Items.OfType<AgentMessageItem>().Single();
        streaming.IsStreaming.ShouldBeTrue();
        streaming.Blocks[0].ShouldSatisfyAllConditions(block => block.Kind.ShouldBe(TextBlockKind.Heading), block => block.IsClosed.ShouldBeTrue(), block => block.Level.ShouldBe(1));
        streaming.Blocks[1].IsClosed.ShouldBeFalse();
        view.TextOf(streaming.Seq).ShouldBe("Title\n\nFirst ");
        view.Header!.State.ShouldBe(ThreadState.Working);
        view.Header.CanPause.ShouldBeTrue();
        view.Composer!.Block.ShouldBe(SendBlock.ThreadBusy);

        midStream.Release();
        await view.WaitForStateAsync(ThreadState.Done);

        AgentMessageItem done = view.Items.OfType<AgentMessageItem>().Single();
        done.IsStreaming.ShouldBeFalse();
        done.WasInterrupted.ShouldBeFalse();
        done.Blocks.ShouldAllBe(block => block.IsClosed);
        view.TextOf(done.Seq).ShouldBe("Title\n\nFirst paragraph.");
        view.Composer.Block.ShouldBe(SendBlock.None);
        view.Header.CanPause.ShouldBeFalse();
    }

    /// <summary>Feature 0041, AC-5: a table's header streams as text, and an observer before and one after the delimiter row end with the same blocks.</summary>
    [Fact]
    public async Task A_table_that_streams_after_a_line_of_text_is_a_block_of_its_own()
    {
        await _fixture.StartAsync();
        TurnGate afterHeader = new();
        TurnGate afterDelimiter = new();
        const string whole = "Here:\n| a |\n|---|\n| 1 |";
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Here:\n| a |")).Wait(afterHeader).Emit(new TextDelta("\n|---|\n| ")).Wait(afterDelimiter)
            .Emit(new TextDelta("1 |")).Emit(new MessageCompleted(whole)).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView early = _fixture.Observe(thread);
        await afterHeader.Reached;
        await early.WaitForAsync(seen => seen.Items.OfType<AgentMessageItem>().Any(message => message.Blocks.Count == 1));
        early.TextOf(early.Items[1].Seq).ShouldBe("Here:\n| a |");

        afterHeader.Release();
        await afterDelimiter.Reached;
        await using ThreadView late = _fixture.Observe(thread);
        await late.WaitForAsync(seen => seen.Header is not null);
        late.TextOf(late.Items[1].Seq).ShouldBe("Here:\n\n| a |\n|---|");

        afterDelimiter.Release();
        await early.WaitForStateAsync(ThreadState.Done);
        await late.WaitForStateAsync(ThreadState.Done);
        foreach (ThreadView view in new[] { early, late })
        {
            AgentMessageItem done = view.Items.OfType<AgentMessageItem>().Single();
            done.Blocks.Select(block => block.Kind).ShouldBe([TextBlockKind.Paragraph, TextBlockKind.Table]);
            done.Blocks[1].Table!.Rows.Single().Single().Spans.ShouldBe([new TextSpan("1")]);
        }
    }

    [Fact]
    public async Task An_observer_that_arrives_mid_stream_starts_from_the_text_so_far()
    {
        await _fixture.StartAsync();
        TurnGate midStream = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("One.\n\nTwo so ")).Wait(midStream).Emit(new TextDelta("far.")).Emit(new MessageCompleted("One.\n\nTwo so far.")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await midStream.Reached;

        await using ThreadView late = _fixture.Observe(thread);
        await late.WaitForAsync(seen => seen.Header is not null);

        late.Items.Select(item => item.GetType()).ShouldBe([typeof(UserMessageItem), typeof(AgentMessageItem)]);
        late.TextOf(late.Items[1].Seq).ShouldBe("One.\n\nTwo so ");
        midStream.Release();
        await late.WaitForStateAsync(ThreadState.Done);
        late.TextOf(late.Items[1].Seq).ShouldBe("One.\n\nTwo so far.");
    }

    [Fact]
    public async Task The_whole_text_the_provider_gives_at_the_end_replaces_what_streamed_when_they_differ()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Stremed with a typo")).Emit(new MessageCompleted("Streamed, corrected")).Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        view.TextOf(view.Items[1].Seq).ShouldBe("Streamed, corrected");
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'message' AND seq > 1").ShouldBe(["""{"role":"agent","text":"Streamed, corrected","model":"fake-default"}"""]);
    }

    [Fact]
    public async Task Reopening_the_store_shows_the_same_items()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("An answer with **strong** words.\n\n- and a list"));
        ThreadId thread = await _fixture.RunThreadAsync("A question\nwith a second line");
        IReadOnlyList<ThreadItem> before;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            before = view.Items;
        }

        await _fixture.RestartAsync();

        await using ThreadView reopened = _fixture.Observe(thread);
        await reopened.WaitForAsync(seen => seen.Header is not null);
        reopened.Header!.Title.ShouldBe("A question");
        reopened.Header.State.ShouldBe(ThreadState.Done);
        reopened.Items.Select(item => item.Seq).ShouldBe(before.Select(item => item.Seq));
        ((UserMessageItem)reopened.Items[0]).Text.ShouldBe("A question\nwith a second line");
        AgentMessageItem answer = (AgentMessageItem)reopened.Items[1];
        answer.Blocks.Select(block => block.Kind).ShouldBe([TextBlockKind.Paragraph, TextBlockKind.ListItem]);
        answer.Blocks[0].Spans.ShouldBe(((AgentMessageItem)before[1]).Blocks[0].Spans);
        WorkspaceSnapshot workspace = await WorkspaceTests.SnapshotAsync(_fixture);
        workspace.Scratchpad.ShouldHaveSingleItem().Id.ShouldBe(thread);
    }

    [Theory]
    [InlineData(ThreadState.Done)]
    [InlineData(ThreadState.Stopped)]
    [InlineData(ThreadState.Failed)]
    public async Task A_second_message_resumes_the_same_session(ThreadState after)
    {
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(after switch
        {
            ThreadState.Done => FakeTurn.Reply("First answer"),
            ThreadState.Failed => new FakeTurn().Session().Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "api_status_500")),
            _ => new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Half")).Wait(hold),
        });
        ThreadId thread = await _fixture.StartThreadAsync("First");
        await using ThreadView view = _fixture.Observe(thread);
        if (after == ThreadState.Stopped)
        {
            await hold.Reached;
            await _fixture.Engine.Threads.PauseAsync(thread, TestContext.Current.CancellationToken);
        }

        await view.WaitForStateAsync(after);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Second answer"));

        (await _fixture.Engine.Threads.SendAsync(thread, "Second", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);

        IReadOnlyList<TurnRequest> requests = _fixture.Provider.Requests;
        NewSession first = requests[0].Session.ShouldBeOfType<NewSession>();
        requests[1].Session.ShouldBe(new ResumeSession(first.Id.ToString()));
        requests[1].WorkingDirectory.ShouldBe(requests[0].WorkingDirectory);
        requests[1].ProviderStateDirectory.ShouldBe(requests[0].ProviderStateDirectory);
        requests[0].WorkingDirectory.ShouldBe(_fixture.Paths.ScratchDirectory(thread.Value));
        requests[0].ProviderStateDirectory.ShouldBe(_fixture.Paths.ProviderStateDirectory("fake", thread.Value));
        requests[1].AfterPreamble().ShouldBe("Second");
        // Slice 2a (feature 0002, section 3.2): every Scratchpad turn has the five file tools and the pinned program.
        requests.ShouldAllBe(request => request.GrantedTools.SequenceEqual(ScratchpadPolicy.Tools) && request.ModelAlias == "fake-default");
        requests.ShouldAllBe(request => request.Runtime == FakeProvider.Pin(FakeProvider.TestedVersion, 4242, FakeProvider.FoundPath, FakeProvider.TargetPath));
        _fixture.Column("SELECT provider_session FROM thread").ShouldBe([first.Id.ToString()]);
        view.Items[^1].ShouldBeOfType<AgentMessageItem>();
    }

    [Fact]
    public async Task A_turn_that_never_reached_a_session_starts_a_new_one_next_time()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Emit(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "connect_timeout")));
        ThreadId thread = await _fixture.RunThreadAsync(state: ThreadState.Failed);

        await _fixture.Engine.Threads.SendAsync(thread, "Again", TestContext.Current.CancellationToken);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);

        _fixture.Provider.Requests.Select(request => request.Session.GetType()).ShouldBe([typeof(NewSession), typeof(NewSession)]);
    }

    /// <summary>The provider's files for the session are gone (deleted from outside, or restored from an older copy). The thread must not fail the same way for ever.</summary>
    [Fact]
    public async Task When_the_provider_has_lost_the_session_the_next_message_starts_a_new_one()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync("First");
        await using ThreadView view = _fixture.Observe(thread);
        _fixture.Provider.Enqueue(new FakeTurn().Emit(new SessionLost()).Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "session_missing")));

        await _fixture.Engine.Threads.SendAsync(thread, "Second", TestContext.Current.CancellationToken);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Failed);

        _fixture.Column("SELECT provider_session FROM thread").ShouldBe(["<null>"]);
        await _fixture.Engine.Threads.SendAsync(thread, "Third", TestContext.Current.CancellationToken);
        await view.WaitForTurnAsync(userMessages: 3, ThreadState.Done);
        _fixture.Provider.Requests.Select(request => request.Session.GetType()).ShouldBe([typeof(NewSession), typeof(ResumeSession), typeof(NewSession)]);
    }

    [Fact]
    public async Task Sending_is_refused_while_the_thread_is_working()
    {
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await hold.Reached;

        (await _fixture.Engine.Threads.SendAsync(thread, "Too soon", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.ThreadBusy);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'message'").ShouldBe(["1"]);
        hold.Release();
    }

    [Fact]
    public async Task Pause_stops_the_stream_and_marks_the_partial_message_interrupted()
    {
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Half an ans")).Wait(hold).Emit(new TextDelta("wer")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await hold.Reached;

        await _fixture.Engine.Threads.PauseAsync(thread, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);

        _fixture.Provider.RunningTurns.ShouldBe(0);
        _fixture.Column("SELECT state || '/' || state_reason FROM thread").ShouldBe(["stopped/paused"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind IN ('message', 'step_finished', 'state_changed') AND seq > 3 ORDER BY seq").ShouldBe(
        [
            """{"role":"agent","text":"Half an ans","interrupted":true,"model":"fake-default"}""",
            """{"outcome":"interrupted"}""",
            """{"from":"working","to":"stopped","reason":"paused"}""",
        ]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
        await view.WaitForStateAsync(ThreadState.Stopped);
        view.Header!.Reason.ShouldBe(ThreadStateReason.Paused);
        AgentMessageItem partial = view.Items.OfType<AgentMessageItem>().Single();
        partial.WasInterrupted.ShouldBeTrue();
        partial.IsStreaming.ShouldBeFalse();
        view.TextOf(partial.Seq).ShouldBe("Half an ans");
    }

    [Fact]
    public async Task A_failed_turn_adds_an_error_row_that_carries_when_to_retry()
    {
        await _fixture.StartAsync();
        DateTimeOffset resets = DateTimeOffset.FromUnixTimeSeconds(1796002200);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new LimitStatus(LimitState.Rejected, resets)).Emit(new TurnFailed(RunErrorKind.UsageLimit, Retryable: true, resets, "api_status_429")));

        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        view.Items.OfType<RunErrorItem>().ShouldHaveSingleItem().ShouldBe(new RunErrorItem(4, RunErrorKind.UsageLimit, Retryable: true, resets));
        _fixture.Column("SELECT payload_json FROM event WHERE kind IN ('error', 'step_finished') ORDER BY seq").ShouldBe(
        [
            """{"kind":"usage_limit","retryable":true,"retry_after":1796002200000,"code":"api_status_429"}""",
            """{"outcome":"failed"}""",
        ]);
        await _fixture.RestartAsync();
        await using ThreadView reopened = _fixture.Observe(thread);
        await reopened.WaitForAsync(seen => seen.Header is not null);
        reopened.Items.OfType<RunErrorItem>().ShouldHaveSingleItem().RetryAfter.ShouldBe(resets);
    }

    [Fact]
    public async Task A_stream_that_ends_without_saying_how_is_a_failed_turn()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("cut")));

        ThreadId thread = await _fixture.RunThreadAsync(state: ThreadState.Failed);

        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'error'").ShouldBe(["""{"kind":"process_exited","retryable":true,"code":"stream_ended"}"""]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'message' AND seq > 1").ShouldBe(["""{"role":"agent","text":"cut","interrupted":true,"model":"fake-default"}"""]);
        thread.ShouldNotBe(default);
    }

    [Fact]
    public async Task A_write_the_store_reports_as_lost_stops_that_threads_run_as_failed()
    {
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await hold.Reached;

        _fixture.Store.WriteFailed!(new StoreWriteFailure(thread.Value, 13));
        await view.WaitForStateAsync(ThreadState.Failed);

        view.Items.OfType<RunErrorItem>().ShouldHaveSingleItem().Kind.ShouldBe(RunErrorKind.StorageFailed);
        _fixture.Provider.RunningTurns.ShouldBe(0);
    }

    [Fact]
    public async Task Older_items_are_read_a_page_at_a_time()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync("One");
        await using ThreadView all = _fixture.Observe(thread);
        foreach (string text in (string[])["Two", "Three"])
        {
            _fixture.Provider.Enqueue(FakeTurn.Reply("Reply to " + text));
            await _fixture.Engine.Threads.SendAsync(thread, text, TestContext.Current.CancellationToken);
            await all.WaitForAsync(seen => seen.Header?.State == ThreadState.Done && seen.Items.OfType<AgentMessageItem>().Any(message => seen.TextOf(message.Seq) == "Reply to " + text));
        }

        await using ThreadView newest = _fixture.Observe(thread, newestItems: 2);
        await newest.WaitForAsync(seen => seen.Header is not null);

        newest.Items.Count.ShouldBe(2);
        newest.HasOlder.ShouldBeTrue();
        ThreadReset reset = newest.Batches[0].Deltas.ShouldHaveSingleItem().ShouldBeOfType<ThreadReset>();
        reset.Snapshot.OldestLoadedSeq.ShouldBe(newest.Items[0].Seq);
        ThreadPage older = await _fixture.Engine.Threads.ReadOlderAsync(thread, reset.Snapshot.OldestLoadedSeq, 3, TestContext.Current.CancellationToken);
        older.Items.Count.ShouldBe(3);
        older.HasOlder.ShouldBeTrue();
        ThreadPage oldest = await _fixture.Engine.Threads.ReadOlderAsync(thread, older.Items[0].Seq, 3, TestContext.Current.CancellationToken);
        oldest.Items.ShouldHaveSingleItem().ShouldBe(new UserMessageItem(1, "One"));
        oldest.HasOlder.ShouldBeFalse();
    }

    internal static async Task<T> FirstAsync<T>(IAsyncEnumerable<T> stream)
    {
        await foreach (T value in stream)
        {
            return value;
        }

        throw new InvalidOperationException("The stream was empty.");
    }
}
