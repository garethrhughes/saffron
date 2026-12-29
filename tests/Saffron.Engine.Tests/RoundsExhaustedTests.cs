using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Notifications;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0016, section 4 and AC-4's engine part: a loop at <c>max_rounds</c> with its <c>until</c> still false, by
/// <c>on_exhausted</c>; for <c>ask</c>, the thread's <c>needs_you</c> (<c>rounds_exhausted</c>) and its three answers.
/// </summary>
public sealed class RoundsExhaustedTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";

    private const string Built = """{"summary":"Made it."}""";
    private const string Approved = """{"verdict":"approved"}""";
    private const string Changes = """{"verdict":"changes_requested"}""";

    private readonly EngineFixture _fixture;

    /// <summary>The engine's store as the latest start made it.</summary>
    private InterceptingStore? _store;

    public RoundsExhaustedTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [approved, changes_requested] }\n");
        WorkflowFiles.Agent(HomeRoot, "closer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Ask_sets_the_thread_needs_you_rounds_exhausted_once_the_last_round_ends_false_and_keeps_it_across_a_restart()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Header is not null);
            view.Header!.Reason.ShouldBe(ThreadStateReason.RoundsExhausted);
            view.Composer!.Block.ShouldBe(SendBlock.AwaitingApproval);

            // Feature 0016, stream B: the WsRounds card, titled from the agent of the step the condition names.
            view.Rounds.ShouldBe(new RoundsCard(Asked(), 2, "reviewer"));
        }

        await _fixture.Notifier.SentAsync(1, Token);
        _fixture.Notifier.Showing.Count.ShouldBe(1);

        _fixture.Column("SELECT json_extract(payload_json, '$.reason') FROM event WHERE kind = 'state_changed' ORDER BY seq DESC LIMIT 1").ShouldBe(["rounds_exhausted"]);
        _fixture.Column("SELECT cursor FROM thread_workflow").ShouldBe(["""{"frames":[{"i":0,"round":2},{"i":2}],"last_ran":[{"i":0,"round":2},{"i":1}]}"""]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);

        await _fixture.RestartAsync();

        _fixture.Column("SELECT state || ':' || coalesce(state_reason, '') FROM thread").ShouldBe(["needs_you:rounds_exhausted"]);
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(rested => rested.Header is not null);
        again.Header!.State.ShouldBe(ThreadState.NeedsYou);
        again.Rounds.ShouldBe(new RoundsCard(Asked(), 2, "reviewer"));
    }

    [Fact]
    public async Task An_answer_takes_the_rounds_card_and_its_notification_away()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Rounds is not null);

        // The notification goes out just after the card: wait for it, so the answer's withdraw is what takes it away (ADR 0056).
        await _fixture.Notifier.SentAsync(1, Token);
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Stop, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(rested => rested.Header?.State == ThreadState.Stopped);

        view.Rounds.ShouldBeNull();
        _fixture.Notifier.Showing.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, NotificationKind.Finished)]
    [InlineData(true, NotificationKind.Failed)]
    public async Task An_answer_that_ends_the_workflow_sends_how_it_ended_in_the_questions_place(bool insideALoopThatFails, NotificationKind kind)
    {
        // Feature 0037, AC-14. The loop is the last step; or it is all of an outer loop that has no round left.
        string loop = """
            loop:
              until: reviewer.verdict == "approved"
              max_rounds: 1
              on_exhausted: ask
              steps:
                - agent: developer
                - agent: reviewer
            """;
        string outer = """
            loop:
              until: reviewer.verdict == "approved"
              max_rounds: 1
              on_exhausted: fail
              steps:
                - LOOP
            """;
        string step = insideALoopThatFails ? outer.Replace("LOOP", loop.ReplaceLineEndings("\n      "), StringComparison.Ordinal) : loop;
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Review loop\nsteps:\n  - " + step.ReplaceLineEndings("\n    ") + "\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Rounds is not null);
        await _fixture.Notifier.SentAsync(1, Token);

        (await Threads.AnswerRoundsAsync(thread, view.Rounds!.RequestSeq, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);

        _fixture.Notifier.Sent.Select(sent => sent.Kind).ShouldBe([NotificationKind.NeedsYou, kind]);
        _fixture.Notifier.Showing.ShouldHaveSingleItem().Kind.ShouldBe(kind);
    }

    [Fact]
    public async Task A_rounds_question_the_store_refused_to_write_shows_no_card_and_takes_no_answer()
    {
        WorkflowFile("ask");
        await _fixture.StartAsync();
        long refused = 0;
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<UpdateThreadState>().Any(op => op.Reason == ThreadStateReason.RoundsExhausted))
            {
                return null;
            }

            _store.HoldWrite = null;
            refused = command.Ops.OfType<AppendEvent>().Single(op => op.Event.Kind == EventKinds.Request).Event.Seq;
            return System.Threading.Tasks.Task.FromException(new StoreWriteException("The test refused this write."));
        };
        QueueTwoRoundsOfChanges();
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);

        (await Threads.AnswerRoundsAsync(thread, refused, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.ThreadBusy);
        view.Rounds.ShouldBeNull();
        await _fixture.Notifier.SentAsync(1, Token);
        _fixture.Notifier.Sent.Select(sent => sent.Kind).ShouldBe([NotificationKind.Failed]);
    }

    [Fact]
    public async Task A_thread_whose_rounds_ran_out_offers_no_pause()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Rounds is not null);

        view.Header!.CanPause.ShouldBeFalse();
    }

    [Fact]
    public async Task Deleting_a_thread_whose_rounds_ran_out_withdraws_its_notification()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        await _fixture.Notifier.SentAsync(1, Token);
        _fixture.Notifier.Showing.Count.ShouldBe(1);

        await Threads.DeleteAsync(thread, Token);

        _fixture.Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task One_more_round_runs_the_loop_again_and_asks_again_when_it_ends_false()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));

        await AnswerAndWaitAsync(thread, RoundsAnswer.OneMoreRound, ThreadState.NeedsYou, steps: 6);

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') || ':' || json_extract(payload_json, '$.kind') FROM event WHERE kind = 'decision'")
            .ShouldBe(["one_more_round:rounds_exhausted"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.round') FROM event WHERE kind = 'condition' ORDER BY seq").ShouldBe(["1", "2", "3"]);
    }

    [Fact]
    public async Task One_more_round_that_ends_true_goes_on_after_the_loop()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await AnswerAndWaitAsync(thread, RoundsAnswer.OneMoreRound, ThreadState.Done, steps: 7);

        Steps().ShouldBe(["developer", "reviewer", "developer", "reviewer", "developer", "reviewer", "closer"]);
    }

    [Fact]
    public async Task Accept_as_it_is_goes_on_after_the_loop_and_works_the_same_after_a_restart()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await AnswerAndWaitAsync(thread, RoundsAnswer.Accept, ThreadState.Done, steps: 5);

        Steps().ShouldBe(["developer", "reviewer", "developer", "reviewer", "closer"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'decision'").ShouldBe(["accept"]);
        _fixture.Provider.Requests[^1].OutputSchema!.ShouldContain("summary");
    }

    [Fact]
    public async Task Stop_stops_the_thread_and_runs_nothing()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);

        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Stop, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);

        _fixture.Provider.Requests.Count.ShouldBe(4);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'decision'").ShouldBe(["stop"]);
        _fixture.Column("SELECT state || ':' || coalesce(state_reason, '') FROM thread").ShouldBe(["stopped:"]);
    }

    [Fact]
    public async Task A_thread_stopped_where_its_rounds_ran_out_says_the_user_stopped_it()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Stop, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);

        // DQ-438 (H-S1, H-S2): the loop's end sent one, as before; the user's Stop takes it down and sends none.
        _fixture.Notifier.Sent.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.NeedsYou);
        _fixture.Notifier.Showing.ShouldBeEmpty();
        await AllThreadsRows.SaysWhoStoppedItAsync(_fixture, thread, byUser: true, Token);
    }

    [Fact]
    public async Task An_answer_when_the_thread_is_not_waiting_for_one_is_refused()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Stop, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);

        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.ThreadBusy);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'decision'").ShouldBe(["1"]);
    }

    [Fact]
    public async Task Fail_fails_the_thread_retryably_with_rounds_exhausted_and_retry_runs_one_more_round()
    {
        ThreadId thread = await ExhaustAsync("fail", ThreadState.Failed);

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Failure is not null);
            view.Failure!.Kind.ShouldBe(RunErrorKind.RoundsExhausted);
            view.Failure.CanRetry.ShouldBeTrue();
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.kind') || ':' || json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'")
            .ShouldBe(["rounds_exhausted:rounds_exhausted"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' ORDER BY seq DESC LIMIT 1")
            .ShouldBe(["reviewer:completed"]);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3", "closer:"]);
    }

    [Fact]
    public async Task Continue_goes_on_after_the_loop()
    {
        WorkflowFile("continue");
        await _fixture.StartAsync();
        QueueTwoRoundsOfChanges();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartAsync();
        await WaitForAsync(thread, ThreadState.Done);

        Steps().ShouldBe(["developer", "reviewer", "developer", "reviewer", "closer"]);
    }

    [Theory]
    [InlineData(RoundsAnswer.OneMoreRound, 0)]
    [InlineData(RoundsAnswer.Accept, 0)]
    [InlineData(RoundsAnswer.Stop, 0)]
    [InlineData(RoundsAnswer.Accept, 1)]
    [InlineData(RoundsAnswer.Accept, 2)]
    public async Task An_answer_the_store_refuses_changes_nothing_and_the_thread_still_waits_for_one(RoundsAnswer answer, int failure)
    {
        // Review of stream A, Major 1: memory goes back to what the store holds; the failure goes back to the caller.
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        string cursor = Cursor();
        RefuseNext(EventKinds.Decision, failure);

        (await Threads.AnswerRoundsAsync(thread, Asked(), answer, note: null, Token)).ShouldBe(SendBlock.NotSaved);

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Header is not null);
            (view.Header!.State, view.Header.Reason).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.RoundsExhausted));
            view.Items.OfType<StepHeaderItem>().Count().ShouldBe(4);
        }

        Cursor().ShouldBe(cursor);
        _fixture.Provider.Requests.Count.ShouldBe(4);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await AnswerAndWaitAsync(thread, RoundsAnswer.Accept, ThreadState.Done, steps: 5);

        Steps().ShouldBe(["developer", "reviewer", "developer", "reviewer", "closer"]);
    }

    [Fact]
    public async Task A_refused_accept_leaves_the_thread_waiting_after_a_restart_and_no_third_round_begins()
    {
        // Review of stream A, Major 1: before the fix, a Retry after the restart ran a round the user had declined.
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        RefuseNext(EventKinds.Decision, failure: 0);
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.NotSaved);

        await _fixture.RestartAsync();

        _fixture.Column("SELECT state || ':' || coalesce(state_reason, '') FROM thread").ShouldBe(["needs_you:rounds_exhausted"]);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldNotBe(SendBlock.None);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        await AnswerAndWaitAsync(thread, RoundsAnswer.Accept, ThreadState.Done, steps: 5);

        Steps().ShouldBe(["developer", "reviewer", "developer", "reviewer", "closer"]);
        _fixture.Provider.Requests.Count.ShouldBe(5);
    }

    [Fact]
    public async Task A_refused_retry_on_fail_leaves_the_thread_failed_and_a_later_retry_runs_one_more_round()
    {
        ThreadId thread = await ExhaustAsync("fail", ThreadState.Failed);
        RefuseNext(EventKinds.StepStarted, failure: 0);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.NotSaved);

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Failure is not null);
            view.Header!.State.ShouldBe(ThreadState.Failed);
            view.Failure!.Kind.ShouldBe(RunErrorKind.RoundsExhausted);
        }

        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3", "closer:"]);
    }

    [Fact]
    public async Task A_message_to_a_thread_stopped_at_an_exhausted_loop_runs_one_more_round_and_is_sent_after_the_steps_message()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Stop, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        (await Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3", "closer:"]);
        _fixture.Provider.Requests[4].AfterPreamble().ShouldBe(Task + "\n\nGo on");
        UserMessages().ShouldBe([Task, "Go on"]);
    }

    [Fact]
    public async Task A_message_to_a_thread_failed_with_rounds_exhausted_runs_one_more_round()
    {
        ThreadId thread = await ExhaustAsync("fail", ThreadState.Failed);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));

        (await Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Items.OfType<StepHeaderItem>().Count() == 6 && rested.Header?.State == ThreadState.Failed);
        }

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3"]);
        _fixture.Provider.Requests[4].AfterPreamble().ShouldBe(Task + "\n\nGo on");
    }

    [Fact]
    public async Task A_retrys_note_is_stored_as_its_message_and_sent_after_the_steps_message()
    {
        ThreadId thread = await ExhaustAsync("fail", ThreadState.Failed);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        (await Threads.RetryAsync(thread, "Try harder", Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Provider.Requests[4].AfterPreamble().ShouldBe(Task + "\n\nTry harder");
        _fixture.Column("SELECT json_extract(payload_json, '$.text') || ':' || json_extract(payload_json, '$.note') FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.origin') = 'retry'")
            .ShouldBe(["Try harder:Try harder"]);
    }

    [Fact]
    public async Task Retry_on_fail_after_a_restart_runs_one_more_round()
    {
        ThreadId thread = await ExhaustAsync("fail", ThreadState.Failed);
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3", "closer:"]);
    }

    [Fact]
    public async Task A_loop_with_no_max_rounds_runs_until_its_condition_holds()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"),
            "name: Endless\nsteps:\n  - loop:\n      until: reviewer.verdict == \"approved\"\n      steps:\n        - agent: developer\n        - agent: reviewer\n  - agent: closer\n");
        await _fixture.StartAsync();
        for (int round = 0; round < 4; round++)
        {
            _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
            _fixture.Provider.Enqueue(FakeTurn.Returning(round < 3 ? Changes : Approved));
        }

        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartAsync();
        await WaitForAsync(thread, ThreadState.Done);

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3", "developer:4", "reviewer:4", "closer:"]);
    }

    [Fact]
    public async Task Asking_writes_a_rounds_exhausted_request_in_the_same_command_as_the_state()
    {
        // Infosec L-1 of streams A and B: the question is stored, as a gate's is, so an answer can name it.
        WorkflowFile("ask");
        await _fixture.StartAsync();
        List<string> written = [];
        _store!.HoldWrite = command =>
        {
            if (command.Ops.OfType<UpdateThreadState>().Any(op => op.Reason == ThreadStateReason.RoundsExhausted))
            {
                written.AddRange(command.Ops.OfType<AppendEvent>().Where(op => op.Event.Kind == EventKinds.Request).Select(op => op.Event.PayloadJson));
            }

            return null;
        };
        QueueTwoRoundsOfChanges();

        ThreadId thread = await StartAsync();
        await WaitForAsync(thread, ThreadState.NeedsYou);

        written.Select(payload => System.Text.Json.JsonElement.Parse(payload).GetProperty("kind").GetString()).ShouldBe(["rounds_exhausted"]);
    }

    [Fact]
    public async Task An_answer_to_an_earlier_rounds_question_is_refused()
    {
        // Infosec L-1 of streams A and B: an answer given to the first question must not answer the second.
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        long first = Asked();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        await AnswerAndWaitAsync(thread, RoundsAnswer.OneMoreRound, ThreadState.NeedsYou, steps: 6);

        SendBlock stale = await Threads.AnswerRoundsAsync(thread, first, RoundsAnswer.Accept, note: null, Token);

        (stale, _fixture.Column("SELECT count(*) FROM event WHERE kind = 'decision'").Single()).ShouldBe((SendBlock.ThreadBusy, "1"));
    }

    [Fact]
    public async Task After_a_restart_the_rounds_card_names_the_stored_question_and_only_its_answer_is_taken()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        long asked = Asked();
        await _fixture.RestartAsync();

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Rounds is not null);

        // Read before the answer, which takes the card away.
        long shown = view.Rounds!.RequestSeq;
        SendBlock other = await Threads.AnswerRoundsAsync(thread, asked - 1, RoundsAnswer.Stop, note: null, Token);
        SendBlock named = await Threads.AnswerRoundsAsync(thread, asked, RoundsAnswer.Stop, note: null, Token);

        (shown, other, named).ShouldBe((asked, SendBlock.ThreadBusy, SendBlock.None));
    }

    [Fact]
    public async Task A_thread_waiting_on_its_rounds_with_no_stored_question_is_not_shown_a_card_after_a_restart()
    {
        // As a gate's is: the card is rebuilt only from the request it answers.
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute("DELETE FROM event WHERE kind = 'request'");

        await _fixture.StartAsync();

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Header is not null);
        (view.Header!.State, view.Rounds).ShouldBe((ThreadState.Failed, (RoundsCard?)null));
    }

    /// <summary>The seq of the newest <c>request</c>: the question the thread asks now.</summary>
    private long Asked() => long.Parse(_fixture.Column("SELECT seq FROM event WHERE kind = 'request' ORDER BY seq DESC LIMIT 1").Single(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The next write that appends a <paramref name="kind"/> event fails: refused (0), as the store closes (1), or its channel closed (2).</summary>
    private void RefuseNext(string kind, int failure) => _store!.HoldWrite = command =>
    {
        if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == kind))
        {
            return null;
        }

        _store.HoldWrite = null;
        return System.Threading.Tasks.Task.FromException(failure switch
        {
            0 => new StoreWriteException("The test refused this write."),
            1 => new InvalidOperationException("The store is closing."),
            _ => new System.Threading.Channels.ChannelClosedException(),
        });
    };

    private string Cursor() => _fixture.Column("SELECT cursor FROM thread_workflow").Single();

    private IReadOnlyList<string> UserMessages() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.text') FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.role') = 'user' ORDER BY seq");

    /// <summary>
    /// Runs the loop's two rounds, each ending with changes requested, to the state <paramref name="onExhausted"/> leaves. A
    /// loop that asks is waited on until its card shows: the turn's end sets the state before its write commits, and the
    /// card, and an answer, wait for the store to hold the request (ADR 0056).
    /// </summary>
    private async Task<ThreadId> ExhaustAsync(string onExhausted, ThreadState state)
    {
        WorkflowFile(onExhausted);
        await _fixture.StartAsync();
        QueueTwoRoundsOfChanges();
        ThreadId thread = await StartAsync();
        if (state == ThreadState.NeedsYou)
        {
            await using ThreadView view = _fixture.Observe(thread);
            await view.WaitForAsync(rested => rested.Rounds is not null);
        }
        else
        {
            await WaitForAsync(thread, state);
        }

        _fixture.Provider.Requests.Count.ShouldBe(4);
        return thread;
    }

    private async Task AnswerAndWaitAsync(ThreadId thread, RoundsAnswer answer, ThreadState state, int steps)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Rounds is not null);
        (await Threads.AnswerRoundsAsync(thread, view.Rounds!.RequestSeq, answer, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(rested => rested.Items.OfType<StepHeaderItem>().Count() == steps && rested.Header?.State == state && rested.Header.State != ThreadState.Working);
    }

    private void QueueTwoRoundsOfChanges()
    {
        for (int round = 0; round < 2; round++)
        {
            _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
            _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        }
    }

    private void WorkflowFile(string onExhausted) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), $"""
        name: Review loop
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 2
              on_exhausted: {onExhausted}
              steps:
                - agent: developer
                - agent: reviewer
          - agent: closer
        """);

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private IReadOnlyList<string> Rounds() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || coalesce(json_extract(payload_json, '$.round'), '') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async Task WaitForAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }
}
