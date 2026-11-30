using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Pause, delete and quit while text is arriving, against a provider that takes time to stop as the real
/// adapter does (it interrupts its process and waits for it). Each must return only when the provider has
/// finished stopping, and a stop is never recorded as a failure (AC-12; decision A-11).
/// </summary>
public sealed class StoppingMidStreamTests : IAsyncDisposable
{
    private static readonly TimeSpan StopTakes = TimeSpan.FromMilliseconds(400);

    private readonly EngineFixture _fixture = new();
    private readonly TurnGate _afterText = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Pause_just_after_text_arrived_waits_for_the_provider_to_stop_and_records_a_pause()
    {
        ThreadId thread = await StreamingThreadAsync();

        await _fixture.Engine.Threads.PauseAsync(thread, TestContext.Current.CancellationToken);

        _fixture.Provider.RunningTurns.ShouldBe(0);
        _fixture.Column("SELECT state || '/' || state_reason FROM thread").ShouldBe(["stopped/paused"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind IN ('message', 'step_finished') AND seq > 3 ORDER BY seq").ShouldBe(
        [
            """{"role":"agent","text":"Some text, and then","interrupted":true}""",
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

        await _fixture.Engine.Threads.DeleteAsync(thread, TestContext.Current.CancellationToken);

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

        await _fixture.Engine.StopAsync(TestContext.Current.CancellationToken);

        _fixture.Provider.RunningTurns.ShouldBe(0);
        _fixture.Column("SELECT state || '/' || state_reason FROM thread").ShouldBe(["stopped/paused"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
    }

    /// <summary>A thread whose turn has just received text (so a checkpoint is owed) and is waiting for more.</summary>
    private async Task<ThreadId> StreamingThreadAsync()
    {
        await _fixture.StartAsync();
        _fixture.Provider.StopDelay = StopTakes;
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Some text, and then")).Wait(_afterText).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await _afterText.Reached;
        return thread;
    }
}
