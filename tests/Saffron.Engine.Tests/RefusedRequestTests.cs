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

/// <summary>Issue #55: a request to approve a command that the store refuses to save waits for nobody, and no answer to it is taken.</summary>
public sealed class RefusedRequestTests : IAsyncDisposable
{
    private const string Npm = "npm install --save-dev msw";
    private const string Tail = "Saffron couldn't save this request, so it didn't run.";

    private readonly EngineFixture _fixture;
    private readonly TaskCompletionSource _refused = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _askSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private InterceptingStore? _store;

    public RefusedRequestTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_only_request_refused_leaves_no_card_and_the_thread_works_on_and_an_answer_to_it_stores_no_rule()
    {
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        TurnGate gate = new();
        TurnGate asked = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(ask)).Wait(asked).Host((host, token) => RefusedAsync(host, ask, token)).Wait(gate));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        asked.Release();
        await view.WaitForAsync(seen => seen.Approval is not null);
        long requestSeq = await writing.WaitAsync(Patience.Limit, Token);

        Refuse(release);
        await _refused.Task.WaitAsync(Patience.Limit, Token);

        await view.WaitForAsync(seen => seen.Approval is null && seen.Header?.State == ThreadState.Working);
        view.Composer!.Block.ShouldBe(SendBlock.ThreadBusy);
        ToolCallItem row = view.ToolCalls.ShouldHaveSingleItem();
        (row.Status, row.Tail).ShouldBe((ToolCallStatus.Denied, Tail));
        (await Threads.AnswerAsync(thread, requestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.NotPending);
        NothingStoredFor(thread);
        _fixture.Notifier.Showing.ShouldBeEmpty();
        _fixture.Column("SELECT state FROM thread").ShouldBe(["working"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'state_changed'").ShouldBe(["1"]);
    }

    [Fact]
    public async Task An_answer_given_while_the_request_is_being_saved_is_not_taken_when_the_store_refuses_it()
    {
        // The card is up as soon as the write is handed over, so the user can be quicker than the store.
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        TurnGate asked = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(ask)).Wait(asked).Host((host, token) => RefusedAsync(host, ask, token)).Wait(new TurnGate()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        asked.Release();
        await view.WaitForAsync(seen => seen.Approval is not null);
        await writing.WaitAsync(Patience.Limit, Token);

        Task<AnswerResult> answered = Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token);
        Refuse(release);

        (await answered.WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.NotPending);
        await _refused.Task.WaitAsync(Patience.Limit, Token);
        NothingStoredFor(thread);
        await view.WaitForAsync(seen => seen.Approval is null && seen.Header?.State == ThreadState.Working);
    }

    [Fact]
    public async Task An_answer_given_while_the_request_is_being_saved_is_taken_once_it_is()
    {
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        TurnGate asked = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(ask)).Wait(asked).Ask(ask).Wait(new TurnGate()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        asked.Release();
        await view.WaitForAsync(seen => seen.Approval is not null);
        await writing.WaitAsync(Patience.Limit, Token);

        Task<AnswerResult> answered = Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        release.SetResult();

        (await answered.WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.Accepted);
        (await ask.Decided.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<PermissionAllowed>();
        _fixture.Column("SELECT kind FROM event WHERE kind IN ('request', 'decision') ORDER BY seq").ShouldBe(["request", "decision"]);
    }

    [Fact]
    public async Task A_second_request_refused_leaves_the_first_ones_card_which_is_answered_as_before()
    {
        await _fixture.StartAsync();
        FakeAsk first = FakeAsk.Command("c1", "ls");
        FakeAsk second = FakeAsk.Command("c2", Npm);
        ThreadId thread = await StartTwoAsync(first, second);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await _fixture.Notifier.SentAsync(1, Token);
        long firstSeq = view.Approval!.RequestSeq;
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        _askSecond.SetResult();
        long secondSeq = await writing.WaitAsync(Patience.Limit, Token);
        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 1 });

        Refuse(release);
        await _refused.Task.WaitAsync(Patience.Limit, Token);

        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 0 });
        view.Approval!.RequestSeq.ShouldBe(firstSeq);
        (view.Header!.State, view.Header.Reason).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.Approval));
        view.ToolCalls.Select(call => call.Status).ShouldBe([ToolCallStatus.WaitingForYou, ToolCallStatus.Denied]);
        _fixture.Notifier.Showing.ShouldHaveSingleItem();
        (await Threads.AnswerAsync(thread, secondSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.NotPending);
        NothingStoredFor(thread);

        (await Threads.AnswerAsync(thread, firstSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForAsync(seen => seen.Approval is null && seen.Header?.State == ThreadState.Working);
        _fixture.Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_second_request_refused_once_the_first_is_answered_puts_the_thread_back_to_working_in_the_store_too()
    {
        await _fixture.StartAsync();
        ThreadId thread = await StartTwoAsync(FakeAsk.Command("c1", "ls"), FakeAsk.Command("c2", Npm));
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        _askSecond.SetResult();
        await writing.WaitAsync(Patience.Limit, Token);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        _fixture.Column("SELECT state FROM thread").ShouldBe(["needs_you"]);

        Refuse(release);
        await _refused.Task.WaitAsync(Patience.Limit, Token);

        await view.WaitForAsync(seen => seen.Approval is null && seen.Header?.State == ThreadState.Working);
        _fixture.Column("SELECT state FROM thread").ShouldBe(["working"]);
    }

    [Fact]
    public async Task A_request_refused_after_its_turn_ended_at_a_gate_leaves_the_gate_asking()
    {
        string home = Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(home, "architect", "  summary: { type: text }\n", tools: "[Read, Bash]");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "flow.yml"), "name: Flow\nsteps:\n  - agent: architect\n  - id: ok\n    gate:\n      show: [architect.summary]\n");
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        Task asking = Task.CompletedTask;
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (host, _) =>
        {
            asking = RefusedAsync(host, ask, CancellationToken.None);
            await writing;
        }).Emit(new OutputReturned("""{"summary":"Planned."}""")).Emit(new TurnCompleted()));
        ThreadId thread = (await Threads.StartAsync(new ScratchpadSource(), "Plan it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);

        Refuse(release);
        await asking.WaitAsync(Patience.Limit, Token);

        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        (after.Header!.State, after.Header.Reason).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.Gate));
        after.Gate.ShouldNotBeNull();
    }

    private static ToolCallStarted Started(FakeAsk ask) =>
        new(ask.Request.CallId, ask.Request.Tool, ask.Request.Effect, ask.Request.Target, ask.Request.InputJson, ask.Request.Verdict);

    /// <summary>Asks, and expects the refused write's exception and no decision: the runtime is given an error, so nothing runs.</summary>
    private async Task RefusedAsync(ITurnHost host, FakeAsk ask, CancellationToken cancellationToken)
    {
        try
        {
            await host.RequestPermissionAsync(ask.Request, cancellationToken);
            _refused.TrySetException(new InvalidOperationException("The request was decided."));
        }
        catch (StoreWriteException)
        {
            _refused.TrySetResult();
        }
    }

    /// <summary>A turn that asks for the first, then, once <see cref="_askSecond"/> is set, for the second, whose write the test refuses.</summary>
    private async Task<ThreadId> StartTwoAsync(FakeAsk first, FakeAsk second)
    {
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(first)).Emit(Started(second)).Host(async (host, cancellationToken) =>
        {
            Task waiting = host.RequestPermissionAsync(first.Request, cancellationToken).AsTask();
            await _askSecond.Task.WaitAsync(cancellationToken);
            await RefusedAsync(host, second, cancellationToken);
            await waiting;
        }).Wait(new TurnGate()));
        return await _fixture.StartThreadAsync();
    }

    /// <summary>Holds the next write of a request: its seq once the engine hands it over, and what refuses it or lets it go.</summary>
    private (Task<long> Writing, TaskCompletionSource Release) HoldRequest()
    {
        TaskCompletionSource<long> writing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store!.HoldWrite = command =>
        {
            if (command.Ops.OfType<AppendEvent>().FirstOrDefault(op => op.Event.Kind == EventKinds.Request) is not AppendEvent request)
            {
                return null;
            }

            _store.HoldWrite = null;
            writing.SetResult(request.Event.Seq);
            return release.Task;
        };
        return (writing.Task, release);
    }

    private static void Refuse(TaskCompletionSource release) => release.SetException(new StoreWriteException("The test refused this write."));

    private void NothingStoredFor(ThreadId thread)
    {
        _fixture.Column($"SELECT count(*) FROM permission_rule WHERE thread_id = '{thread.Value}'").ShouldBe(["0"]);
        _fixture.Column($"SELECT count(*) FROM event WHERE thread_id = '{thread.Value}' AND kind = 'decision'").ShouldBe(["0"]);
    }
}
