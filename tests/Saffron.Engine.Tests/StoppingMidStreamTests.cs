using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Pause, delete and quit while text is arriving, against a provider that takes time to stop as the real
/// adapter does (it interrupts its process and waits for it). Each must return only when the provider has
/// finished stopping, and a stop is never recorded as a failure (AC-12; decision A-11). The provider's stop is held
/// until the test releases it (feature 0014): each call is seen not to have returned while the stop waits.
/// </summary>
public sealed class StoppingMidStreamTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();
    private readonly TurnGate _afterText = new();
    private readonly TaskCompletionSource _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _turnEndAwaited = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public StoppingMidStreamTests() => _fixture.Signals.TurnEndAwaited = () => _turnEndAwaited.TrySetResult();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Pause_just_after_text_arrived_waits_for_the_provider_to_stop_and_records_a_pause()
    {
        ThreadId thread = await StreamingThreadAsync();

        await WhileTheProviderStopsAsync(_fixture.Engine.Threads.PauseAsync(thread, Token));

        _fixture.Provider.RunningTurns.ShouldBe(0);
        _fixture.Column("SELECT state || '/' || state_reason FROM thread").ShouldBe(["stopped/paused"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind IN ('message', 'step_finished') AND seq > 3 ORDER BY seq").ShouldBe(
        [
            """{"role":"agent","text":"Some text, and then","interrupted":true,"model":"fake-default"}""",
            """{"outcome":"interrupted"}""",
        ]);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Items.OfType<RunErrorItem>().ShouldBeEmpty();
        view.Header!.State.ShouldBe(ThreadState.Stopped);
    }

    [Fact]
    public async Task Delete_just_after_text_arrived_waits_for_the_provider_to_stop_before_it_removes_anything()
    {
        ThreadId thread = await StreamingThreadAsync();
        string state = _fixture.Paths.ProviderStateDirectory("fake", thread.Value);

        await WhileTheProviderStopsAsync(_fixture.Engine.Threads.DeleteAsync(thread, Token));

        // The fake records how many turns were still stopping when it was asked to delete the thread's files.
        _fixture.Provider.TurnsRunningAtDeletion.ShouldBe([0]);
        _fixture.Provider.RunningTurns.ShouldBe(0);
        Directory.Exists(state).ShouldBeFalse();
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task Quitting_just_after_text_arrived_waits_for_the_provider_to_stop_and_records_a_pause()
    {
        await StreamingThreadAsync();

        // Started off the test's thread: an engine that went on to close its store under a running turn could block in the
        // call itself, before it hands back a task, where no bound of the test's could end the wait.
        await WhileTheProviderStopsAsync(Task.Run(() => _fixture.Engine.StopAsync(Token), Token));

        _fixture.Provider.RunningTurns.ShouldBe(0);
        _fixture.Column("SELECT state || '/' || state_reason FROM thread").ShouldBe(["stopped/paused"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
    }

    /// <summary>
    /// AC-18 (feature 0002): Pause while a tool call is open waits for the provider to stop, then closes the call
    /// as interrupted in the same transaction as the stop.
    /// </summary>
    [Fact]
    public async Task Pause_during_an_open_tool_call_closes_it_as_interrupted()
    {
        await _fixture.StartAsync();
        _fixture.Provider.StopHold = _stop.Task;
        TurnGate inCall = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(ToolEventTests.Write("c1")).Wait(inCall).Emit(ToolEventTests.Done("c1")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await inCall.Reached.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        await view.WaitForAsync(seen => seen.ToolCalls.Count == 1);

        await WhileTheProviderStopsAsync(_fixture.Engine.Threads.PauseAsync(thread, Token));

        _fixture.Provider.RunningTurns.ShouldBe(0);
        _fixture.Column("SELECT state || '/' || state_reason FROM thread").ShouldBe(["stopped/paused"]);
        _fixture.Column("SELECT kind FROM event WHERE seq > (SELECT seq FROM event WHERE kind = 'tool_call') ORDER BY seq").ShouldBe(["tool_result", "step_finished", "state_changed"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') || '/' || ref_seq FROM event WHERE kind = 'tool_result'")
            .ShouldBe([$"interrupted/{view.ToolCalls[0].Seq}"]);
        await view.WaitForStateAsync(ThreadState.Stopped);
        view.ToolCalls.ShouldHaveSingleItem().Status.ShouldBe(ToolCallStatus.Interrupted);
        view.Failure.ShouldBeNull();
    }

    /// <summary>
    /// The second review (and infosec N3): a call that ran outside the policy while the provider was stopping is not a
    /// plain stop. The provider ends with <see cref="TurnBreachedException"/>; the thread fails with policy_breach,
    /// not retryable, the card says so, and the session is forgotten so nothing resumes its transcript.
    /// </summary>
    [Fact]
    public async Task A_breach_seen_while_the_provider_stopped_fails_the_thread_and_forgets_its_session()
    {
        await _fixture.StartAsync();
        _fixture.Provider.StopHold = _stop.Task;
        _fixture.Provider.StopException = new TurnBreachedException("policy_breach");
        TurnGate inCall = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(ToolEventTests.Write("c1")).Wait(inCall).Emit(ToolEventTests.Done("c1")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await inCall.Reached.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        await view.WaitForAsync(seen => seen.ToolCalls.Count == 1);

        await WhileTheProviderStopsAsync(_fixture.Engine.Threads.PauseAsync(thread, Token));

        _fixture.Provider.RunningTurns.ShouldBe(0);
        _fixture.Column("SELECT state FROM thread").ShouldBe(["failed"]);
        _fixture.Column("SELECT provider_session FROM thread").ShouldBe(["<null>"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.kind') || '/' || json_extract(payload_json, '$.code') || '/' || json_extract(payload_json, '$.retryable') FROM event WHERE kind = 'error'")
            .ShouldBe(["runtime_incompatible/policy_breach/0"]);
        await view.WaitForStateAsync(ThreadState.Failed);
        view.Failure.ShouldNotBeNull().Kind.ShouldBe(RunErrorKind.RuntimeIncompatible);
        view.Failure!.CanRetry.ShouldBeFalse();
    }

    /// <summary>
    /// The call has asked the provider to stop and the provider waits in its stop: the call must not have returned. Then
    /// the stop is let go and the call is seen to its end.
    /// </summary>
    private async Task WhileTheProviderStopsAsync(Task ending)
    {
        try
        {
            // The engine either waits for the turn's end, which the stop holds, or goes ahead without it: both are definite.
            await _fixture.Provider.StopReached.Task.WaitAsync(Patience.Limit, Token);
            await Task.WhenAny(_turnEndAwaited.Task, ending).WaitAsync(Patience.Limit, Token);
            ending.IsCompleted.ShouldBeFalse("the call returned while the provider was still stopping");
            _turnEndAwaited.Task.IsCompleted.ShouldBeTrue();
        }
        finally
        {
            _stop.TrySetResult();
        }

        await ending.WaitAsync(Patience.Limit, Token);
    }

    /// <summary>A thread whose turn has just received text (so a checkpoint is owed) and is waiting for more.</summary>
    private async Task<ThreadId> StreamingThreadAsync()
    {
        await _fixture.StartAsync();
        _fixture.Provider.StopHold = _stop.Task;
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Some text, and then")).Wait(_afterText).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await _afterText.Reached;
        return thread;
    }
}
