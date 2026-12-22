using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Notifications;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Issue #76 (ADR 0069, amendment 6): Retry repeats what failed. At a workflow's question that is the user's own message, when its
/// turn failed, and otherwise the question itself. No task starts before the sign-off that stands before it.
/// </summary>
public sealed class RetryAtAQuestionTests : WorkflowQuestionWorld
{
    private const string Aside = "An aside";
    private const string Blocked = """{"summary":"Stuck.","blocked":"Which colours?"}""";

    private const string FailingLoop = """
        name: Failing loop
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 1
              on_exhausted: fail
              steps:
                - id: check
                  run: "exit 1"
          - agent: developer
        """;

    /// <summary>A loop that goes on when its rounds run out, and asks all the same when its agent is blocked.</summary>
    private const string BlockedLoop = """
        name: Blocked loop
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 2
              on_exhausted: continue
              steps:
                - agent: developer
                - id: check
                  run: "exit 1"
          - agent: developer
            id: after
        """;

    private const string TwoQuestions = """
        name: Two questions
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 1
              steps:
                - id: check
                  run: "exit 1"
          - id: first
            gate: {}
          - id: second
            gate: {}
          - agent: developer
        """;

    // --- the user's own message failed

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, Note)]
    [InlineData(true, null)]
    [InlineData(true, Note)]
    public async Task Retry_after_a_message_at_a_stopped_sign_off_failed_sends_it_again_and_the_sign_off_asks_again(bool sessionBegan, string? note)
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await AnswerGateAsync(thread, GateAnswers.Stop);
        await StateAsync(thread, ThreadState.Stopped);
        FakeTurn failing = sessionBegan ? new FakeTurn().Session() : new FakeTurn();
        Fixture.Provider.Enqueue(failing.Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test")));
        (await Threads.SendAsync(thread, Aside, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Failed);
        await Fixture.RestartAsync();
        Enqueue();

        (await Threads.RetryAsync(thread, note, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
        }

        string again = sessionBegan ? note ?? ThreadEngine.RetryText : note is null ? Aside : Aside + "\n\n" + note;
        Sent().ShouldBe([Aside, again]);
        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent()[2..].ShouldBe([Task]);
    }

    /// <summary>The card an earlier build left says the copy can't be read; it can now, and the message it refused reached no agent.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_message_an_earlier_build_refused_at_a_sign_off_is_offered_Retry_which_sends_it(bool agentRan)
    {
        ThreadId thread = await StartAsync(agentRan ? AgentThenSign : SignFirst, returns: agentRan);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await FailAndRefuseAsAnEarlierBuildDidAsync(thread, Aside);
        int before = Sent().Length;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Failure is not null);
            (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.WorkflowCopyUnreadable, true));
        }

        Enqueue();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
        }

        Sent()[before..].ShouldBe([Aside]);
        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent()[(before + 1)..].ShouldHaveSingleItem().ShouldEndWith(Task);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Every_message_an_earlier_build_refused_at_a_sign_off_is_sent_oldest_first_and_not_again_once_a_session_may_have_them(bool agentRan)
    {
        ThreadId thread = await StartAsync(agentRan ? AgentThenSign : SignFirst, returns: agentRan);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await FailAndRefuseAsAnEarlierBuildDidAsync(thread, "One", "Two");
        int before = Sent().Length;

        await RetryFailsAsync(thread);
        Sent()[before..].ShouldBe(["One\n\nTwo"]);
        await Fixture.RestartAsync();
        await RetryAsksAgainAsync(thread);

        Sent()[(before + 1)..].ShouldBe([ThreadEngine.RetryText]);
    }

    /// <summary>The last message's turn began in the agent's session, which never had the first: that goes ahead of the fixed text, once.</summary>
    [Fact]
    public async Task A_refused_message_is_sent_with_the_Retry_of_a_later_one_whose_session_had_begun()
    {
        ThreadId thread = await StartAsync(AgentThenSign, returns: true);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await FailAndRefuseAsAnEarlierBuildDidAsync(thread, "One");
        Fixture.Provider.Enqueue(Failing());
        (await Threads.SendAsync(thread, "Two", Token)).ShouldBe(SendBlock.None);
        await RetriesRestedAsync(thread, "Two");

        await RetryFailsAsync(thread);
        await RetryAsksAgainAsync(thread);

        Sent()[1..].ShouldBe(["Two", "One\n\n" + ThreadEngine.RetryText, ThreadEngine.RetryText]);
    }

    [Fact]
    public async Task Every_message_an_earlier_build_refused_at_the_rounds_goes_with_the_round_oldest_first()
    {
        ThreadId thread = await StartAsync(LoopFirst);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        await FailAndRefuseAsAnEarlierBuildDidAsync(thread, "One", "Two");

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        Enqueue();
        await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
        await StateAsync(thread, ThreadState.Done);

        Sent().ShouldBe([Task + "\n\nOne\n\nTwo"]);
    }

    /// <summary>The turn's own request to run a tool is no question of the workflow's: the message still waits.</summary>
    [Fact]
    public async Task A_message_whose_turn_asked_to_run_a_tool_and_then_failed_is_what_Retry_repeats()
    {
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n", tools: "[Read, Bash]");
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await AnswerGateAsync(thread, GateAnswers.Stop);
        await StateAsync(thread, ThreadState.Stopped);
        using FakeAsk ask = FakeAsk.Command("c1", "npm install");
        Fixture.Provider.Enqueue(new FakeTurn().Session().Ask(ask).Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test")));
        (await Threads.SendAsync(thread, Aside, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.Deny, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Failure is not null);
        }

        await RetryAsksAgainAsync(thread);

        Sent().ShouldBe([Aside, ThreadEngine.RetryText]);
    }

    [Fact]
    public async Task A_copy_that_still_cannot_be_read_is_not_offered_Retry()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await DamageAsync("json_set(cursor, '$.last_ran', json('[]'))");
        await FailsClosedAsync(thread);
        await Fixture.RestartAsync();

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Failure is not null);

        view.Failure!.CanRetry.ShouldBeFalse();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.ThreadBusy);
    }

    /// <summary>A message at a loop's rounds is one more round with its words, so that is what Retry repeats; the rounds are asked about after it.</summary>
    [Fact]
    public async Task A_message_an_earlier_build_refused_at_the_rounds_runs_its_round_with_Retry_and_its_words_reach_the_next_agent_once()
    {
        ThreadId thread = await StartAsync(LoopFirst);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        await FailAndRefuseAsAnEarlierBuildDidAsync(thread, Aside);

        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        Enqueue();
        await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
        await StateAsync(thread, ThreadState.Done);

        Sent().ShouldBe([Task + "\n\n" + Aside + "\n\n" + Note]);
    }

    private static FakeTurn Failing() => new FakeTurn().Session().Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test"));

    private async Task RetryFailsAsync(ThreadId thread)
    {
        Fixture.Provider.Enqueue(Failing());
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RetriesRestedAsync(thread, string.Empty);
    }

    /// <summary>The turn of the newest message, <paramref name="text"/>, has failed as the provider said.</summary>
    private async Task RetriesRestedAsync(ThreadId thread, string text)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Failure?.Kind == RunErrorKind.ProviderError && seen.Items.OfType<UserMessageItem>().Last().Text == text);
    }

    private async Task RetryAsksAgainAsync(ThreadId thread)
    {
        Enqueue();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
    }

    // --- a loop that fails never asks

    [Fact]
    public async Task Retry_at_a_loop_that_fails_runs_its_round_and_never_asks_whatever_failed_last()
    {
        ThreadId thread = await StartAsync(FailingLoop);
        await RunCommandsAsync(thread, seen => seen.Failure is not null);
        await FailAndRefuseAsAnEarlierBuildDidAsync(thread, Aside);
        int steps = StepsStarted();

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null || seen.Rounds is not null);
            view.Rounds.ShouldBeNull();
        }

        await RunCommandsAsync(thread, seen => seen.Failure is not null);
        StepsStarted().ShouldBe(steps + 1);
        await using ThreadView failed = Fixture.Observe(thread);
        await failed.WaitForAsync(seen => seen.Failure is not null);
        (failed.Failure!.Kind, failed.Failure.CanRetry, failed.Rounds).ShouldBe((RunErrorKind.RoundsExhausted, true, null));

        // Its words wait for the next agent step, as any message's at a loop do; the task is no such words.
        Fixture.Column("SELECT json_extract(payload_json, '$.text') FROM event WHERE seq IN (SELECT value FROM thread_workflow, json_each(cursor, '$.notes'))").ShouldBe([Aside]);
    }

    // --- the question itself was lost

    [Fact]
    public async Task Retry_at_a_loop_an_agents_block_ended_asks_again_with_its_reason_though_it_goes_on_when_its_rounds_run_out()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), BlockedLoop);
        await Fixture.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        ThreadId thread = (await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Rounds is not null);
        }

        await FailAsAnEarlierBuildDidAsync(thread);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);

        await using ThreadView again = Fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Rounds is not null);
        (again.Rounds!.Reason, again.Rounds.Agent, again.Rounds.Blocked).ShouldBe((LoopEndReason.Blocked, "developer", "Which colours?"));
        Sent().Length.ShouldBe(1);
    }

    [Fact]
    public async Task The_side_panels_row_says_the_thread_needs_the_user_again()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await FailAsAnEarlierBuildDidAsync(thread);
        await using IAsyncEnumerator<AllThreadsDeltaBatch> rows = Fixture.Engine.Workspace.ObserveAllThreadsAsync(Token).GetAsyncEnumerator(Token);
        (await rows.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);

        do
        {
            (await rows.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        }
        while (!rows.Current.Deltas.OfType<AllThreadsRowChanged>().Any(change => change.Row.Id == thread && change.Row.State == ThreadState.NeedsYou));
    }

    [Fact]
    public async Task Retry_on_a_thread_being_deleted_asks_nothing()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await FailAsAnEarlierBuildDidAsync(thread);
        TaskCompletionSource deleting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> asked = [];
        Store!.HoldWrite = command =>
        {
            asked.AddRange(command.Ops.OfType<AppendEvent>().Select(op => op.Event.Kind));
            if (!command.Ops.OfType<DeleteThread>().Any())
            {
                return null;
            }

            deleting.TrySetResult();
            return release.Task;
        };
        System.Threading.Tasks.Task deletion = Threads.DeleteAsync(thread, Token);
        await deleting.Task.WaitAsync(Patience.Limit, Token);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        release.SetResult();
        await deletion.WaitAsync(Patience.Limit, Token);

        asked.ShouldNotContain(EventKinds.Request);
    }

    [Fact]
    public async Task Retry_at_a_loop_an_earlier_build_failed_asks_again_and_runs_no_round()
    {
        ThreadId thread = await StartAsync(LoopFirst);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        await FailAsAnEarlierBuildDidAsync(thread);
        int steps = StepsStarted();

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await Fixture.StartAfterAKillAsync();

        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            view.Rounds.ShouldNotBeNull().Reason.ShouldBe(LoopEndReason.Rounds);
            view.Failure.ShouldBeNull();
        }

        StepsStarted().ShouldBe(steps);
        Enqueue();
        await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent().ShouldBe([Task]);
    }

    /// <summary>The decision of 2026-12-23: no agent starts before the sign-off that stands before it, whatever made the thread Failed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retry_at_a_sign_off_an_earlier_build_failed_asks_again_and_starts_no_agent(bool agentRan)
    {
        ThreadId thread = await StartAsync(agentRan ? AgentThenSign : SignFirst, returns: agentRan);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        long asked = await AskedAsync(thread);
        await FailAsAnEarlierBuildDidAsync(thread);
        int before = Sent().Length;
        int notified = Fixture.Notifier.Sent.Count;

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
            (view.Header!.State, view.Header.Reason, view.Failure).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.Gate, null));
            view.Gate!.RequestSeq.ShouldBeGreaterThan(asked);
        }

        Fixture.Notifier.Sent.Skip(notified).ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.NeedsYou);
        Sent().Length.ShouldBe(before);
        await Fixture.StartAfterAKillAsync();
        await Fixture.RestartAsync();
        (await AskedAsync(thread)).ShouldBeGreaterThan(asked);
        Sent().Length.ShouldBe(before);

        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent().Length.ShouldBe(before + 1);
        Sent()[^1].ShouldEndWith(Task);
    }

    [Fact]
    public async Task Retry_at_a_sign_off_whose_question_theStore_refuses_changes_nothing_and_can_be_pressed_again()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await FailAsAnEarlierBuildDidAsync(thread);
        string cursor = Cursor();
        bool refused = false;
        Store!.HoldWrite = command =>
        {
            if (refused || !command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request))
            {
                return null;
            }

            refused = true;
            return System.Threading.Tasks.Task.FromException(new TimeoutException());
        };

        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.NotSaved);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            (view.Header!.State, view.Gate, view.Failure!.CanRetry).ShouldBe((ThreadState.Failed, null, true));
        }

        Cursor().ShouldBe(cursor);
        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.None);
        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent().ShouldBe([Task + "\n\n" + Note]);
    }

    // --- a question the store does not hold yet

    [Theory]
    [InlineData("retry")]
    [InlineData("retry at the rounds")]
    [InlineData("rounds answer")]
    [InlineData("gate answer")]
    public async Task A_question_takes_no_answer_until_the_store_holds_it_and_the_view_goes_back_when_it_is_refused(string move)
    {
        ThreadId thread = await StartAsync(TwoQuestions);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        if (move is "retry" or "gate answer")
        {
            await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
            await using ThreadView at = Fixture.Observe(thread);
            await at.WaitForAsync(seen => seen.Gate is not null);
        }

        if (move is "retry" or "retry at the rounds")
        {
            await FailAsAnEarlierBuildDidAsync(thread);
        }

        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource refuse = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request))
            {
                return null;
            }

            reached.TrySetResult();
            return refuse.Task;
        };
        long last = long.Parse(Fixture.Column("SELECT max(seq) FROM event").Single(), CultureInfo.InvariantCulture);
        long asked = long.Parse(Fixture.Column("SELECT max(seq) FROM event WHERE kind = 'request'").Single(), CultureInfo.InvariantCulture);
        Task<SendBlock> moving = move switch
        {
            "retry" or "retry at the rounds" => Threads.RetryAsync(thread, note: null, Token),
            "rounds answer" => Threads.AnswerRoundsAsync(thread, asked, RoundsAnswer.Accept, note: null, Token),
            _ => Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.Accept), Token),
        };
        await reached.Task.WaitAsync(Patience.Limit, Token);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);

        (view.Gate, view.Rounds).ShouldBe((null, null));
        for (long seq = last + 1; seq < last + 12; seq++)
        {
            (await Threads.AnswerRoundsAsync(thread, seq, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.ThreadBusy);
            (await Threads.AnswerGateAsync(thread, seq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.ThreadBusy);
        }

        refuse.SetException(new TimeoutException());
        (await moving.WaitAsync(Patience.Limit, Token)).ShouldBe(SendBlock.NotSaved);
        await view.WaitForAsync(seen => move switch
        {
            "retry" or "retry at the rounds" => seen is { Header.State: ThreadState.Failed, Failure.CanRetry: true, Gate: null, Rounds: null },
            "rounds answer" => seen.Rounds?.RequestSeq == asked && seen.Gate is null,
            _ => seen.Gate?.RequestSeq == asked,
        });
        Sent().ShouldBeEmpty();
    }
}
