using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Infosec over the fix of issue #55, M-1: the user answers a command and presses Stop while the answer is being written, or the write
/// ends with an exception nobody named. The turn ends, the thread answers again, and a quit does not wait.
/// </summary>
public sealed class StopWhileAnsweringTests : IAsyncDisposable
{
    // Offers Always allow and Reading for the thread.
    private const string Plain = "ls -la";

    private const string Reading = "grep -rn Canaryneedle src | head -20";

    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;

    public StopWhileAnsweringTests() => _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Theory]
    [InlineData(ApprovalAnswer.AllowOnce)]
    [InlineData(ApprovalAnswer.AlwaysAllow)]
    [InlineData(ApprovalAnswer.AllowForThread)]
    public async Task A_stop_while_the_answer_is_being_written_ends_the_turn_and_the_answer_stands(ApprovalAnswer answer)
    {
        TaskCompletionSource waiting = Source();
        _fixture.Signals.TakenAnswerAwaited = waiting.SetResult;
        (ThreadId thread, ThreadView view, _) = await AskedAsync(Plain);
        await using (view)
        {
            (Task writing, TaskCompletionSource release) = HoldDecision();
            Task<AnswerResult> answered = Task.Run(() => Threads.AnswerAsync(thread, view.Approval!.RequestSeq, answer, note: null, Token), Token);
            await writing.WaitAsync(Patience.Limit, Token);
            Task stopped = Threads.PauseAsync(thread, Token);
            await waiting.Task.WaitAsync(Patience.Limit, Token);

            release.SetResult();

            (await answered.WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.Accepted);
            await stopped.WaitAsync(Patience.Limit, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
        }

        DecidedBy().ShouldBe(["user"]);
        await GoesOnAsync(thread);
    }

    [Theory]
    [InlineData(ApprovalAnswer.AllowOnce, true)]
    [InlineData(ApprovalAnswer.AllowOnce, false)]
    [InlineData(ApprovalAnswer.AlwaysAllow, false)]
    [InlineData(ApprovalAnswer.AllowForThread, false)]
    public async Task An_answer_whose_write_throws_what_no_catch_names_is_a_no_and_the_turn_can_be_stopped(ApprovalAnswer answer, bool handedOver)
    {
        (ThreadId thread, ThreadView view, Task<CommandReply>[] replies) = await AskedAsync(Plain);
        await using (view)
        {
            ThrowAtDecision(PermissionBy.User, handedOver);

            await Should.ThrowAsync<TimeoutException>(() => Threads.AnswerAsync(thread, view.Approval!.RequestSeq, answer, note: null, Token));

            NotRun(await replies[0].WaitAsync(Patience.Limit, Token));
            await Threads.PauseAsync(thread, Token).WaitAsync(Patience.Limit, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
        }

        DecidedBy().ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM permission_rule").ShouldBe(["0"]);
        await GoesOnAsync(thread);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_covered_command_whose_decision_throws_what_no_catch_names_is_not_run_and_the_turn_can_be_stopped(bool handedOver)
    {
        (ThreadId thread, ThreadView view, Task<CommandReply>[] replies) = await AskedAsync(Reading, "cat notes.txt | head");
        await using (view)
        {
            ThrowAtDecision(PermissionBy.ThreadAllowance, handedOver);

            (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowForThread, note: null, Token).WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.Accepted);

            CommandReply[] all = await Task.WhenAll(replies).WaitAsync(Patience.Limit, Token);
            NotRun(all.Where(reply => !reply.Allowed).ShouldHaveSingleItem());
            await Threads.PauseAsync(thread, Token).WaitAsync(Patience.Limit, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
        }

        DecidedBy().ShouldBe(["user"]);
        await GoesOnAsync(thread);
    }

    [Fact]
    public async Task A_covered_command_saved_after_the_turn_was_stopped_is_decided_stopped()
    {
        // The allowance passes it over while it is being saved; by the time it is saved the user has pressed Stop.
        await _fixture.StartAsync();
        FakeAsk first = FakeAsk.Command("c1", Reading);
        FakeAsk second = FakeAsk.Command("c2", "cat notes.txt | head");
        TaskCompletionSource askSecond = Source();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(first)).Emit(Started(second)).Host(async (host, turn) =>
        {
            Task running = host.RunCommandAsync(first.Request, timeout: null, turn).AsTask();
            await askSecond.Task.WaitAsync(turn);
            await host.RunCommandAsync(second.Request, timeout: null, turn);
            await running;
        }).Wait(new TurnGate()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (Task writing, TaskCompletionSource release) = Hold(command => Has(command, EventKinds.Request));
        askSecond.SetResult();
        await writing.WaitAsync(Patience.Limit, Token);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowForThread, note: null, Token).WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.Accepted);

        // The call stops the turn before it first waits, so the turn is stopped once it returns its task.
        Task stopped = Threads.PauseAsync(thread, Token);
        release.SetResult();
        await stopped.WaitAsync(Patience.Limit, Token);

        DecidedBy().ShouldBe(["user", "stopped"]);
    }

    /// <summary>A turn that runs <paramref name="commands"/> at once through Saffron's run tool, all of them waiting for the user.</summary>
    private async Task<(ThreadId Thread, ThreadView View, Task<CommandReply>[] Replies)> AskedAsync(params string[] commands)
    {
        await _fixture.StartAsync();
        FakeAsk[] asks = [.. commands.Select((command, index) => FakeAsk.Command("c" + index, command))];
        TaskCompletionSource<CommandReply>[] replies = [.. asks.Select(_ => new TaskCompletionSource<CommandReply>(TaskCreationOptions.RunContinuationsAsynchronously))];
        FakeTurn turn = new FakeTurn().Session();
        foreach (FakeAsk ask in asks)
        {
            turn.Emit(Started(ask));
        }

        _fixture.Provider.Enqueue(turn.Host((host, token) => Task.WhenAll(asks.Select(async (ask, index) =>
            replies[index].TrySetResult(await host.RunCommandAsync(ask.Request, timeout: null, token))))).Wait(new TurnGate()));

        // A notification is settled only once its request is saved and waits.
        TaskCompletionSource saved = Source();
        int settled = 0;
        _fixture.Signals.NotificationSettled = () =>
        {
            if (Interlocked.Increment(ref settled) == asks.Length)
            {
                saved.SetResult();
            }
        };
        ThreadId thread = await _fixture.StartThreadAsync();
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is ApprovalCard card && card.MoreWaiting == asks.Length - 1);
        await saved.Task.WaitAsync(Patience.Limit, Token);
        return (thread, view, [.. replies.Select(reply => reply.Task)]);
    }

    /// <summary>The thread takes a message and runs it to its end, and the engine closes.</summary>
    private async Task GoesOnAsync(ThreadId thread)
    {
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello again"));
        (await Threads.SendAsync(thread, "Again", Token).WaitAsync(Patience.Limit, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);
        }

        await _fixture.CloseAsync();
    }

    private static void NotRun(CommandReply reply) => (reply.Allowed, reply.Text).ShouldBe((false, PermissionMessages.NotRecorded));

    private List<string> DecidedBy() => _fixture.Column("SELECT json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision' ORDER BY seq");

    private (Task Reached, TaskCompletionSource Release) HoldDecision() => Hold(command => Has(command, EventKinds.Decision));

    private (Task Reached, TaskCompletionSource Release) Hold(Func<WriteCommand, bool> at)
    {
        TaskCompletionSource reached = Source();
        TaskCompletionSource release = Source();
        _store!.HoldWrite = command =>
        {
            if (!at(command))
            {
                return null;
            }

            _store.HoldWrite = null;
            reached.SetResult();
            return release.Task;
        };
        return (reached.Task, release);
    }

    private void ThrowAtDecision(string by, bool handedOver) => _store!.HoldWrite = command =>
    {
        if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision && op.Event.PayloadJson.Contains('"' + by + '"', StringComparison.Ordinal)))
        {
            return null;
        }

        _store.HoldWrite = null;
        return handedOver ? throw new TimeoutException() : Task.FromException(new TimeoutException());
    };

    private static bool Has(WriteCommand command, string kind) => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == kind);

    private static TaskCompletionSource Source() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static ToolCallStarted Started(FakeAsk ask) =>
        new(ask.Request.CallId, ask.Request.Tool, ask.Request.Effect, ask.Request.Target, ask.Request.InputJson, ask.Request.Verdict);
}
