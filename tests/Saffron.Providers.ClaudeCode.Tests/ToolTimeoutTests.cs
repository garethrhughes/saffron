using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The idle timer while a tool runs (feature 0002, section 5.1, D-9; AC-15) and stopping with a call open
/// (AC-18, adapter part), on a clock moved by hand.
/// </summary>
public sealed class ToolTimeoutTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();
    private readonly CancellationTokenSource _stop = new();

    public void Dispose()
    {
        _fixture.Dispose();
        _stop.Dispose();
    }

    /// <summary>The recorded tools turn up to the end of its first message: the Write has been asked for and not answered.</summary>
    private static string[] UpToTheFirstCall
    {
        get
        {
            string[] lines = Recorded.Lines("tools");
            return lines[..(Array.FindIndex(lines, line => line.Contains("\"message_stop\"", StringComparison.Ordinal)) + 1)];
        }
    }

    private static string FirstResult => Recorded.Lines("tools").First(line => line.StartsWith("{\"type\":\"user\"", StringComparison.Ordinal));

    [Fact]
    public async Task With_a_call_open_silence_past_the_idle_time_does_not_end_the_turn_and_the_ceiling_does()
    {
        FakeChildProcess process = _fixture.EnqueueBridged(UpToTheFirstCall);
        process.ExitsWhenInputCloses = false;
        long openedAt = _fixture.Time.GetTimestamp();
        await using IAsyncEnumerator<ProviderEvent> events = Start();
        await UntilAsync(events, typeof(MessageCompleted));
        Task<bool> next = events.MoveNextAsync().AsTask();
        long ceilingAt = openedAt + Ticks(TurnTimeouts.Default.ToolCeiling);

        _fixture.Time.Advance(TurnTimeouts.Default.Idle * 3);
        await ShouldStillWaitForAsync(next, ceilingAt);
        _fixture.Time.Advance(TurnTimeouts.Default.ToolCeiling - (TurnTimeouts.Default.Idle * 3) - TimeSpan.FromMilliseconds(1));
        await ShouldStillWaitForAsync(next, ceilingAt);
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));

        (await next.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBeTrue();
        events.Current.ShouldBe(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "tool_timeout"));
        (await events.MoveNextAsync()).ShouldBeFalse();
        process.WasKilled.ShouldBeTrue();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("4016 Warning Tool ceiling reached with 1 calls open", StringComparison.Ordinal));
    }

    [Fact]
    public async Task When_the_last_call_closes_the_idle_time_runs_again_from_its_result()
    {
        FakeChildProcess process = _fixture.EnqueueBridged(UpToTheFirstCall);
        process.ExitsWhenInputCloses = false;
        await using IAsyncEnumerator<ProviderEvent> events = Start();
        await UntilAsync(events, typeof(MessageCompleted));
        Task<bool> next = events.MoveNextAsync().AsTask();
        _fixture.Time.Advance(TurnTimeouts.Default.Idle * 2);
        long resultAt = _fixture.Time.GetTimestamp();

        process.Emit(FirstResult);
        (await next.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBeTrue();
        events.Current.ShouldBeOfType<ToolResult>().Outcome.ShouldBe(ToolOutcome.Succeeded);
        next = events.MoveNextAsync().AsTask();
        _fixture.Time.Advance(TurnTimeouts.Default.Idle - TimeSpan.FromMilliseconds(1));
        await ShouldStillWaitForAsync(next, resultAt + Ticks(TurnTimeouts.Default.Idle));
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));

        (await next.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBeTrue();
        events.Current.ShouldBe(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "idle_timeout"));
    }

    [Fact]
    public async Task The_ceiling_is_measured_from_the_oldest_open_call()
    {
        string[] lines = UpToTheFirstCall;
        string secondCall = Recorded.Lines("tools").Where(line => line.StartsWith("{\"type\":\"assistant\"", StringComparison.Ordinal) && line.Contains("\"tool_use\"", StringComparison.Ordinal)).ElementAt(1)
            .Replace("toolu_fixture", "toolu_second", StringComparison.Ordinal);
        FakeChildProcess process = _fixture.EnqueueBridged(lines);
        process.ExitsWhenInputCloses = false;
        long firstOpenedAt = _fixture.Time.GetTimestamp();
        await using IAsyncEnumerator<ProviderEvent> events = Start();
        await UntilAsync(events, typeof(MessageCompleted));
        Task<bool> next = events.MoveNextAsync().AsTask();
        _fixture.Time.Advance(TimeSpan.FromMinutes(20));
        process.Emit(secondCall);
        (await next.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBeTrue();
        events.Current.ShouldBeOfType<ToolCallStarted>().CallId.ShouldBe("toolu_second");
        next = events.MoveNextAsync().AsTask();

        _fixture.Time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromMilliseconds(1));
        await ShouldStillWaitForAsync(next, firstOpenedAt + Ticks(TurnTimeouts.Default.ToolCeiling));
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));

        (await next.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).ShouldBeTrue();
        events.Current.ShouldBe(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "tool_timeout"));
        _fixture.Log.Lines.ShouldContain(line => line.Contains("Tool ceiling reached with 2 calls open", StringComparison.Ordinal));
    }

    /// <summary>
    /// V-11's recording: the CLI answers an interrupt during a Grep with an error result for the call. On a stop
    /// the adapter passes on no result for an open call: Core closes it as interrupted.
    /// </summary>
    [Fact]
    public async Task Stopping_with_a_call_open_passes_on_no_result_for_it()
    {
        string[] recorded = Recorded.Lines("tool-interrupted");
        int answer = Array.FindIndex(recorded, line => line.StartsWith("{\"type\":\"rate_limit_event\"", StringComparison.Ordinal));
        FakeChildProcess process = _fixture.EnqueueBridged(recorded[..answer]);
        process.AnswerToInterrupt = recorded[answer..];
        List<ProviderEvent> seen = [];
        Task turn = Task.Run(async () =>
        {
            await foreach (ProviderEvent providerEvent in _fixture.Provider.StreamAsync(_fixture.ToolRequest(), _fixture.Host, _stop.Token))
            {
                seen.Add(providerEvent);
                if (providerEvent is ToolCallStarted)
                {
                    await _stop.CancelAsync();
                }
            }
        }, TestContext.Current.CancellationToken);

        await Should.ThrowAsync<OperationCanceledException>(() => turn.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));

        seen.OfType<ToolCallStarted>().ShouldHaveSingleItem().Name.ShouldBe("Grep");
        seen.OfType<ToolResult>().ShouldBeEmpty();
        process.Input[1].ShouldContain("\"interrupt\"");
        process.WasKilled.ShouldBeFalse();
    }

    private IAsyncEnumerator<ProviderEvent> Start() =>
        _fixture.Provider.StreamAsync(_fixture.ToolRequest(), _fixture.Host, TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);

    private long Ticks(TimeSpan span) => Core.Timing.Deadline.Ticks(_fixture.Time, span);

    /// <summary>
    /// Issue #19: the turn still waits, and for <paramref name="deadline"/>: a timer is armed for that moment and the stream
    /// has not moved on. Whichever comes first is a definite signal; a turn that ended early wins and fails the test.
    /// </summary>
    private async Task ShouldStillWaitForAsync(Task<bool> next, long deadline)
    {
        Task armed = _fixture.Time.ArmedAtAsync(deadline, TestContext.Current.CancellationToken);
        Task first = await Task.WhenAny(next, armed).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        (first == armed).ShouldBeTrue("the turn moved on before its deadline");
        next.IsCompleted.ShouldBeFalse();
    }

    private static async Task UntilAsync(IAsyncEnumerator<ProviderEvent> events, Type until)
    {
        while (await events.MoveNextAsync())
        {
            if (events.Current.GetType() == until)
            {
                return;
            }
        }

        throw new InvalidOperationException("The stream ended before " + until.Name);
    }
}
