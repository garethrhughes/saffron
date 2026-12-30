using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0016, section 5 and AC-5: a <c>gate</c> step sets the thread <c>needs_you</c> (<c>gate</c>) with its sign-off card;
/// each answer is a <c>decision</c>, the gate's output <c>{ decision, feedback }</c> on its <c>step_finished</c>, and the
/// cursor's advance, in one command. Against a real SQLite file and the fake provider.
/// </summary>
public sealed class GateTests : IAsyncDisposable
{
    private const string Task = "Plan the Provider interface";
    private const string Feedback = "Name the registry FeedbackCanaryRegistry, please.";

    private const string Planned = """{"plan":"Four steps.","files":["docs/plans/provider.md"]}""";
    private const string Replanned = """{"plan":"Five steps now.","files":["docs/plans/provider.md"]}""";
    private const string Built = """{"summary":"Made it."}""";

    private readonly EngineFixture _fixture;

    /// <summary>The engine's store as the latest start made it.</summary>
    private InterceptingStore? _store;

    public GateTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "architect", "  plan: { type: text }\n  files: { type: paths }\n");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_gate_sets_the_thread_needs_you_gate_with_its_request_and_its_card()
    {
        ThreadId thread = await AtGateAsync();

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Gate is not null);
            (view.Header!.State, view.Header.Reason).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.Gate));
            view.Composer!.Block.ShouldBe(SendBlock.AwaitingApproval);
            GateCard card = view.Gate!;
            card.Step.ShouldBe("brief_ok");
            card.Answers.ShouldBe([GateAnswers.Accept, GateAnswers.Revise, GateAnswers.Stop]);
            card.Shown.Select(field => (field.Name, field.Kind, string.Join("|", field.Lines))).ShouldBe(
            [
                ("architect.plan", ReturnedValueKind.Text, "Four steps."),
                ("architect.files", ReturnedValueKind.Paths, "docs/plans/provider.md"),
                ("developer.summary", ReturnedValueKind.Text, "(none)"),
            ]);
            card.RequestSeq.ShouldBe(long.Parse(_fixture.Column("SELECT seq FROM event WHERE kind = 'request'").Single(), System.Globalization.CultureInfo.InvariantCulture));
            (card.Agent, card.Round, card.MaxRounds).ShouldBe(("architect", (int?)1, (int?)3));
            view.Items.OfType<StepHeaderItem>().Single().Outcome.ShouldBe(StepOutcome.HandedOff);
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.kind') || ':' || json_extract(payload_json, '$.step') FROM event WHERE kind = 'request'").ShouldBe(["gate:brief_ok"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || coalesce(json_extract(payload_json, '$.round'), '') || ':' || json_extract(payload_json, '$.number') FROM event WHERE kind = 'step_started' ORDER BY seq")
            .ShouldBe(["architect:1:1", "brief_ok:1:2"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.reason') FROM event WHERE kind = 'state_changed' ORDER BY seq DESC LIMIT 1").ShouldBe(["gate"]);
        await _fixture.Notifier.SentAsync(1, Token);
        _fixture.Notifier.Showing.Count.ShouldBe(1);
        StoredEvent request = new("t", 9, "s", EventKinds.Request, DateTimeOffset.UnixEpoch, _fixture.Column("SELECT payload_json FROM event WHERE kind = 'request'").Single(), null, null);
        EventProjection.ToRow(request).Fields.Select(field => $"{field.Name}={field.Value}").ShouldBe(["kind=gate", "step=brief_ok"]);
    }

    [Fact]
    public async Task A_gate_whose_request_the_store_refused_to_write_shows_no_card_and_takes_no_answer()
    {
        WriteFlow();
        await _fixture.StartAsync();

        // Re-review of stream B, Minor 3: the write is held while the answer is given, with the request's real seq, so
        // only the guard on an unsaved question can refuse it; then the store refuses the write.
        TaskCompletionSource<long> requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store!.HoldWrite = command =>
        {
            if (command.Ops.OfType<AppendEvent>().FirstOrDefault(op => op.Event.Kind == EventKinds.Request) is not { } request)
            {
                return null;
            }

            _store.HoldWrite = null;
            requested.SetResult(request.Event.Seq);
            return held.Task;
        };
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        ThreadId thread = await StartAsync();

        // The view watches before the engine closes, or it would find no engine to watch. It has no settle: that would wait behind the held write.
        await using ThreadView view = new(Threads, thread);
        await view.WaitForAsync(shown => shown.Header is not null);
        long requestSeq = await requested.Task.WaitAsync(Patience.Limit, Token);

        // Answered while the write is still held: the answer must be refused at once, not wait behind the write. Without
        // the guard it is taken and waits on the held write, and the wait runs out red.
        SendBlock answered;
        try
        {
            answered = await Threads.AnswerGateAsync(thread, requestSeq, new GateAnswer(GateAnswers.Accept), Token).WaitAsync(Patience.Limit, Token);
        }
        finally
        {
            held.SetException(new StoreWriteException("The test refused this write."));
        }

        // Every engine stopped: the refusal's clean-up is done.
        await _fixture.CloseAsync();

        answered.ShouldBe(SendBlock.ThreadBusy);
        _fixture.Column("SELECT count(*) FROM event WHERE kind IN ('request', 'decision')").ShouldBe(["0"]);
        view.Gate.ShouldBeNull();
        _fixture.Notifier.Showing.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("with:\n                        feedback: brief_ok.feedback", "developer")]
    [InlineData("with: {}", "architect")]
    public async Task The_gate_names_the_agent_request_changes_goes_to_not_the_one_that_ran_last(string developerWith, string named)
    {
        // Re-review of stream B, Minor 1: the step given <gate>.feedback, or the loop's first step when none is; never
        // simply the step that ran last (the reviewer here).
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), $$"""
            name: Signed off
            steps:
              - loop:
                  until: brief_ok.decision == "accept"
                  max_rounds: 3
                  steps:
                    - agent: architect
                    - agent: developer
                      {{developerWith}}
                    - agent: reviewer
                    - id: brief_ok
                      gate:
                        show: [architect.plan]
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"Fine."}"""));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Gate is not null);

        view.Gate!.Agent.ShouldBe(named);
    }

    [Fact]
    public async Task A_thread_at_a_gate_offers_no_pause()
    {
        ThreadId thread = await AtGateAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Gate is not null);

        view.Header!.CanPause.ShouldBeFalse();
    }

    [Fact]
    public async Task Deleting_a_thread_at_a_gate_withdraws_its_notification()
    {
        ThreadId thread = await AtGateAsync();
        await _fixture.Notifier.SentAsync(1, Token);
        _fixture.Notifier.Showing.Count.ShouldBe(1);

        await Threads.DeleteAsync(thread, Token);

        _fixture.Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task Approve_writes_the_decision_and_the_gates_output_and_goes_on()
    {
        ThreadId thread = await AtGateAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        // The notification goes out just after the card: wait for it, so the answer's withdraw is what takes it away (ADR 0056).
        await _fixture.Notifier.SentAsync(1, Token);
        await AnswerAndWaitAsync(thread, new GateAnswer(GateAnswers.Accept), ThreadState.Done);

        Steps().ShouldBe(["architect", "brief_ok", "developer"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.kind') || ':' || json_extract(payload_json, '$.outcome') || ':' || json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision'")
            .ShouldBe(["gate:accept:user"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'brief_ok'")
            .ShouldBe(["""{"decision":"accept","feedback":null}"""]);
        _fixture.Column("SELECT group_concat(kind, ',') FROM (SELECT kind FROM event WHERE seq > (SELECT seq FROM event WHERE kind = 'decision') AND kind IN ('step_finished', 'condition', 'step_started') ORDER BY seq)")
            .ShouldBe(["step_finished,condition,step_started,step_finished"]);
        _fixture.Notifier.Asking.ShouldBeEmpty();
    }

    [Fact]
    public async Task Request_changes_sends_the_feedback_to_the_next_rounds_step_and_the_gate_asks_again()
    {
        ThreadId thread = await AtGateAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));

        await AnswerAndWaitAsync(thread, new GateAnswer(GateAnswers.Revise, Feedback), ThreadState.NeedsYou, steps: 2);

        Rounds().ShouldBe(["architect:1", "brief_ok:1", "architect:2", "brief_ok:2"]);
        _fixture.Provider.Requests[^1].UserMessage.ShouldContain(Feedback);
        _fixture.Column("SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'brief_ok'")
            .ShouldBe([$$"""{"decision":"revise","feedback":"{{Feedback}}"}"""]);
        _fixture.Column("SELECT json_extract(payload_json, '$.note_chars') FROM event WHERE kind = 'decision'").ShouldBe([Feedback.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["2"]);
    }

    [Fact]
    public async Task Request_changes_with_no_feedback_is_refused_by_the_contract()
    {
        ThreadId thread = await AtGateAsync();
        long asked = await AskedAsync(thread);

        await Should.ThrowAsync<ArgumentException>(() => Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.Revise, "  "), Token));

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'decision'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task Stop_writes_the_gates_output_then_stops_the_thread_and_runs_nothing()
    {
        ThreadId thread = await AtGateAsync();

        (await Threads.AnswerGateAsync(thread, await AskedAsync(thread), new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Stopped);
            view.Gate.ShouldBeNull();
        }

        _fixture.Provider.Requests.Count.ShouldBe(1);
        _fixture.Column("SELECT state || ':' || coalesce(state_reason, '') FROM thread").ShouldBe(["stopped:"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'brief_ok'")
            .ShouldBe(["""{"decision":"stop","feedback":null}"""]);
        _fixture.Column("SELECT group_concat(kind, ',') FROM (SELECT kind FROM event WHERE seq >= (SELECT seq FROM event WHERE kind = 'decision') ORDER BY seq)")
            .ShouldBe(["decision,step_finished,state_changed"]);
    }

    [Fact]
    public async Task A_thread_stopped_at_a_gate_says_the_user_stopped_it_until_it_runs_again()
    {
        ThreadId thread = await AtGateAsync();
        (await Threads.AnswerGateAsync(thread, await AskedAsync(thread), new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);

        await AllThreadsRows.SaysWhoStoppedItAsync(_fixture, thread, byUser: true, Token);

        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        (await Threads.SendAsync(thread, "One more thing", Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.NeedsYou);
        (await AllThreadsRows.RowAsync(_fixture, thread, Token)).StoppedByUser.ShouldBeFalse();
    }

    [Fact]
    public async Task A_message_to_a_thread_stopped_at_a_gate_goes_to_the_step_that_ran_last_and_the_gate_asks_again()
    {
        ThreadId thread = await AtGateAsync();
        (await Threads.AnswerGateAsync(thread, await AskedAsync(thread), new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));

        (await Threads.SendAsync(thread, "One more thing", Token)).ShouldBe(SendBlock.None);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Gate is not null && rested.Header?.State == ThreadState.NeedsYou);

        view.Gate!.RequestSeq.ShouldBeGreaterThan(long.Parse(_fixture.Column("SELECT min(seq) FROM event WHERE kind = 'request'").Single(), System.Globalization.CultureInfo.InvariantCulture));
        _fixture.Provider.Requests.Count.ShouldBe(2);
        _fixture.Provider.Requests[1].AfterPreamble().ShouldBe("One more thing");
    }

    [Fact]
    public async Task A_message_after_stop_records_the_steps_new_output_and_the_gate_shows_it()
    {
        ThreadId thread = await AtGateAsync();
        (await Threads.AnswerGateAsync(thread, await AskedAsync(thread), new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Replanned));

        (await Threads.SendAsync(thread, "One more thing", Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Gate is not null && rested.Header?.State == ThreadState.NeedsYou);
            view.Gate!.Shown[0].Lines.ShouldBe(["Five steps now."]);
        }

        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.step'), '') FROM event WHERE kind = 'step_finished' ORDER BY seq")
            .ShouldBe(["architect", "brief_ok", "architect"]);
        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(rested => rested.Gate is not null);
        again.Gate!.Shown[0].Lines.ShouldBe(["Five steps now."]);
    }

    [Fact]
    public async Task A_gate_answered_after_a_restart_works_the_same_and_its_output_reaches_later_steps()
    {
        ThreadId thread = await AtGateAsync();
        await _fixture.RestartAsync();

        _fixture.Column("SELECT state || ':' || coalesce(state_reason, '') FROM thread").ShouldBe(["needs_you:gate"]);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Gate is not null);
            view.Gate!.RequestSeq.ShouldBe(RequestSeq());
        }

        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        await AnswerAndWaitAsync(thread, new GateAnswer(GateAnswers.Revise, Feedback), ThreadState.NeedsYou, steps: 2);
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await AnswerAndWaitAsync(thread, new GateAnswer(GateAnswers.Accept), ThreadState.Done, steps: 3);

        Steps().ShouldBe(["architect", "brief_ok", "architect", "brief_ok", "developer"]);
        _fixture.Provider.Requests[^1].UserMessage.ShouldNotContain(Feedback);
    }

    [Fact]
    public async Task A_later_step_given_the_gates_feedback_is_sent_it()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Signed off once
            steps:
              - agent: architect
              - id: brief_ok
                gate:
                  show: [architect.plan]
              - agent: developer
                with:
                  notes: brief_ok.feedback
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        ThreadId thread = await StartAsync();
        await AskedAsync(thread);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await AnswerAndWaitAsync(thread, new GateAnswer(GateAnswers.Revise, Feedback), ThreadState.Done, steps: 2);

        _fixture.Provider.Requests[1].UserMessage.ShouldContain(Feedback);
    }

    [Fact]
    public async Task A_gate_that_lists_its_own_words_takes_them_and_refuses_one_it_does_not_list()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Shipping
            steps:
              - agent: architect
              - id: ship_it
                gate:
                  answers: [ship, hold]
              - if: ship_it.decision == "ship"
                steps:
                  - agent: developer
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        ThreadId thread = await StartAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Gate is not null);
            view.Gate!.Answers.ShouldBe(["ship", "hold"]);
        }

        (await Threads.AnswerGateAsync(thread, await AskedAsync(thread), new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.ThreadBusy);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        await AnswerAndWaitAsync(thread, new GateAnswer("ship"), ThreadState.Done, steps: 2);

        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'decision'").ShouldBe(["ship"]);
        Steps().ShouldBe(["architect", "ship_it", "developer"]);
    }

    [Fact]
    public async Task An_answer_to_a_request_that_is_not_waiting_is_refused()
    {
        ThreadId thread = await AtGateAsync();
        long asked = await AskedAsync(thread);

        (await Threads.AnswerGateAsync(thread, asked + 1, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.ThreadBusy);
        (await Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);
        (await Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.ThreadBusy);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'decision'").ShouldBe(["1"]);
    }

    [Theory]
    [InlineData(GateAnswers.Accept, 0)]
    [InlineData(GateAnswers.Revise, 1)]
    [InlineData(GateAnswers.Stop, 2)]
    public async Task An_answer_the_store_refuses_is_not_saved_changes_nothing_and_the_gate_still_waits(string word, int failure)
    {
        ThreadId thread = await AtGateAsync();
        string cursor = Cursor();
        RefuseNext(EventKinds.Decision, failure);

        (await Threads.AnswerGateAsync(thread, await AskedAsync(thread), new GateAnswer(word, word == GateAnswers.Revise ? Feedback : null), Token)).ShouldBe(SendBlock.NotSaved);

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Gate is not null);
            (view.Header!.State, view.Header.Reason).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.Gate));
        }

        Cursor().ShouldBe(cursor);
        _fixture.Provider.Requests.Count.ShouldBe(1);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        await AnswerAndWaitAsync(thread, new GateAnswer(GateAnswers.Accept), ThreadState.Done, steps: 2);
        Steps().ShouldBe(["architect", "brief_ok", "developer"]);
    }

    [Fact]
    public async Task A_workflow_whose_first_step_to_run_is_a_gate_is_refused_at_start()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Gate first\nsteps:\n  - id: first\n    gate: {}\n  - agent: developer\n");
        await _fixture.StartAsync();

        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);

        result.ShouldBeOfType<AgentRefused>().Reason.ShouldBe("It begins with a sign-off. Put an agent step first.");
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_gates_own_word_is_logged_as_other_never_as_the_word()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Shipping
            steps:
              - agent: architect
              - id: ship_it
                gate:
                  answers: [shipcanaryword]
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        ThreadId thread = await StartAsync();
        await AskedAsync(thread);

        await AnswerAndWaitAsync(thread, new GateAnswer("shipcanaryword"), ThreadState.Done, steps: 1);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "shipcanaryword").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1107");
        log.ShouldContain("\"Answer\":\"other\"");
    }

    [Fact]
    public async Task Nothing_of_the_feedback_is_logged()
    {
        ThreadId thread = await AtGateAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        await AnswerAndWaitAsync(thread, new GateAnswer(GateAnswers.Revise, Feedback), ThreadState.NeedsYou, steps: 2);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "FeedbackCanaryRegistry").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_gate_answer_that_ends_a_loops_last_round_asks_with_a_stored_question_whose_answer_is_taken()
    {
        // Re-review of streams A and B, Major: the walk from a gate's answer reaches the loop's ask; its request is stored.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Signed off once
            steps:
              - loop:
                  until: brief_ok.decision == "accept"
                  max_rounds: 1
                  on_exhausted: ask
                  steps:
                    - agent: architect
                    - id: brief_ok
                      gate:
                        show: [architect.plan]
              - agent: developer
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        ThreadId thread = await StartAsync();
        long gate = await AskedAsync(thread);
        (await Threads.AnswerGateAsync(thread, gate, new GateAnswer(GateAnswers.Revise, Feedback), Token)).ShouldBe(SendBlock.None);

        // The rounds card is shown only once the store holds its request (ADR 0056: wait on the card, not the header).
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Rounds is not null);
        long asked = view.Rounds!.RequestSeq;
        SendBlock answered = await Threads.AnswerRoundsAsync(thread, asked, RoundsAnswer.Stop, note: null, Token);

        (asked > gate, asked, answered).ShouldBe((true, RequestSeq(), SendBlock.None));
    }

    [Fact]
    public async Task A_thread_deleted_as_its_next_question_is_being_notified_leaves_no_notification_up()
    {
        // Infosec N-2 of streams A and B: the delete withdrew the notification before it was sent.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Signed off twice
            steps:
              - agent: architect
              - id: brief_ok
                gate:
                  show: [architect.plan]
              - id: plan_ok
                gate:
                  show: [architect.files]
              - agent: developer
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));

        ThreadId thread = await StartAsync();
        long asked = await AskedAsync(thread);
        await _fixture.Notifier.SentAsync(1, Token);
        Task? deleted = null;
        _fixture.Notifier.BeforeSend = (sent, notification) =>
        {
            _fixture.Notifier.BeforeSend = null;
            TaskCompletionSource withdrawn = new(TaskCreationOptions.RunContinuationsAsynchronously);

            // The delete's withdrawal is the one that names this notification; any other is the first question's.
            _fixture.Notifier.OnWithdraw = id =>
            {
                if (id == notification)
                {
                    withdrawn.TrySetResult();
                }
            };
            deleted = Threads.DeleteAsync(sent, Token);
            Patience.Block(withdrawn.Task, "the delete withdrew the notification", Token);
        };

        (await Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);

        _fixture.Notifier.Sent.Count.ShouldBe(2);
        _fixture.Notifier.Showing.ShouldBeEmpty();

        // The delete is still removing the thread's folder, which the fixture removes too when the test ends.
        await deleted.ShouldNotBeNull();
    }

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

    private long RequestSeq() =>
        long.Parse(_fixture.Column("SELECT max(seq) FROM event WHERE kind = 'request'").Single(), System.Globalization.CultureInfo.InvariantCulture);

    private string Cursor() => _fixture.Column("SELECT cursor FROM thread_workflow").Single();

    private void WriteFlow() =>
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Signed off
            steps:
              - loop:
                  until: brief_ok.decision == "accept"
                  max_rounds: 3
                  steps:
                    - agent: architect
                      with:
                        feedback: brief_ok.feedback
                    - id: brief_ok
                      gate:
                        show: [architect.plan, architect.files, developer.summary]
              - agent: developer
            """);

    /// <summary>The architect runs once and the thread waits at the gate in round 1, its card shown.</summary>
    private async Task<ThreadId> AtGateAsync()
    {
        WriteFlow();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Planned));
        ThreadId thread = await StartAsync();
        await AskedAsync(thread);
        return thread;
    }

    /// <summary>
    /// Waits for the gate's card and returns the request it answers. A turn's end sets the state before its write commits;
    /// the card is shown only once the store holds the request, and only then is an answer taken (ADR 0056).
    /// </summary>
    private async Task<long> AskedAsync(ThreadId thread)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Gate is not null);
        return view.Gate!.RequestSeq;
    }

    /// <summary>Answers the gate waiting now, then waits until <paramref name="steps"/> step headers show and the thread rests in <paramref name="state"/>.</summary>
    private async Task AnswerAndWaitAsync(ThreadId thread, GateAnswer answer, ThreadState state, int steps = 2)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Gate is not null);
        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, answer, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(rested => rested.Items.OfType<StepHeaderItem>().Count() == steps && rested.Header?.State == state && rested.Header.State != ThreadState.Working);
    }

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
