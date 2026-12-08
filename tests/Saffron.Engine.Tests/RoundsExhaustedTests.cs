using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0016, section 4 and AC-4's engine part: a loop at <c>max_rounds</c> with its <c>until</c> still false, by
/// <c>on_exhausted</c>; for <c>ask</c>, the thread's <c>needs_you</c> (<c>rounds_exhausted</c>) and its three answers.
/// </summary>
public sealed class RoundsExhaustedTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";

    private const string Built = """{"summary":"Made it."}""";
    private const string Approved = """{"verdict":"approved"}""";
    private const string Changes = """{"verdict":"changes_requested"}""";

    private readonly EngineFixture _fixture;

    public RoundsExhaustedTests()
    {
        _fixture = new EngineFixture();
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [approved, changes_requested] }\n");
        WorkflowFiles.Agent(HomeRoot, "closer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Ask_sets_the_thread_needs_you_rounds_exhausted_once_the_last_round_ends_false_and_keeps_it_across_a_restart()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Header is not null);
            view.Header!.Reason.ShouldBe(ThreadStateReason.RoundsExhausted);
            view.Composer!.Block.ShouldBe(SendBlock.AwaitingApproval);
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.reason') FROM event WHERE kind = 'state_changed' ORDER BY seq DESC LIMIT 1").ShouldBe(["rounds_exhausted"]);
        _fixture.Column("SELECT cursor FROM thread_workflow").ShouldBe(["""{"frames":[{"i":0,"round":2},{"i":2}],"last_ran":[{"i":0,"round":2},{"i":1}]}"""]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);

        await _fixture.RestartAsync();

        _fixture.Column("SELECT state || ':' || coalesce(state_reason, '') FROM thread").ShouldBe(["needs_you:rounds_exhausted"]);
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(rested => rested.Header is not null);
        again.Header!.State.ShouldBe(ThreadState.NeedsYou);
    }

    [Fact]
    public async Task One_more_round_runs_the_loop_again_and_asks_again_when_it_ends_false()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));

        await AnswerAndWaitAsync(thread, RoundsAnswer.OneMoreRound, ThreadState.NeedsYou, steps: 6);

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') || ':' || json_extract(payload_json, '$.kind') FROM event WHERE kind = 'decision'")
            .ShouldBe(["one_more_round:rounds_exhausted"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.round') FROM event WHERE kind = 'condition' ORDER BY seq").ShouldBe(["1", "2", "3"]);
    }

    [Fact]
    public async Task One_more_round_that_ends_true_goes_on_after_the_loop()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await AnswerAndWaitAsync(thread, RoundsAnswer.OneMoreRound, ThreadState.Done, steps: 7);

        Steps().ShouldBe(["developer", "reviewer", "developer", "reviewer", "developer", "reviewer", "closer"]);
    }

    [Fact]
    public async Task Accept_as_it_is_goes_on_after_the_loop_and_works_the_same_after_a_restart()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await AnswerAndWaitAsync(thread, RoundsAnswer.Accept, ThreadState.Done, steps: 5);

        Steps().ShouldBe(["developer", "reviewer", "developer", "reviewer", "closer"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'decision'").ShouldBe(["accept"]);
        _fixture.Provider.Requests[^1].OutputSchema!.ShouldContain("summary");
    }

    [Fact]
    public async Task Stop_stops_the_thread_and_runs_nothing()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);

        (await Threads.AnswerRoundsAsync(thread, RoundsAnswer.Stop, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);

        _fixture.Provider.Requests.Count.ShouldBe(4);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'decision'").ShouldBe(["stop"]);
        _fixture.Column("SELECT state || ':' || coalesce(state_reason, '') FROM thread").ShouldBe(["stopped:"]);
    }

    [Fact]
    public async Task An_answer_when_the_thread_is_not_waiting_for_one_is_refused()
    {
        ThreadId thread = await ExhaustAsync("ask", ThreadState.NeedsYou);
        (await Threads.AnswerRoundsAsync(thread, RoundsAnswer.Stop, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Stopped);

        (await Threads.AnswerRoundsAsync(thread, RoundsAnswer.Accept, Token)).ShouldBe(SendBlock.ThreadBusy);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'decision'").ShouldBe(["1"]);
    }

    [Fact]
    public async Task Fail_fails_the_thread_retryably_with_rounds_exhausted_and_retry_runs_one_more_round()
    {
        ThreadId thread = await ExhaustAsync("fail", ThreadState.Failed);

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(rested => rested.Failure is not null);
            view.Failure!.Kind.ShouldBe(RunErrorKind.RoundsExhausted);
            view.Failure.CanRetry.ShouldBeTrue();
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.kind') || ':' || json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'")
            .ShouldBe(["rounds_exhausted:rounds_exhausted"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' ORDER BY seq DESC LIMIT 1")
            .ShouldBe(["reviewer:completed"]);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        Rounds().ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2", "developer:3", "reviewer:3", "closer:"]);
    }

    [Fact]
    public async Task Continue_goes_on_after_the_loop()
    {
        WorkflowFile("continue");
        await _fixture.StartAsync();
        QueueTwoRoundsOfChanges();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        ThreadId thread = await StartAsync();
        await WaitForAsync(thread, ThreadState.Done);

        Steps().ShouldBe(["developer", "reviewer", "developer", "reviewer", "closer"]);
    }

    /// <summary>Runs the loop's two rounds, each ending with changes requested, to the state <paramref name="onExhausted"/> leaves.</summary>
    private async Task<ThreadId> ExhaustAsync(string onExhausted, ThreadState state)
    {
        WorkflowFile(onExhausted);
        await _fixture.StartAsync();
        QueueTwoRoundsOfChanges();
        ThreadId thread = await StartAsync();
        await WaitForAsync(thread, state);
        _fixture.Provider.Requests.Count.ShouldBe(4);
        return thread;
    }

    private async Task AnswerAndWaitAsync(ThreadId thread, RoundsAnswer answer, ThreadState state, int steps)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(rested => rested.Header is not null);
        (await Threads.AnswerRoundsAsync(thread, answer, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(rested => rested.Items.OfType<StepHeaderItem>().Count() == steps && rested.Header?.State == state && rested.Header.State != ThreadState.Working);
    }

    private void QueueTwoRoundsOfChanges()
    {
        for (int round = 0; round < 2; round++)
        {
            _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
            _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        }
    }

    private void WorkflowFile(string onExhausted) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), $"""
        name: Review loop
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 2
              on_exhausted: {onExhausted}
              steps:
                - agent: developer
                - agent: reviewer
          - agent: closer
        """);

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private IReadOnlyList<string> Rounds() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || coalesce(json_extract(payload_json, '$.round'), '') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async Task WaitForAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }
}
