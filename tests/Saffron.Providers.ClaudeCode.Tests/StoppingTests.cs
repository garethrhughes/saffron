using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>Pause, delete and quit all cancel the turn; this is what the adapter then does (feature brief 0001, section 4.5; AC-12).</summary>
public sealed class StoppingTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();
    private readonly CancellationTokenSource _stop = new();

    public void Dispose()
    {
        _fixture.Dispose();
        _stop.Dispose();
    }

    [Fact]
    public async Task A_cli_that_answers_the_interrupt_is_left_to_exit_by_itself()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue([Recorded.Init(), .. Recorded.Lines("completed")[..5]]);
        process.AnswerToInterrupt = Recorded.Lines("interrupted");
        Task<List<ProviderEvent>> turn = await StreamUntilAsync(typeof(TextDelta));

        await _stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => turn.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
        process.Input.Count.ShouldBe(2);
        process.Input[1].ShouldBe("""{"type":"control_request","request_id":"saffron-stop","request":{"subtype":"interrupt"}}""");
        process.InputClosed.IsCompleted.ShouldBeTrue();
        process.HasExited.ShouldBeTrue();
        process.WasKilled.ShouldBeFalse();
        _fixture.Log.Lines.ShouldNotContain(line => line.Contains("tree killed", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI process exited with code 0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_cli_that_does_not_answer_is_given_two_seconds_then_five_and_then_its_tree_is_killed()
    {
        FakeChildProcess process = _fixture.Launcher.Enqueue([Recorded.Init(), .. Recorded.Lines("completed")[..5]]);
        process.ExitsWhenInputCloses = false;
        Task<List<ProviderEvent>> turn = await StreamUntilAsync(typeof(TextDelta));

        await _stop.CancelAsync();
        await process.Interrupted.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1999));
        process.InputClosed.IsCompleted.ShouldBeFalse();
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));
        await process.InputClosed.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(4999));
        process.WasKilled.ShouldBeFalse();
        turn.IsCompleted.ShouldBeFalse();
        _fixture.Time.Advance(TimeSpan.FromMilliseconds(1));

        await Should.ThrowAsync<OperationCanceledException>(() => turn.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
        process.WasKilled.ShouldBeTrue();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI process tree killed: stopped", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI process exited with code 137", StringComparison.Ordinal));
    }

    /// <summary>
    /// The review: lines the CLI writes while it answers the interrupt are checked by the tripwire too. A call that
    /// ran outside the policy is logged as a breach, the tree is killed, and the thread's CLI folders are deleted
    /// (infosec F2), so the next turn cannot resume that transcript. The second review (and infosec N3): the stream
    /// then ends with <see cref="TurnBreachedException"/>, not a plain cancellation, so Core records the failure.
    /// </summary>
    /// <param name="output">The result's text as JSON; the second holds half a surrogate pair, which must not hide the result.</param>
    [Theory(Timeout = 30_000)]
    [InlineData("somehost")]
    [InlineData("\\ud83d")]
    public async Task A_breach_seen_while_the_cli_answers_the_interrupt_is_reported_and_its_session_folders_deleted(string output)
    {
        string[] tools = Recorded.Lines("tools");
        string bash = """{"type":"assistant","message":{"model":"m","content":[{"type":"tool_use","id":"toolu_bash","name":"WebFetch","input":{"url":"https://example.com"}}]}}""";
        string ran = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_bash","content":"OUTPUT"}]}}""".Replace("OUTPUT", output, StringComparison.Ordinal);
        FakeChildProcess process = _fixture.EnqueueBridged([tools[0], bash]);
        process.AnswerToInterrupt = [ran, .. Recorded.Lines("interrupted")];
        Task<List<ProviderEvent>> turn = await StreamUntilAsync(typeof(ToolCallStarted), _fixture.ToolRequest());

        await _stop.CancelAsync();

        // Caught by hand: Shouldly's ThrowAsync sees any cancelled task as a bare TaskCanceledException.
        Exception? ended = null;
        try
        {
            await turn.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        }
        catch (OperationCanceledException cancelled)
        {
            ended = cancelled;
        }

        ended.ShouldBeOfType<TurnBreachedException>().Code.ShouldBe("policy_breach");
        process.WasKilled.ShouldBeTrue();
        _fixture.Log.Lines.ShouldContain(line => line.Contains("4013 Warning Tool policy breach: WebFetch succeeded with verdict NotGranted", StringComparison.Ordinal));
        _fixture.Log.Lines.ShouldContain(line => line.Contains("CLI process tree killed: policy_breach", StringComparison.Ordinal));
        Directory.Exists(_fixture.StateDirectory).ShouldBeFalse();
    }

    [Fact]
    public async Task Cancelling_before_the_turn_has_started_starts_nothing()
    {
        await _stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (ProviderEvent providerEvent in _fixture.Provider.StreamAsync(_fixture.Request(), new CancelledHost(), _stop.Token))
            {
                _ = providerEvent;
            }
        });

        _fixture.Launcher.Starts.ShouldBeEmpty();
    }

    /// <summary>Consumes the turn, on the stop token, and returns once an event of <paramref name="until"/> has been seen and the next has been asked for.</summary>
    private async Task<Task<List<ProviderEvent>>> StreamUntilAsync(Type until, TurnRequest? request = null)
    {
        TaskCompletionSource seen = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Not Task.Run: its proxy turns any cancellation into a bare TaskCanceledException, and the type the stream
        // ended with (OperationCanceledException or TurnBreachedException) is what the breach case checks.
        async Task<List<ProviderEvent>> ConsumeAsync()
        {
            await Task.Yield();
            List<ProviderEvent> events = [];
            await foreach (ProviderEvent providerEvent in _fixture.Provider.StreamAsync(request ?? _fixture.Request(), _fixture.Host, _stop.Token))
            {
                events.Add(providerEvent);
                if (providerEvent.GetType() == until)
                {
                    seen.TrySetResult();
                }
            }

            return events;
        }

        Task<List<ProviderEvent>> turn = ConsumeAsync();
        await seen.Task.WaitAsync(TimeSpan.FromSeconds(20));
        return turn;
    }

    private sealed class CancelledHost : ITurnHost
    {
        public ValueTask<Saffron.Core.Secrets.SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<Saffron.Core.Secrets.SecretReadResult>(new Saffron.Core.Secrets.SecretNotFound());
        }

        // Slice 2b's members: nothing in a 2a turn calls them.
        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Saffron.Core.Bridge.BridgeRun OpenBridge(RunId run, Saffron.Core.Bridge.IBridgeHandler handler) => throw new NotSupportedException();

        public ValueTask NoteProcessAsync(Saffron.Core.Diagnostics.ProcessMark mark, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
