using System.Globalization;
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
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(ask)).Wait(asked).Host((host, token) => RefusedAsync(host, ask, token)).Wait(gate)
            .Emit(new ToolResult("c1", ToolOutcome.Denied, "The runtime's own words", OmittedBlocks: 0)).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        await using IAsyncEnumerator<WorkspaceDeltaBatch> rows = _fixture.Engine.Workspace.ObserveAsync(Token).GetAsyncEnumerator(Token);
        (await rows.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        asked.Release();
        await view.WaitForAsync(seen => seen.Approval is not null);
        await RowAsync(rows, ThreadState.NeedsYou);
        long requestSeq = await writing.WaitAsync(Patience.Limit, Token);

        Refuse(release);
        await _refused.Task.WaitAsync(Patience.Limit, Token);

        await view.WaitForAsync(seen => seen.Approval is null && seen.Header?.State == ThreadState.Working);
        await RowAsync(rows, ThreadState.Working);
        view.Composer!.Block.ShouldBe(SendBlock.ThreadBusy);
        ToolCallItem row = view.ToolCalls.ShouldHaveSingleItem();
        (row.Status, row.Tail, row.Why).ShouldBe((ToolCallStatus.Denied, Tail, new WhyLines(Tail, "Ask the agent to try again.")));
        (await Threads.AnswerAsync(thread, requestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.NotPending);
        NothingStoredFor(thread);
        _fixture.Notifier.Showing.ShouldBeEmpty();
        _fixture.Column("SELECT state FROM thread").ShouldBe(["working"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'state_changed'").ShouldBe(["1"]);

        // The runtime says the call was denied: the row and the log keep why.
        gate.Release();
        await view.WaitForStateAsync(ThreadState.Done);
        (view.ToolCalls.ShouldHaveSingleItem().Tail, view.ToolCalls[0].Why).ShouldBe((Tail, new WhyLines(Tail, "Ask the agent to try again.")));
        _fixture.Column("SELECT json_extract(payload_json, '$.tail') FROM event WHERE kind = 'tool_result'").ShouldBe([Tail]);
    }

    [Fact]
    public async Task An_answer_to_a_request_the_store_throws_at_as_it_is_given_it_is_not_taken_and_the_thread_works_on()
    {
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        TurnGate asked = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(ask)).Wait(asked).Host((host, token) => RefusedAsync(host, ask, token)).Wait(new TurnGate()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        Task<AnswerResult>? answered = null;
        _store!.HoldWrite = command =>
        {
            if (command.Ops.OfType<AppendEvent>().FirstOrDefault(op => op.Event.Kind == EventKinds.Request) is not AppendEvent request)
            {
                return null;
            }

            _store.HoldWrite = null;
            answered = Threads.AnswerAsync(thread, request.Event.Seq, ApprovalAnswer.AlwaysAllow, note: null, Token);
            throw new TimeoutException();
        };

        asked.Release();
        await _refused.Task.WaitAsync(Patience.Limit, Token);

        (await answered.ShouldNotBeNull().WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.NotPending);
        await view.WaitForAsync(seen => seen.Approval is null && seen.Header?.State == ThreadState.Working && seen.ToolCalls.Any(call => call.Status == ToolCallStatus.Denied));
        NothingStoredFor(thread);

        // The call is still open: whoever opens the thread now sees why it did not run too.
        await using ThreadView later = _fixture.Observe(thread);
        await later.WaitForAsync(seen => seen.Header is not null);
        ToolCallItem row = later.ToolCalls.ShouldHaveSingleItem();
        (row.Status, row.Tail).ShouldBe((ToolCallStatus.Denied, Tail));
        row.ShouldBe(view.ToolCalls.Single());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_allowance_given_while_a_request_it_covers_is_being_saved_decides_it_only_once_it_is_saved(bool saved)
    {
        await _fixture.StartAsync();
        FakeAsk first = FakeAsk.Command("c1", "cat notes.txt | head");
        FakeAsk second = FakeAsk.Command("c2", "cat other.txt | head");
        TaskCompletionSource<CommandReply> replied = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Through Saffron's run tool: the only calls an allowance is offered for.
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(first)).Emit(Started(second)).Host(async (host, cancellationToken) =>
        {
            Task waiting = host.RunCommandAsync(first.Request, timeout: null, cancellationToken).AsTask();
            await _askSecond.Task.WaitAsync(cancellationToken);
            try
            {
                replied.SetResult(await host.RunCommandAsync(second.Request, timeout: null, cancellationToken));
            }
            catch (StoreWriteException)
            {
                _refused.SetResult();
            }

            await waiting;
        }).Wait(new TurnGate()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        long firstSeq = view.Approval!.RequestSeq;
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        _askSecond.SetResult();
        long secondSeq = await writing.WaitAsync(Patience.Limit, Token);

        (await Threads.AnswerAsync(thread, firstSeq, ApprovalAnswer.AllowForThread, note: null, Token).WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.Accepted);
        DecidedRequests().ShouldBe([firstSeq.ToString(CultureInfo.InvariantCulture)]);

        if (saved)
        {
            release.SetResult();
            (await replied.Task.WaitAsync(Patience.Limit, Token)).Allowed.ShouldBeTrue();
        }
        else
        {
            Refuse(release);
            await _refused.Task.WaitAsync(Patience.Limit, Token);
        }

        await view.WaitForAsync(seen => seen.Approval is null && seen.Header?.State == ThreadState.Working);
        long[] expected = saved ? [firstSeq, secondSeq] : [firstSeq];
        DecidedRequests().ShouldBe(expected.Select(seq => seq.ToString(CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_request_still_being_saved_as_its_turn_ends_is_decided_stopped_only_once_it_is_saved(bool saved)
    {
        await _fixture.StartAsync();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        TaskCompletionSource<PermissionDecision> decided = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TurnGate end = new();
        (Task<long> writing, TaskCompletionSource release) = HoldRequest();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Started(ask)).Host(async (host, turn) =>
        {
            _ = saved ? DecidedAsync(host, ask, decided, CancellationToken.None) : RefusedAsync(host, ask, CancellationToken.None);
            await writing.WaitAsync(turn);
        }).Wait(end).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        Task<AnswerResult> answered = Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token);
        end.Release();

        // Its answer is refused at the end, not when the store has said.
        (await answered.WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.NotPending);
        await view.WaitForStateAsync(ThreadState.Done);
        if (saved)
        {
            release.SetResult();
            (await decided.Task.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<PermissionDenied>();
        }
        else
        {
            Refuse(release);
            await _refused.Task.WaitAsync(Patience.Limit, Token);
        }

        string[] by = saved ? ["stopped"] : [];
        _fixture.Column("SELECT json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision'").ShouldBe(by);
        _fixture.Column("SELECT count(*) FROM permission_rule").ShouldBe(["0"]);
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
        catch (Exception refused) when (refused is StoreWriteException or TimeoutException)
        {
            _refused.TrySetResult();
        }
    }

    private static async Task DecidedAsync(ITurnHost host, FakeAsk ask, TaskCompletionSource<PermissionDecision> decided, CancellationToken cancellationToken) =>
        decided.SetResult(await host.RequestPermissionAsync(ask.Request, cancellationToken));

    /// <summary>The next change that says the thread is at <paramref name="state"/> in the side panel.</summary>
    private static async Task RowAsync(IAsyncEnumerator<WorkspaceDeltaBatch> rows, ThreadState state)
    {
        do
        {
            (await rows.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        }
        while (!rows.Current.Deltas.OfType<ThreadRowChanged>().Any(change => change.Row.State == state));
    }

    /// <summary>The requests the log holds a decision for, in order.</summary>
    private List<string> DecidedRequests() => _fixture.Column("SELECT json_extract(payload_json, '$.request_seq') FROM event WHERE kind = 'decision' ORDER BY seq");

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
