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
/// Issue #56: whatever is thrown as an answer, a message or a Retry begins a step, the thread rests as it did or fails with Retry; it
/// never stays working with no turn. One slot only, so a slot kept is seen; the fixture's stop fails a quit that waits.
/// A publish step's answer is in <c>PublishTests</c>.
/// </summary>
public sealed class AnswerThrewTests : IAsyncDisposable
{
    /// <summary>The store throws as it is given the command, under the thread's lock.</summary>
    private const string HandedOver = "handed over";

    /// <summary>The write itself ends with it.</summary>
    private const string OnItsWay = "on its way";

    private const string Built = """{"summary":"Made it."}""";

    private readonly QueueWorld _world = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => _world.Threads;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Theory]
    [InlineData(HandedOver)]
    [InlineData(OnItsWay)]
    public async Task A_gates_answer(string when)
    {
        Flow("steps:\n  - agent: developer\n  - id: ok\n    gate:\n      show: [developer.summary]\n  - id: again\n    agent: developer\n");
        ThreadId thread = await StartFlowAsync(FakeTurn.Returning(Built));
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        long asked = view.Gate!.RequestSeq;
        Task<SendBlock> AnswerAsync() => Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.Accept), Token);

        await NotSavedAsync(thread, when, AnswerAsync, ThreadStateReason.Gate);

        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await AnswerAsync()).ShouldBe(SendBlock.None);
        await _world.StateAsync(thread, ThreadState.Done);
        _world.StepsStarted(thread).ShouldBe(3);
        Decisions(thread).ShouldBe(["1"]);
        await LoggedAsync();
    }

    [Theory]
    [InlineData(HandedOver)]
    [InlineData(OnItsWay)]
    public async Task A_steps_handoff_to_the_next_fails_the_thread_with_retry(string when)
    {
        Flow("steps:\n  - agent: developer\n  - id: again\n    agent: developer\n");
        await StartAsync();
        ThrowNext(when, command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Handoff));
        ThreadId thread = await StartFlowAsync(FakeTurn.Returning(Built), started: true);

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.StorageFailed, true));
        await _world.StateAsync(thread, ThreadState.Failed);
        _world.StepsStarted(thread).ShouldBe(1);
        await SlotIsFreeAsync();

        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await _world.StateAsync(thread, ThreadState.Done);
        _world.StepsStarted(thread).ShouldBe(3);
        await LoggedAsync();
    }

    [Fact]
    public async Task The_check_before_the_next_step_fails_the_thread_with_retry()
    {
        // Code review of the fix: past a step's own catches, and before the handoff has anything to put back.
        Flow("steps:\n  - agent: developer\n  - id: again\n    agent: developer\n");
        await StartAsync();
        ThreadId thread = await StartFlowAsync(
            new FakeTurn().Session().Host((_, _) =>
            {
                Fixture.Secrets.HoldExists = () =>
                {
                    Fixture.Secrets.HoldExists = null;
                    return Task.FromException(new TimeoutException());
                };
                return Task.CompletedTask;
            }).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()),
            started: true);

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.Interrupted, true));
        await _world.StateAsync(thread, ThreadState.Failed);
        await SlotIsFreeAsync();

        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await _world.StateAsync(thread, ThreadState.Done);
        _world.StepsStarted(thread).ShouldBe(3);
        await LoggedAsync();
    }

    [Theory]
    [InlineData(HandedOver)]
    [InlineData(OnItsWay)]
    public async Task A_turns_end_that_is_not_written_is_shown_and_the_thread_goes_on(string when)
    {
        // As when the store itself refuses it: the thread shows as it ended, and a restart would find it working and offer Retry.
        await StartAsync();
        TurnGate gate = new();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new TurnCompleted()));
        ThreadId thread = await Fixture.StartThreadAsync("One");
        await gate.Reached.WaitAsync(Patience.Limit, Token);
        await using IAsyncEnumerator<AllThreadsDeltaBatch> rows = Fixture.Engine.Workspace.ObserveAllThreadsAsync(Token).GetAsyncEnumerator(Token);
        (await rows.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        ThrowNext(when, command => command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Done));

        gate.Release();

        do
        {
            (await rows.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        }
        while (!rows.Current.Deltas.OfType<AllThreadsRowChanged>().Any(change => change.Row.Id == thread && change.Row.State == ThreadState.Done));
        Fixture.Provider.Enqueue(FakeTurn.Reply("Hello again"));
        (await Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
        await _world.StateAsync(thread, ThreadState.Done);
        await LoggedAsync();
    }

    [Theory]
    [InlineData(HandedOver)]
    [InlineData(OnItsWay)]
    public async Task A_rounds_answer(string when)
    {
        // The developer changes a file and says it is blocked, so its round is still reviewed, and the card says so (ADR 0069, amendment 2).
        WorkflowFiles.Agent(_world.HomeRoot, "reviewer", "  verdict: { type: text }\n");
        Flow("steps:\n  - loop:\n      until: reviewer.verdict == \"pass\"\n      max_rounds: 3\n      steps:\n        - agent: developer\n        - agent: reviewer\n");
        await StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Host((_, token) => File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "changed", token))
            .Emit(new OutputReturned("""{"summary":"Stuck.","blocked":"Not mine to decide."}""")).Emit(new TurnCompleted()));
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass"}"""));
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "Do it", new Placement(WorkspaceKind.Checkout, null), "workflow:flow");
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        RoundsCard card = view.Rounds!;
        (card.Reason, card.RoundRan, card.Met).ShouldBe((LoopEndReason.Blocked, true, true));
        long asked = card.RequestSeq;
        Task<SendBlock> AnswerAsync() => Threads.AnswerRoundsAsync(thread, asked, RoundsAnswer.OneMoreRound, note: null, Token);

        await NotSavedAsync(thread, when, AnswerAsync, ThreadStateReason.RoundsExhausted);
        await using (ThreadView reopened = Fixture.Observe(thread))
        {
            await reopened.WaitForAsync(seen => seen.Rounds is not null);
            reopened.Rounds.ShouldBe(card);
        }

        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass"}"""));
        (await AnswerAsync()).ShouldBe(SendBlock.None);
        await _world.StateAsync(thread, ThreadState.Done);
        _world.StepsStarted(thread).ShouldBe(4);
        Decisions(thread).ShouldBe(["1"]);
    }

    [Theory]
    [InlineData(HandedOver)]
    [InlineData(OnItsWay)]
    public async Task The_commands_cards_answer(string when)
    {
        await StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        WorkflowFiles.Write(Path.Combine(folder, AppIdentity.ProjectFolderName, "commands.yml"), "check: \"true\"\n");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Checkout, null));
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        long asked = view.Gate!.RequestSeq;
        Task<SendBlock> AnswerAsync() => Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.Accept), Token);

        await NotSavedAsync(thread, when, AnswerAsync, ThreadStateReason.Gate);
        (await Fixture.Store.ReadProjectCommandsAsync(project, Token)).State.AcceptedFileSha256.ShouldBeNull();

        Fixture.Provider.Enqueue(FakeTurn.Reply("Done."));
        (await AnswerAsync()).ShouldBe(SendBlock.None);
        await _world.StateAsync(thread, ThreadState.Done);
        _world.StepsStarted(thread).ShouldBe(1);
        Decisions(thread).ShouldBe(["1"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_message_or_a_retry_the_store_throws_at_is_not_sent_and_can_be_again(bool retry)
    {
        await StartAsync();
        Fixture.Provider.Enqueue(retry ? FakeTurn.Fails(RunErrorKind.TimedOut) : FakeTurn.Reply("Hello"));
        ThreadState rest = retry ? ThreadState.Failed : ThreadState.Done;
        ThreadId thread = await Fixture.RunThreadAsync("One", rest);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(rest);
        Task<SendBlock> SendAsync() => retry ? Threads.RetryAsync(thread, "Again", Token) : Threads.SendAsync(thread, "Again", Token);
        ThrowNext(HandedOver);

        (await SendAsync()).ShouldBe(SendBlock.NotSaved);

        _world.Stored(thread).ShouldBe(retry ? "failed" : "done");
        await SlotIsFreeAsync();
        Fixture.Provider.Enqueue(FakeTurn.Reply("Hello again"));
        (await SendAsync()).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);
        _world.StepsStarted(thread).ShouldBe(2);

        // The one that was not sent was never shown, nor its failure card taken away before the one that was.
        view.Batches.SelectMany(batch => batch.Deltas).OfType<ItemsAppended>().SelectMany(added => added.Items).OfType<UserMessageItem>().Count().ShouldBe(1);
        view.Batches.SelectMany(batch => batch.Deltas).OfType<FailureChanged>().Count().ShouldBe(retry ? 1 : 0);
    }

    [Fact]
    public async Task A_message_not_saved_leaves_a_thread_the_user_stopped_as_stopped_by_them()
    {
        // Feature 0047, DQ-261: All threads would list it under Needs you until Saffron was opened again.
        await StartAsync();
        Fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "fake_failure")));
        ThreadId thread = await Fixture.RunThreadAsync("One", ThreadState.Failed);
        await Threads.StopAsync(thread, Token);
        ThrowNext(HandedOver);

        (await Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.NotSaved);

        await AllThreadsRows.SaysWhoStoppedItAsync(Fixture, thread, byUser: true, Token);
    }

    [Fact]
    public async Task A_message_whose_write_ends_with_an_exception_fails_the_thread_with_retry()
    {
        // The message is shown at once, so the turn ends failed, as it does when the store itself refuses it.
        await StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        ThreadId thread = await Fixture.RunThreadAsync("One", ThreadState.Done);
        ThrowNext(OnItsWay);

        (await Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Failed);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.StorageFailed, true));
        await SlotIsFreeAsync();
        Fixture.Provider.Enqueue(FakeTurn.Reply("Hello again"));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await _world.StateAsync(thread, ThreadState.Done);
        await LoggedAsync();
    }

    /// <summary>Ends the engine, and the log names the type of what was thrown, which nothing else says.</summary>
    private async Task LoggedAsync()
    {
        await Fixture.CloseAsync();
        string.Concat(Directory.GetFiles(Fixture.LogDirectory).Select(File.ReadAllText)).ShouldContain("\"ExceptionType\":\"TimeoutException\"");
    }

    /// <summary>The answer is not taken: the thread asks as it did, and its slot is free for another.</summary>
    private async Task NotSavedAsync(ThreadId thread, string when, Func<Task<SendBlock>> answer, ThreadStateReason reason)
    {
        int steps = _world.StepsStarted(thread);
        ThrowNext(when);

        (await answer()).ShouldBe(SendBlock.NotSaved);

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        (view.Header!.State, view.Header.Reason).ShouldBe((ThreadState.NeedsYou, reason));
        (view.Gate is not null || view.Rounds is not null).ShouldBeTrue();
        _world.StepsStarted(thread).ShouldBe(steps);
        Decisions(thread).ShouldBe(["0"]);
        await SlotIsFreeAsync();
    }

    /// <summary>With one slot in all, another thread works at once.</summary>
    private async Task SlotIsFreeAsync()
    {
        ThreadId other = await _world.WorkingAsync("Another");
        _world.Stored(other).ShouldBe("working");
        await _world.EndAsync(other);
    }

    private List<string> Decisions(ThreadId thread) => Fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{thread.Value}' AND kind = 'decision'");

    /// <summary>The next write that moves a thread to working throws what no catch names.</summary>
    private void ThrowNext(string when) => ThrowNext(when, command => command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Working));

    private void ThrowNext(string when, Func<WriteCommand, bool> at) => _world.Store.HoldWrite = command =>
    {
        if (!at(command))
        {
            return null;
        }

        _world.Store.HoldWrite = null;
        return when == HandedOver ? throw new TimeoutException() : Task.FromException(new TimeoutException());
    };

    private async Task StartAsync()
    {
        await _world.StartAsync();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
    }

    private void Flow(string steps)
    {
        WorkflowFiles.Agent(_world.HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(_world.HomeRoot, "workflows", "flow.yml"), "name: Flow\n" + steps);
    }

    private async Task<ThreadId> StartFlowAsync(FakeTurn first, bool started = false)
    {
        if (!started)
        {
            await StartAsync();
        }

        Fixture.Provider.Enqueue(first);
        return await _world.StartAsync(new ScratchpadSource(), "Do it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow");
    }
}
