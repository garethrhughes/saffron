using Saffron.Contracts.Hosting;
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
/// Issue #67 (ADR 0069, amendment 8): a turn's end that asks the user, and that the store does not take, ends the thread Failed with
/// Retry at the step that ran, never at Needs you with no card; and an end that throws as it is made is still an end. The publish stop is
/// in <c>PublishTests</c>, the project commands card in <c>CommandFinderTests</c>.
/// </summary>
public sealed class QuestionRefusedTests : WorkflowQuestionWorld
{
    [Theory]
    [InlineData(Refusal.Refused)]
    [InlineData(Refusal.HandedOver)]
    [InlineData(Refusal.OnItsWay)]
    public async System.Threading.Tasks.Task A_sign_off_that_is_not_saved_fails_the_thread_and_Retry_asks_it(Refusal how)
    {
        ThreadId thread = await StartRefusedAsync(AgentThenSign, how);
        await using ThreadView view = Fixture.Observe(thread);
        await FailedAsync(view);

        view.Items.OfType<StepHeaderItem>().Single().Outcome.ShouldBe(StepOutcome.Failed);
        Stored("request").ShouldBe(0);
        Fixture.Column("SELECT state FROM thread").ShouldBe(["failed"]);
        Fixture.Column("SELECT json_extract(payload_json, '$.from') || ' ' || json_extract(payload_json, '$.to') FROM event WHERE kind = 'state_changed' ORDER BY seq DESC LIMIT 1").ShouldBe(["working failed"]);

        Enqueue();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Gate is not null);
        Sent()[1..].ShouldBe([ThreadEngine.RetryText]);
        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await view.WaitForStateAsync(ThreadState.Done);
        Sent().Length.ShouldBe(3);
    }

    /// <summary>What was returned is kept nowhere, so an open view does not show it, and the step is not shown as handed off.</summary>
    [Fact]
    public async System.Threading.Tasks.Task An_open_view_is_never_shown_what_was_not_saved()
    {
        await StartFixtureAsync(AgentThenSign);
        TurnGate gate = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = await StartThreadAsync();
        await gate.Reached.WaitAsync(Patience.Limit, Token);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        RefuseQuestion(Refusal.Refused);

        gate.Release();

        await FailedAsync(view);
        view.Items.OfType<ReturnedItem>().ShouldBeEmpty();
        view.Batches.SelectMany(batch => batch.Deltas).OfType<GateCardChanged>().ShouldAllBe(change => change.Card == null);
    }

    [Fact]
    public async System.Threading.Tasks.Task What_the_agent_said_and_did_before_the_end_is_stored_with_the_failure()
    {
        await StartFixtureAsync(AgentThenSign);
        RefuseQuestion(Refusal.Refused);
        Fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("All done")).Emit(ToolEventTests.Read("c1")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));

        ThreadId thread = await StartThreadAsync();
        await StateAsync(thread, ThreadState.Failed);

        await using ThreadView again = Fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Header is not null);
        again.Items.OfType<AgentMessageItem>().Count().ShouldBe(1);
        Fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'tool_result'").ShouldBe(["interrupted"]);
        Fixture.Column("SELECT count(*) FROM message_in_flight").ShouldBe(["0"]);
    }

    [Fact]
    public async System.Threading.Tasks.Task With_every_write_refused_it_is_still_failed_and_a_restart_offers_Retry_again()
    {
        await StartFixtureAsync(AgentThenSign);
        Store!.HoldWrite = command => EndsAStep(command) ? System.Threading.Tasks.Task.FromException(new StoreWriteException("The test refused this write.")) : null;
        Enqueue();
        ThreadId thread = await StartThreadAsync();
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await FailedAsync(view);
        }

        Store.HoldWrite = null;
        Fixture.Column("SELECT state FROM thread").ShouldBe(["working"]);
        await Fixture.RestartAsync();
        await StateAsync(thread, ThreadState.Failed);

        Enqueue();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using ThreadView asked = Fixture.Observe(thread);
        await asked.WaitForAsync(seen => seen.Gate is not null);
    }

    [Theory]
    [InlineData(Refusal.Refused)]
    [InlineData(Refusal.OnItsWay)]
    public async System.Threading.Tasks.Task A_loops_question_that_is_not_saved_fails_the_thread_and_Retry_asks_it(Refusal how)
    {
        await StartFixtureAsync(LoopFirst);
        RefuseQuestion(how);
        ThreadId thread = await StartThreadAsync();
        await RunCommandsAsync(thread, seen => seen.Header?.State == ThreadState.Failed);
        await using ThreadView view = Fixture.Observe(thread);
        await FailedAsync(view);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);

        await view.WaitForAsync(seen => seen.Rounds is not null);
        Enqueue();
        await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
        await view.WaitForStateAsync(ThreadState.Done);
    }

    /// <summary>The loop's end is marked on the header of the agent step before the check: the mark goes with the question.</summary>
    [Fact]
    public async Task A_loop_whose_question_is_not_saved_is_not_shown_as_ended()
    {
        await StartFixtureAsync("""
            name: Loop
            steps:
              - loop:
                  until: check.exit_code == 0
                  max_rounds: 1
                  steps:
                    - agent: developer
                    - id: check
                      run: "exit 1"
            """);
        RefuseQuestion(Refusal.Refused);
        Enqueue();
        ThreadId thread = await StartThreadAsync();
        await using ThreadView view = Fixture.Observe(thread);
        await RunCommandsAsync(thread, seen => seen.Header?.State == ThreadState.Failed);
        await FailedAsync(view);

        view.Items.OfType<StepHeaderItem>().Single().LoopEnd.ShouldBeNull();
    }

    /// <summary>A message sent after the gate's Stop has the gate ask again when its turn ends.</summary>
    [Fact]
    public async System.Threading.Tasks.Task A_sign_off_asked_again_that_is_not_saved_fails_the_thread_and_Retry_asks_it()
    {
        ThreadId thread = await StartAsync(AgentThenSign, returns: true);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        await AnswerGateAsync(thread, GateAnswers.Stop);
        await view.WaitForStateAsync(ThreadState.Stopped);
        RefuseQuestion(Refusal.Refused);
        Enqueue();

        (await Threads.SendAsync(thread, Note, Token)).ShouldBe(SendBlock.None);
        await FailedAsync(view);

        Enqueue();
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Gate is not null);
        Sent()[^2..].ShouldBe([Note, ThreadEngine.RetryText]);
    }

    /// <summary>The question is saved; what is written after it about the token is not. The card is the user's to answer.</summary>
    [Fact]
    public async System.Threading.Tasks.Task A_refused_write_after_the_question_was_saved_does_not_take_its_card()
    {
        await StartFixtureAsync(AgentThenSign);
        TurnGate gate = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = await StartThreadAsync();
        await gate.Reached.WaitAsync(Patience.Limit, Token);
        Fixture.Provider.Enqueue(new FakeTurn().Emit(new TurnFailed(RunErrorKind.CredentialRejected, Retryable: true, RetryAfter: null, "rejected")));
        await using ThreadView another = Fixture.Observe(await Fixture.RunThreadAsync("Another", ThreadState.Failed));

        // The rejection is marked after the thread's end is published (corrections log 35), and its own write is not the one to refuse.
        await another.WaitForAsync(seen => seen.Composer?.Block == SendBlock.CredentialRejected);
        bool refused = false;
        Store!.FailWrite = command => refused = command.Ops is [SetSetting];

        gate.Release();

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        refused.ShouldBeTrue();
    }

    /// <summary>What throws as the end is made, once: the thread fails with Retry, and the end is stored once.</summary>
    [Fact]
    public async System.Threading.Tasks.Task An_end_that_throws_as_it_is_made_fails_the_thread_with_Retry()
    {
        await Fixture.StartAsync();
        ThreadId thread = await StartThrowingAsync(times: 1);

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.Interrupted, true));
        Stored("step_finished").ShouldBe(1);
        Stored("tool_result").ShouldBe(1);
        await GoesOnAsync(thread);
    }

    [Fact]
    public async System.Threading.Tasks.Task An_end_that_throws_however_it_is_made_still_fails_the_thread_with_Retry()
    {
        await Fixture.StartAsync();
        ThreadId thread = await StartThrowingAsync(times: int.MaxValue);

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.Interrupted, true));
        Stored("step_finished").ShouldBe(0);
        Fixture.Provider.KnownToolNames = ScratchpadPolicy.Tools;
        await GoesOnAsync(thread);
    }

    /// <summary>How the write that asks is not made.</summary>
    public enum Refusal
    {
        /// <summary>The store refuses it, as on a full disk.</summary>
        Refused,

        /// <summary>The store throws as it is given the command, under the thread's lock.</summary>
        HandedOver,

        /// <summary>The write itself ends with an exception no one names.</summary>
        OnItsWay,
    }

    /// <summary>With one slot in all, Retry runs at once and the thread ends.</summary>
    private async System.Threading.Tasks.Task GoesOnAsync(ThreadId thread)
    {
        Fixture.Provider.Enqueue(FakeTurn.Reply("Again"));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);
        Fixture.Column("SELECT state FROM thread").ShouldBe(["done"]);
    }

    private async System.Threading.Tasks.Task<ThreadId> StartThrowingAsync(int times)
    {
        Fixture.Provider.Enqueue(new FakeTurn().Session().Emit(ToolEventTests.Read("c1")).Host((_, _) =>
        {
            // Read when the call left open is closed, as the turn's end is made.
            Fixture.Provider.KnownToolNames = new Throwing(times);
            return System.Threading.Tasks.Task.CompletedTask;
        }).Emit(new TurnCompleted()));
        return await Fixture.StartThreadAsync("Go");
    }

    private async System.Threading.Tasks.Task<ThreadId> StartRefusedAsync(string flow, Refusal how)
    {
        await StartFixtureAsync(flow);
        RefuseQuestion(how);
        Enqueue();
        return await StartThreadAsync();
    }

    private async System.Threading.Tasks.Task StartFixtureAsync(string flow)
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), flow);
        await Fixture.StartAsync();
    }

    private async System.Threading.Tasks.Task<ThreadId> StartThreadAsync() =>
        (await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token))
            .ShouldBeOfType<ThreadStarted>().Id;

    private void RefuseQuestion(Refusal how) => Store!.HoldWrite = command =>
    {
        if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request) || !EndsAStep(command))
        {
            return null;
        }

        Store.HoldWrite = null;
        return how switch
        {
            Refusal.HandedOver => throw new TimeoutException(),
            Refusal.OnItsWay => System.Threading.Tasks.Task.FromException(new TimeoutException()),
            _ => System.Threading.Tasks.Task.FromException(new StoreWriteException("The test refused this write.")),
        };
    };

    private static bool EndsAStep(WriteCommand command) => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.StepFinished);

    private static async System.Threading.Tasks.Task FailedAsync(ThreadView view)
    {
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Failed && seen.Failure is not null);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.StorageFailed, true));
        (view.Gate, view.Rounds).ShouldBe((null, null));
    }

    private int Stored(string kind) => int.Parse(Fixture.Column($"SELECT count(*) FROM event WHERE kind = '{kind}'").Single(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The names of the tools the provider knows, which cannot be read the first <paramref name="times"/> times.</summary>
    private sealed class Throwing(int times) : IReadOnlyCollection<string>
    {
        private int _left = times;

        public int Count => 0;

        public IEnumerator<string> GetEnumerator() => _left-- > 0 ? throw new TimeoutException() : Enumerable.Empty<string>().GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
