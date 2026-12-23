using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Issue #80 (ADR 0069, amendment 7): a turn that ended before its session began gave the agent nothing, so Retry sends the user's
/// words again: once, oldest first, and never ahead of a sign-off. What may have been had is not sent twice.
/// </summary>
public sealed class RetrySendsAgainTests : WorkflowQuestionWorld
{
    private const string One = "One";
    private const string Two = "Two";
    private const string Wrong = """{"other":1}""";

    private const string ContinuingLoop = """
        name: Continuing loop
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 2
              steps:
                - agent: developer
                  context: continue
                - agent: reviewer
        """;

    private const string Approved = """{"verdict":"approved"}""";
    private const string Changes = """{"verdict":"changes_requested"}""";

    // --- an agent's own thread

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, Note)]
    [InlineData(true, null)]
    [InlineData(true, Note)]
    public async Task A_message_whose_turn_failed_before_its_session_is_sent_again_once_with_the_note_after_it(bool restart, string? note)
    {
        ThreadId thread = await AgentRanAsync();
        await SendFailsAsync(thread, One, BeforeSession());
        if (restart)
        {
            await Fixture.RestartAsync();
        }

        await RetryAsync(thread, note, AfterSession());
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[1..].ShouldBe([One, note is null ? One : One + "\n\n" + note, ThreadEngine.RetryText]);
        Fixture.Provider.Requests[^1].Session.ShouldBeOfType<ResumeSession>();
    }

    [Fact]
    public async Task Every_message_and_note_no_session_had_is_sent_oldest_first_however_often_Retry_fails()
    {
        ThreadId thread = await AgentRanAsync();
        await SendFailsAsync(thread, One, BeforeSession());
        await SendFailsAsync(thread, Two, BeforeSession());
        await RetryAsync(thread, Note, BeforeSession());
        await RetryAsync(thread, note: null, BeforeSession());
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        string all = One + "\n\n" + Two + "\n\n" + Note;
        Sent()[1..].ShouldBe([One, Two, all, all, all]);
        await SendFailsAsync(thread, "Three", BeforeSession());
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);
        Sent()[^1].ShouldBe("Three");
    }

    [Fact]
    public async Task With_no_session_at_all_the_first_message_goes_with_the_later_one()
    {
        await Fixture.StartAsync();
        ThreadId thread = await StartAgentAsync(BeforeSession(), ThreadState.Failed);
        await SendFailsAsync(thread, One, BeforeSession());

        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        Sent().ShouldBe([Task, One, Task + "\n\n" + One]);
    }

    /// <summary>Nothing recorded the turn's end, so it isn't known whether the session has the words: they are not sent twice.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_kill_before_the_turns_end_is_stored_leaves_the_fixed_text(bool onTheRetry)
    {
        ThreadId thread = await AgentRanAsync();
        TurnGate never = new();
        FakeTurn killed = new FakeTurn().Wait(never);
        if (onTheRetry)
        {
            await SendFailsAsync(thread, One, BeforeSession());
            Fixture.Provider.Enqueue(killed);
            (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        }
        else
        {
            Fixture.Provider.Enqueue(killed);
            (await Threads.SendAsync(thread, One, Token)).ShouldBe(SendBlock.None);
        }

        await never.Reached.WaitAsync(Patience.Limit, Token);
        await Fixture.StartAfterAKillAsync();
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[^2..].ShouldBe([One, ThreadEngine.RetryText]);
    }

    [Fact]
    public async Task A_turn_an_older_build_ended_keeps_the_fixed_text()
    {
        ThreadId thread = await AgentRanAsync();
        await SendFailsAsync(thread, One, BeforeSession());
        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute("UPDATE event SET payload_json = json_remove(payload_json, '$.session_began') WHERE kind = 'step_finished'");
        await Fixture.StartAsync();

        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[^1].ShouldBe(ThreadEngine.RetryText);
    }

    /// <summary>A runtime that failed its start-up check may have taken the message first.</summary>
    [Theory]
    [InlineData(RunErrorKind.RuntimeIncompatible)]
    [InlineData(RunErrorKind.RuntimeNotTrusted)]
    public async Task A_refused_start_up_check_is_not_known_to_have_taken_nothing(RunErrorKind kind)
    {
        ThreadId thread = await AgentRanAsync();
        await SendFailsAsync(thread, One, new FakeTurn().Emit(new TurnFailed(kind, Retryable: false, RetryAfter: null, "test")));
        await SendFailsAsync(thread, Two, BeforeSession());

        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[^1].ShouldBe(Two);
    }

    [Fact]
    public async Task A_message_whose_start_the_store_refused_is_stored_with_the_turns_end_and_sent_with_Retry()
    {
        ThreadId thread = await AgentRanAsync();
        RefuseNext(EventKinds.StepStarted);
        (await Threads.SendAsync(thread, One, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Failed);
        await Fixture.RestartAsync();

        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[1..].ShouldBe([One]);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.text') = 'One' AND json_extract(payload_json, '$.origin') IS NULL").ShouldBe(["1"]);
    }

    [Fact]
    public async Task A_turns_end_the_store_refused_leaves_the_fixed_text()
    {
        ThreadId thread = await AgentRanAsync();
        RefuseNext(EventKinds.StepFinished);
        await SendFailsAsync(thread, One, BeforeSession());

        await RetryAsync(thread, note: null, BeforeSession());
        await SendFailsAsync(thread, Two, BeforeSession());
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[1..].ShouldBe([One, ThreadEngine.RetryText, Two, Two]);
    }

    /// <summary>The card shows, and Retry can be pressed, before the turn's end is in the store: Retry waits for it.</summary>
    [Fact]
    public async Task Retry_pressed_before_the_turns_end_is_stored_reads_it()
    {
        ThreadId thread = await AgentRanAsync();
        TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource stored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Store!.HoldWrite = command =>
        {
            if (command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.StepFinished))
            {
                (Store.HoldWrite, Store.HeldFlushCommitted, Store.BeforeFlushBlocking) = (null, stored.SetResult, go.Task);
            }

            return null;
        };
        await SendFailsAsync(thread, One, BeforeSession());
        Store.BeforeFlush = () =>
        {
            go.SetResult();
            return stored.Task;
        };
        Enqueue();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[1..].ShouldBe([One, One]);
    }

    [Fact]
    public async Task What_was_never_had_before_a_step_that_completed_is_not_sent_later()
    {
        ThreadId thread = await AgentRanAsync();
        await SendFailsAsync(thread, One, BeforeSession());
        Enqueue();
        (await Threads.SendAsync(thread, Two, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);
        await SendFailsAsync(thread, "Three", BeforeSession());
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[1..].ShouldBe([One, Two, "Three", "Three"]);
    }

    /// <summary>Two presses: the first read the thread, then the second sent the message and failed, before the first would start a turn.</summary>
    [Fact]
    public async Task A_Retry_that_read_the_thread_before_another_ran_sends_nothing()
    {
        ThreadId thread = await AgentRanAsync();
        await SendFailsAsync(thread, One, BeforeSession());
        TaskCompletionSource looked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Store!.HoldRead = kinds =>
        {
            if (!kinds.SequenceEqual([EventKinds.StepFinished]))
            {
                return null;
            }

            Store.HoldRead = null;
            looked.SetResult();
            return read.Task;
        };
        Task<SendBlock> first = Threads.RetryAsync(thread, note: null, Token);
        await looked.Task.WaitAsync(Patience.Limit, Token);
        await RetryAsync(thread, note: null, AfterSession());
        read.SetResult();

        (await first.WaitAsync(Patience.Limit, Token)).ShouldBe(SendBlock.ThreadBusy);

        Sent()[1..].ShouldBe([One, One]);
    }

    [Fact]
    public async Task A_thread_with_no_session_and_no_message_to_send_starts_nothing()
    {
        await Fixture.StartAsync();
        ThreadId thread = await StartAgentAsync(BeforeSession(), ThreadState.Failed);
        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute("DELETE FROM event WHERE kind = 'message'");
        await Fixture.StartAsync();

        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.ThreadBusy);

        Sent().Length.ShouldBe(1);
    }

    /// <summary>The store's last end is the reply that missed; what failed since is another thing, whose end it refused.</summary>
    [Fact]
    public async Task The_reasons_a_reply_missed_are_sent_only_while_that_is_what_failed()
    {
        await Fixture.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        ThreadId thread = await StartAgentAsync(FakeTurn.Returning(Wrong), ThreadState.Failed);
        RefuseNext(EventKinds.StepFinished);
        await RetryAsync(thread, note: null, AfterSession());
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done);

        // The reply asked for again carries no preamble, so only the Retries are read.
        Fixture.Provider.Requests[^2].AfterPreamble().ShouldStartWith("Your reply did not return the JSON");
        Fixture.Provider.Requests[^1].AfterPreamble().ShouldBe(ThreadEngine.RetryText);
    }

    // --- a workflow's step

    [Fact]
    public async Task A_step_whose_session_never_had_its_round_is_given_it_again()
    {
        ThreadId thread = await SecondRoundFailsAsync(BeforeSession());
        await RetryAsync(thread, Note, BeforeSession());
        await RetryAsync(thread, note: null, AfterSession());
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done, FakeTurn.Returning(Approved));

        string given = Sent()[2];
        given.ShouldEndWith(Task);
        Sent()[3..^1].ShouldBe([given + "\n\n" + Note, given + "\n\n" + Note, ThreadEngine.RetryText]);
        Fixture.Provider.Requests[4].Session.ShouldBeOfType<ResumeSession>();
    }

    [Fact]
    public async Task A_message_to_a_step_whose_session_has_its_round_is_sent_again_alone()
    {
        ThreadId thread = await SecondRoundFailsAsync(AfterSession());
        await SendFailsAsync(thread, One, BeforeSession());
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done, FakeTurn.Returning(Approved));

        Sent()[3..^1].ShouldBe([One, One]);
    }

    [Fact]
    public async Task A_step_with_no_session_is_sent_its_task_once_and_the_message_after_it()
    {
        ThreadId thread = await StartAsync("name: One step\nsteps:\n  - agent: developer\n", BeforeSession());
        await StateAsync(thread, ThreadState.Failed);
        await SendFailsAsync(thread, One, BeforeSession());
        await RetryAsync(thread, Note, FakeTurn.Returning(Built), ThreadState.Done);

        Sent().ShouldBe([Task, Task + "\n\n" + One, Task + "\n\n" + One + "\n\n" + Note]);
    }

    [Fact]
    public async Task A_rounds_note_and_what_the_round_is_given_go_again_once()
    {
        ThreadId thread = await StartAsync(ContinuingLoop.Replace("max_rounds: 2", "max_rounds: 1", StringComparison.Ordinal), FakeTurn.Returning(Built), FakeTurn.Returning(Changes));
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        Fixture.Provider.Enqueue(BeforeSession());
        await AnswerRoundsAsync(thread, RoundsAnswer.OneMoreRound, One);
        await StateAsync(thread, ThreadState.Failed);
        await RetryAsync(thread, note: null, FakeTurn.Returning(Built), ThreadState.Done, FakeTurn.Returning(Approved));

        Sent()[2].ShouldEndWith(Task + "\n\n" + One);
        Sent()[3].ShouldBe(Sent()[2]);
    }

    // --- a sign-off

    [Theory]
    [InlineData(null)]
    [InlineData(Note)]
    public async Task A_message_at_a_stopped_sign_off_no_session_had_is_sent_again_and_no_task_goes_before_the_sign_off(string? note)
    {
        ThreadId thread = await StartAsync(AgentThenSign, FakeTurn.Returning(Built));
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await AnswerGateAsync(thread, GateAnswers.Stop);
        await StateAsync(thread, ThreadState.Stopped);
        await SendFailsAsync(thread, One, BeforeSession());
        await RetryAsync(thread, note, BeforeSession());
        await Fixture.RestartAsync();
        Enqueue();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);

        string again = note is null ? One : One + "\n\n" + note;
        Sent()[1..].ShouldBe([One, again, again]);
    }

    /// <summary>"One" was taken by a session; only "Two", which an earlier build refused, was not.</summary>
    [Fact]
    public async Task A_refused_message_after_one_a_session_had_is_sent_alone()
    {
        ThreadId thread = await StartAsync(AgentThenSign, FakeTurn.Returning(Built));
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await AnswerGateAsync(thread, GateAnswers.Stop);
        await StateAsync(thread, ThreadState.Stopped);
        await SendFailsAsync(thread, One, AfterSession());
        await FailAndRefuseAsAnEarlierBuildDidAsync(thread, Two);
        Enqueue();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);

        Sent()[1..].ShouldBe([One, Two]);
    }

    // --- a step Saffron runs itself

    [Fact]
    public async Task A_failed_run_step_retried_with_a_note_stores_the_note_alone_and_sends_it_to_no_agent()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.Deny, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForStateAsync(ThreadState.Failed);
        }

        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);

        Sent().ShouldBe([Task]);
        Fixture.Column("SELECT json_extract(payload_json, '$.text') FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.origin') = 'retry'").ShouldBe([Note]);
    }

    private static FakeTurn BeforeSession() => new FakeTurn().Emit(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "connect_timeout"));

    private static FakeTurn AfterSession() => new FakeTurn().Session().Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test"));

    /// <summary>The store refuses the next command with an event of <paramref name="kind"/>.</summary>
    private void RefuseNext(string kind) => Store!.FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == kind);

    private async Task<ThreadId> StartAgentAsync(FakeTurn turn, ThreadState state)
    {
        Fixture.Provider.Enqueue(turn);
        ThreadId thread = (await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "developer", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await StateAsync(thread, state);
        return thread;
    }

    /// <summary>A thread of one agent, whose session has had the task.</summary>
    private async Task<ThreadId> AgentRanAsync()
    {
        await Fixture.StartAsync();
        return await StartAgentAsync(FakeTurn.Returning(Built), ThreadState.Done);
    }

    private async Task<ThreadId> StartAsync(string flow, params FakeTurn[] turns)
    {
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [approved, changes_requested] }\n");
        foreach (FakeTurn turn in turns)
        {
            Fixture.Provider.Enqueue(turn);
        }

        return await StartAsync(flow, returns: false);
    }

    /// <summary>The developer's second round, in the session of its first, fails as <paramref name="failing"/> does.</summary>
    private async Task<ThreadId> SecondRoundFailsAsync(FakeTurn failing)
    {
        ThreadId thread = await StartAsync(ContinuingLoop, FakeTurn.Returning(Built), FakeTurn.Returning(Changes), failing);
        await StateAsync(thread, ThreadState.Failed);
        return thread;
    }

    private async Task SendFailsAsync(ThreadId thread, string text, FakeTurn turn)
    {
        Fixture.Provider.Enqueue(turn);
        await RestedAsync(thread, ThreadState.Failed, () => Threads.SendAsync(thread, text, Token));
    }

    private Task RetryAsync(ThreadId thread, string? note, FakeTurn turn, ThreadState state = ThreadState.Failed, params FakeTurn[] more)
    {
        foreach (FakeTurn next in (FakeTurn[])[turn, .. more])
        {
            Fixture.Provider.Enqueue(next);
        }

        return RestedAsync(thread, state, () => Threads.RetryAsync(thread, note, Token));
    }

    /// <summary>Sends, and waits until the turn it began has come to rest in <paramref name="state"/>.</summary>
    private async Task RestedAsync(ThreadId thread, ThreadState state, Func<Task<SendBlock>> send)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        int before = view.Items.OfType<UserMessageItem>().Count();
        (await send()).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Items.OfType<UserMessageItem>().Count() == before + 1 && seen.Header!.State == state);
    }
}
