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
/// Issue #76: a workflow may ask, stop, fail or end before any of its agent steps has run. Its cursor then names no step that ran
/// last, and a restart reads it all the same; a cursor that is damaged still fails its thread closed.
/// </summary>
public sealed class NoAgentYetTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";
    private const string Note = "Use the tokens, not raw colours.";
    private const string Built = """{"summary":"Made it."}""";

    private const string LoopFirst = """
        name: Loop first
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 1
              steps:
                - id: check
                  run: "exit 1"
          - agent: developer
        """;

    private const string SignFirst = """
        name: Signed first
        steps:
          - id: check
            run: "true"
          - id: ok
            gate: {}
          - agent: developer
        """;

    private const string NoneRuns = """
        name: None runs
        steps:
          - id: check
            run: "true"
          - if: check.exit_code == 7
            steps:
              - agent: developer
        """;

    private const string ReportFirst = """
        name: Report first
        steps:
          - id: check
            run: "true"
          - id: report
            report: {}
          - agent: developer
        """;

    private const string AgentThenSign = """
        name: Agent first
        steps:
          - agent: developer
          - id: ok
            gate: {}
          - agent: developer
            id: again
        """;

    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;

    public NoAgentYetTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    // --- a loop's rounds, before any agent

    [Theory]
    [InlineData(null, false)]
    [InlineData(Note, false)]
    [InlineData(Note, true)]
    public async Task One_more_round_after_a_restart_runs_the_round_and_the_first_agent_has_the_note(string? note, bool killed)
    {
        ThreadId thread = await StartAsync(LoopFirst);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        await (killed ? _fixture.StartAfterAKillAsync() : _fixture.RestartAsync());

        await AnswerRoundsAsync(thread, RoundsAnswer.OneMoreRound, note);
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        await _fixture.RestartAsync();
        Enqueue();
        await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
        await StateAsync(thread, ThreadState.Done);

        Sent().ShouldHaveSingleItem().ShouldBe(note is null ? Task : Task + "\n\n" + note);
    }

    [Fact]
    public async Task Stop_at_the_rounds_after_a_restart_stops_and_a_message_after_another_runs_one_more_round()
    {
        ThreadId thread = await StartAsync(LoopFirst);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        await _fixture.RestartAsync();

        await AnswerRoundsAsync(thread, RoundsAnswer.Stop);
        await StateAsync(thread, ThreadState.Stopped);
        await _fixture.RestartAsync();
        (await Threads.SendAsync(thread, "Again, please", Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        Enqueue();
        await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
        await StateAsync(thread, ThreadState.Done);

        Sent().ShouldBe([Task + "\n\nAgain, please"]);
    }

    [Fact]
    public async Task A_loop_that_failed_with_no_agent_run_is_retried_after_a_restart()
    {
        ThreadId thread = await StartAsync(LoopFirst.Replace("max_rounds: 1", "max_rounds: 1\n      on_exhausted: fail", StringComparison.Ordinal));
        await RunCommandsAsync(thread, seen => seen.Failure is not null);
        await _fixture.RestartAsync();

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
    }

    // --- a sign-off, before any agent

    [Fact]
    public async Task A_sign_off_after_a_restart_is_asked_again_and_accept_runs_the_first_agent()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await _fixture.RestartAsync();
        Enqueue();

        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);

        Sent().ShouldBe([Task]);
    }

    [Fact]
    public async Task A_message_after_stop_at_the_sign_off_goes_to_the_first_agent_and_the_sign_off_asks_again()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await _fixture.RestartAsync();
        await AnswerGateAsync(thread, GateAnswers.Stop);
        await StateAsync(thread, ThreadState.Stopped);
        await _fixture.RestartAsync();
        Enqueue();

        (await Threads.SendAsync(thread, "What will you do?", Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
        }

        Sent().ShouldBe(["What will you do?"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'developer'").ShouldBe(["0"]);

        // The words were no step of the workflow: it is still before its first agent, which has its task when it runs.
        await _fixture.RestartAsync();
        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent()[^1].ShouldBe(Task);
    }

    // --- Saffron's own steps, before any agent

    [Fact]
    public async Task A_command_waiting_for_approval_when_Saffron_closed_is_run_again_with_Retry()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
        }

        await _fixture.StartAfterAKillAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Failure is not null);
            (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.ClosedWhileWaiting, true));
        }

        (await Threads.SendAsync(thread, "Hello?", Token)).ShouldBe(SendBlock.RetryOwnStep);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
    }

    [Fact]
    public async Task A_report_that_failed_is_written_with_Retry_after_a_restart()
    {
        ThreadId thread = await StartAsync(ReportFirst);
        string inTheWay = _fixture.Paths.ReportDirectory(thread.Value);
        Directory.CreateDirectory(_fixture.Paths.ReportRoot);
        await File.WriteAllTextAsync(inTheWay, "in the way", Token);
        await RunCommandsAsync(thread, seen => seen.Failure is not null);
        await _fixture.RestartAsync();
        File.Delete(inTheWay);
        Enqueue();

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'report_written'").ShouldBe(["1"]);
        Sent().ShouldBe([Task]);
    }

    // --- the end, with no agent having run

    [Fact]
    public async Task A_workflow_that_ended_with_no_agent_run_takes_a_message_after_a_restart()
    {
        ThreadId thread = await StartAsync(NoneRuns);
        await RunCommandsAsync(thread, seen => seen.Header?.State == ThreadState.Done);
        await _fixture.RestartAsync();
        Enqueue();

        (await Threads.SendAsync(thread, "And now?", Token)).ShouldBe(SendBlock.None);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Done && seen.Items.OfType<UserMessageItem>().Any(item => item.Text == "And now?"));

        Sent().ShouldBe(["And now?"]);
    }

    // --- a thread an earlier build marked Failed

    [Fact]
    public async Task Retry_at_a_loop_an_earlier_build_failed_asks_again_and_runs_no_round()
    {
        ThreadId thread = await StartAsync(LoopFirst);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        await FailAsAnEarlierBuildDidAsync(thread);
        int steps = StepsStarted();

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await _fixture.StartAfterAKillAsync();

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            view.Rounds.ShouldNotBeNull().Reason.ShouldBe(LoopEndReason.Rounds);
            view.Failure.ShouldBeNull();
        }

        StepsStarted().ShouldBe(steps);
        Enqueue();
        await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent().ShouldBe([Task]);
    }

    /// <summary>The decision of 2026-12-23: no agent starts before the sign-off that stands before it, whatever made the thread Failed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retry_at_a_sign_off_an_earlier_build_failed_asks_again_and_starts_no_agent(bool agentRan)
    {
        ThreadId thread = await StartAsync(agentRan ? AgentThenSign : SignFirst, returns: agentRan);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        long asked = await AskedAsync(thread);
        await FailAsAnEarlierBuildDidAsync(thread);
        int before = Sent().Length;

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
            (view.Header!.State, view.Header.Reason, view.Failure).ShouldBe((ThreadState.NeedsYou, ThreadStateReason.Gate, null));
            view.Gate!.RequestSeq.ShouldBeGreaterThan(asked);
        }

        Sent().Length.ShouldBe(before);
        await _fixture.StartAfterAKillAsync();
        await _fixture.RestartAsync();
        (await AskedAsync(thread)).ShouldBeGreaterThan(asked);
        Sent().Length.ShouldBe(before);

        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent().Length.ShouldBe(before + 1);
        Sent()[^1].ShouldEndWith(Task);
    }

    [Fact]
    public async Task Retry_after_a_message_at_a_stopped_sign_off_failed_asks_again_and_its_note_goes_to_the_next_agent()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await AnswerGateAsync(thread, GateAnswers.Stop);
        await StateAsync(thread, ThreadState.Stopped);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new TurnFailed(RunErrorKind.RunFailed, Retryable: true, RetryAfter: null, "test")));
        (await Threads.SendAsync(thread, "An aside", Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Failed);

        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
            view.Items.OfType<UserMessageItem>().Select(item => (item.Text, item.IsRetry)).ShouldBe([(Task, false), ("An aside", false), (Note, true)]);
        }

        Sent().ShouldBe(["An aside"]);
        await _fixture.RestartAsync();
        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent()[1..].ShouldBe([Task + "\n\n" + Note]);
    }

    [Fact]
    public async Task Retry_at_a_sign_off_whose_question_the_store_refuses_changes_nothing_and_can_be_pressed_again()
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await FailAsAnEarlierBuildDidAsync(thread);
        string cursor = Cursor();
        bool refused = false;
        _store!.HoldWrite = command =>
        {
            if (refused || !command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request))
            {
                return null;
            }

            refused = true;
            return System.Threading.Tasks.Task.FromException(new TimeoutException());
        };

        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.NotSaved);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            (view.Header!.State, view.Gate, view.Failure!.CanRetry).ShouldBe((ThreadState.Failed, null, true));
        }

        Cursor().ShouldBe(cursor);
        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.None);
        Enqueue();
        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);
        Sent().ShouldBe([Task + "\n\n" + Note]);
    }

    // --- a damaged cursor

    [Theory]
    [InlineData("$.last_ran", """[{"i":9}]""")]
    [InlineData("$.last_ran", """[{"i":1}]""")]
    [InlineData("$.last_ran", "[]")]
    [InlineData("$.last_ran", """[{"i":2,"branch":"neither"}]""")]
    [InlineData("$.frames", """[{"i":9}]""")]
    [InlineData("$.frames", """[{"i":1,"branch":"neither"}]""")]
    [InlineData("$.frames", "null")]
    public async Task A_damaged_cursor_before_any_agent_ran_fails_the_thread_closed(string at, string value)
    {
        ThreadId thread = await StartAsync(SignFirst);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);

        await DamageAsync($"json_set(cursor, '{at}', json('{value}'))");

        await FailsClosedAsync(thread);
    }

    [Fact]
    public async Task A_cursor_that_names_no_step_that_ran_last_once_an_agent_has_run_fails_the_thread_closed()
    {
        ThreadId thread = await StartAsync(AgentThenSign, returns: true);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);

        await DamageAsync("json_remove(cursor, '$.last_ran')");

        await FailsClosedAsync(thread);
    }

    private async Task DamageAsync(string cursor)
    {
        await _fixture.Engine.StopAsync(Token);
        string before = Cursor();
        _fixture.Execute($"UPDATE thread_workflow SET cursor = {cursor}");
        Cursor().ShouldNotBe(before);
        await _fixture.StartAsync();
    }

    /// <summary>The thread is Failed with no card, and a message is answered by the unreadable copy: no agent is started.</summary>
    private async Task FailsClosedAsync(ThreadId thread)
    {
        int sent = Sent().Length;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Failed);
        view.Gate.ShouldBeNull();
        (await Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Failure?.Kind == RunErrorKind.WorkflowCopyUnreadable);
        Sent().Length.ShouldBe(sent);
    }

    /// <summary>What an earlier build left: it could not read the cursor at a restart, and closed the thread as interrupted.</summary>
    private async Task FailAsAnEarlierBuildDidAsync(ThreadId thread)
    {
        string cursor = Cursor();
        await DamageAsync("json_set(cursor, '$.last_ran', json('[]'))");
        await StateAsync(thread, ThreadState.Failed);
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute($"UPDATE thread_workflow SET cursor = '{cursor}'");
        await _fixture.StartAsync();
    }

    /// <summary>What each agent step was sent, after Saffron's preamble.</summary>
    private string[] Sent() => [.. _fixture.Provider.Requests.Select(request => request.AfterPreamble())];

    private void Enqueue() => _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

    private async Task<ThreadId> StartAsync(string flow, bool returns = false)
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), flow);
        await _fixture.StartAsync();
        if (returns)
        {
            Enqueue();
        }

        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>Allows each command asked about until <paramref name="rested"/>.</summary>
    private async Task RunCommandsAsync(ThreadId thread, Func<ThreadView, bool> rested)
    {
        await using ThreadView view = _fixture.Observe(thread);
        while (true)
        {
            await view.WaitForAsync(seen => seen.Approval is not null || rested(seen));
            if (view.Approval is not ApprovalCard card)
            {
                return;
            }

            (await Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
        }
    }

    private async Task AnswerRoundsAsync(ThreadId thread, RoundsAnswer answer, string? note = null)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Rounds.ShouldNotBeNull();
        (await Threads.AnswerRoundsAsync(thread, view.Rounds.RequestSeq, answer, note, Token)).ShouldBe(SendBlock.None);
    }

    private async Task AnswerGateAsync(ThreadId thread, string answer)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Gate.ShouldNotBeNull();
        (await Threads.AnswerGateAsync(thread, view.Gate.RequestSeq, new GateAnswer(answer), Token)).ShouldBe(SendBlock.None);
    }

    /// <summary>The request the sign-off card names now.</summary>
    private async Task<long> AskedAsync(ThreadId thread)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        return view.Gate.ShouldNotBeNull().RequestSeq;
    }

    private int StepsStarted() => _fixture.Column("SELECT seq FROM event WHERE kind = 'step_started'").Count;

    private async Task StateAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }

    private string Cursor() => _fixture.Column("SELECT cursor FROM thread_workflow").Single();
}
