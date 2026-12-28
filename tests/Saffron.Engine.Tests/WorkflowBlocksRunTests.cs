using System.Collections.Concurrent;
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
/// Feature 0016, sections 2 to 4 (AC-2, AC-3, AC-11, AC-12): <c>if</c> and <c>loop</c> run against a real SQLite file and
/// the fake provider; the cursor is a path of frames written with the events that move it, and survives a restart.
/// </summary>
public sealed class WorkflowBlocksRunTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";

    private const string Built = """{"summary":"Made it.","files":["src/a.cs"]}""";
    private const string Other = """{"summary":"Something else.","files":[]}""";
    private const string Approved = """{"verdict":"approved"}""";
    private const string Changes = """{"verdict":"changes_requested"}""";
    private const string Fixed = """{"summary":"Fixed."}""";

    private const string Branch = """
        name: Branch
        steps:
          - agent: developer
          - if: developer.summary == "Made it."
            steps:
              - agent: reviewer
            else:
              - agent: fixer
        """;

    /// <summary>loop › if (then) › loop › developer, then the outer loop's reviewer.</summary>
    private const string Nested = """
        name: Nested
        inputs:
          brief: { from: task }
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 3
              steps:
                - if: inputs.brief == "Add a dark theme"
                  steps:
                    - loop:
                        until: developer.summary == "Done."
                        max_rounds: 3
                        steps:
                          - agent: developer
                - agent: reviewer
        """;

    private const string ReviewLoop = """
        name: Review loop
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 3
              steps:
                - agent: developer
                  context: continue
                - agent: reviewer
        """;

    private readonly EngineFixture _fixture;
    private readonly ConcurrentQueue<WriteCommand> _writes = new();

    /// <summary>The engine's store as the latest start made it.</summary>
    private InterceptingStore? _store;

    public WorkflowBlocksRunTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) { BeforeWrite = _writes.Enqueue } };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n  files: { type: paths }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [approved, changes_requested] }\n");
        WorkflowFiles.Agent(HomeRoot, "fixer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task An_if_that_is_true_runs_its_steps_and_its_condition_and_skips_are_written_with_the_handoff()
    {
        // AC-2, sections 2 and 3.
        Workflow(Branch);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));

        await RunAsync(ThreadState.Done);

        Finished().ShouldBe(["developer", "reviewer"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'condition'").ShouldBe(["""{"path":[{"i":1}],"kind":"if","result":true}"""]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'skipped'").ShouldBe(["""{"step":"fixer","path":[{"i":1,"branch":"else"},{"i":0}]}"""]);
        WriteCommand handoff = _writes.Single(command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Handoff));
        handoff.Ops.OfType<AppendEvent>().Select(op => op.Event.Kind).ShouldBe(
            [EventKinds.StepFinished, EventKinds.Condition, EventKinds.Skipped, EventKinds.Handoff, EventKinds.StepStarted]);
        handoff.Ops.OfType<SetWorkflowCursor>().Single().CursorJson.ShouldBe("""{"frames":[{"i":1,"branch":"then"},{"i":0}]}""");
        Cursor().ShouldBe("""{"frames":[{"i":2}],"last_ran":[{"i":1,"branch":"then"},{"i":0}]}""");
    }

    [Fact]
    public async Task An_if_that_is_false_runs_its_else_and_skips_its_steps()
    {
        // AC-2.
        Workflow(Branch);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Fixed));

        await RunAsync(ThreadState.Done);

        Finished().ShouldBe(["developer", "fixer"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.result') FROM event WHERE kind = 'condition'").ShouldBe(["0"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'skipped'").ShouldBe(["""{"step":"reviewer","path":[{"i":1,"branch":"then"},{"i":0}]}"""]);
        (await File.ReadAllTextAsync(_fixture.Provider.Requests[1].InstructionsFile!, Token)).ShouldContain("Do the step.");
        _fixture.Provider.Requests[1].OutputSchema!.ShouldNotContain("verdict");
    }

    [Fact]
    public async Task A_false_if_with_no_else_after_the_last_step_ends_the_thread_done_in_the_steps_end_command()
    {
        // AC-2, section 3: a branch with no steps advances past the if.
        Workflow("name: Short\nsteps:\n  - agent: developer\n  - if: developer.summary == \"x\"\n    steps:\n      - agent: reviewer\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await RunAsync(ThreadState.Done);

        Finished().ShouldBe(["developer"]);
        WriteCommand end = _writes.Single(command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Skipped));
        end.Ops.OfType<AppendEvent>().Select(op => op.Event.Kind).ShouldContain(EventKinds.StepFinished);
        end.Ops.OfType<SetWorkflowCursor>().Single().CursorJson.ShouldBe("""{"frames":[{"i":2}],"last_ran":[{"i":0}]}""");
    }

    [Fact]
    public async Task A_loop_runs_its_steps_until_its_condition_is_true_and_each_start_and_header_carries_its_round()
    {
        // AC-3, section 4. Feature 0047, DQ-484 (infosec H-S26): the reviewer's own word, the same after a restart; the developer has none that the workflow reads.
        StepWord?[] words = [null, new StepWord("Changes requested", StepWordMeaning.Danger), null, new StepWord("Approved", StepWordMeaning.Met)];
        Workflow(ReviewLoop);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));

        (ThreadId thread, ThreadView view) = await RunAsync(ThreadState.Done);
        await using (view)
        {
            view.Items.OfType<StepHeaderItem>().Select(header => (header.Number, header.Step, header.Round, header.Outcome)).ShouldBe(
                [(1, "developer", 1, StepOutcome.HandedOff), (2, "reviewer", 1, StepOutcome.HandedOff), (1, "developer", 2, StepOutcome.HandedOff), (2, "reviewer", 2, StepOutcome.Done)]);
            view.Items.OfType<StepHeaderItem>().Select(header => header.Word).ShouldBe(words);
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.round') FROM event WHERE kind = 'step_started' ORDER BY seq")
            .ShouldBe(["developer:1", "reviewer:1", "developer:2", "reviewer:2"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'condition' ORDER BY seq").ShouldBe(
            ["""{"path":[{"i":0}],"kind":"until","result":false,"round":1}""", """{"path":[{"i":0}],"kind":"until","result":true,"round":2}"""]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'handoff' ORDER BY seq").ShouldBe(
            ["""{"from":"developer","to":"reviewer"}""", """{"from":"reviewer","to":"developer"}""", """{"from":"developer","to":"reviewer"}"""]);
        Cursor().ShouldBe("""{"frames":[{"i":1}],"last_ran":[{"i":0,"round":2},{"i":1}]}""");

        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(rested => rested.Header is not null);
        again.Items.OfType<StepHeaderItem>().Select(header => header.Round).ShouldBe([1, 1, 2, 2]);
        again.Items.OfType<StepHeaderItem>().Select(header => header.Word).ShouldBe(words);
    }

    [Fact]
    public async Task Context_continue_keeps_a_steps_session_across_rounds_and_fresh_starts_a_new_one_each_round()
    {
        // AC-3.
        Workflow(ReviewLoop);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));

        await RunAsync(ThreadState.Done);

        IReadOnlyList<TurnRequest> requests = _fixture.Provider.Requests;
        requests[0].Session.ShouldBeOfType<NewSession>();
        requests[2].Session.ShouldBe(new ResumeSession(((NewSession)requests[0].Session).Id.ToString()));
        requests[3].Session.ShouldBeOfType<NewSession>().Id.ShouldNotBe(((NewSession)requests[1].Session).Id);
    }

    [Fact]
    public async Task A_thread_recovered_inside_round_two_retries_the_step_it_was_on_in_round_two()
    {
        // AC-11.
        Workflow(ReviewLoop);
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        ThreadId thread = await StartAsync();
        await never.Reached;

        await _fixture.StartAfterAKillAsync();

        _fixture.Column("SELECT state FROM thread").ShouldBe(["failed"]);
        Cursor().ShouldBe("""{"frames":[{"i":0,"round":2},{"i":0}]}""");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.round') FROM event WHERE kind = 'step_started' ORDER BY seq")
            .ShouldBe(["developer:1", "reviewer:1", "developer:2", "developer:2", "reviewer:2"]);
        Finished().ShouldBe(["developer", "reviewer", "developer", "developer", "reviewer"]);
    }

    [Fact]
    public async Task A_thread_written_by_4a_with_its_one_index_cursor_still_loads_and_runs()
    {
        // AC-11: {"path":[i]} reads as one frame.
        Workflow("name: Cycle\nsteps:\n  - agent: developer\n  - agent: reviewer\n");
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(never));
        ThreadId thread = await StartAsync();
        await never.Reached;
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute("UPDATE thread_workflow SET cursor = '{\"path\":[1]}'");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));

        (await Threads.SendAsync(thread, "Carry on", Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Provider.Requests[^1].OutputSchema!.ShouldContain("verdict");
        Cursor().ShouldBe("""{"frames":[{"i":2}],"last_ran":[{"i":1}]}""");
    }

    [Fact]
    public async Task A_thread_that_ended_under_4a_still_sends_a_message_to_its_last_steps_agent()
    {
        // AC-11: 4a's ended cursor, {"path":[2],"last":[1]}.
        Workflow("name: Cycle\nsteps:\n  - agent: developer\n  - agent: reviewer\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        (ThreadId thread, ThreadView view) = await RunAsync(ThreadState.Done);
        await view.DisposeAsync();
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute("UPDATE thread_workflow SET cursor = '{\"path\":[2],\"last\":[1]}'");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved, "Still fine."));

        (await Threads.SendAsync(thread, "One more look", Token)).ShouldBe(SendBlock.None);
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForTurnAsync(userMessages: 2, ThreadState.Done);

        _fixture.Provider.Requests[^1].Session.ShouldBeOfType<ResumeSession>();
        _fixture.Provider.Requests[^1].OutputSchema!.ShouldContain("verdict");
    }

    [Theory]
    [InlineData("{\"frames\":[{\"i\":0}]}")]
    [InlineData("{\"frames\":[{\"i\":0,\"round\":0},{\"i\":0}]}")]
    [InlineData("{\"frames\":[{\"i\":0,\"round\":1},{\"i\":3}]}")]
    [InlineData("{\"frames\":[{\"i\":0,\"branch\":\"then\"},{\"i\":0}]}")]
    [InlineData("{\"frames\":[{\"i\":1}]}")]
    [InlineData("{\"frames\":[{\"i\":0,\"round\":1},{\"i\":2}]}")]
    [InlineData("{\"frames\":[]}")]
    public async Task A_cursor_that_does_not_resolve_against_the_copy_fails_the_thread_closed(string cursor)
    {
        // Section 2: as 4a's unreadable copy. The last: an exhausted loop with no step that ran last.
        Workflow(ReviewLoop);
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(never));
        ThreadId thread = await StartAsync();
        await never.Reached;
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute($"UPDATE thread_workflow SET cursor = '{cursor}'");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built, "Ran."));

        await using ThreadView view = _fixture.Observe(thread);
        (await Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(rested => rested.Items.OfType<UserMessageItem>().Count() == 2
            && rested.Header?.State is ThreadState.Done or ThreadState.Failed or ThreadState.Stopped);

        view.Header!.State.ShouldBe(ThreadState.Failed);
        view.Failure.ShouldNotBeNull().Kind.ShouldBe(RunErrorKind.WorkflowCopyUnreadable);
        _fixture.Provider.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_workflow_in_which_nothing_would_run_for_the_task_is_refused_and_nothing_is_made()
    {
        // As built (feature 0016, section 3): a start whose every step is passed over has nothing to run.
        Workflow("name: Nothing\ninputs:\n  brief: { from: task }\nsteps:\n  - if: inputs.brief == \"x\"\n    steps:\n      - agent: developer\n");
        await _fixture.StartAsync();

        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);

        result.ShouldBeOfType<AgentRefused>().Reason.ShouldContain("Nothing in this workflow runs");
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_first_block_that_is_an_if_is_evaluated_at_the_start_and_written_with_the_first_step()
    {
        // Sections 2 and 3: the start's condition and skips go in the thread's own transaction, before its first step starts.
        Workflow("name: Start\ninputs:\n  brief: { from: task }\nsteps:\n  - if: inputs.brief == \"Add a dark theme\"\n    steps:\n      - agent: developer\n    else:\n      - agent: fixer\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        await RunAsync(ThreadState.Done);

        Finished().ShouldBe(["developer"]);
        WriteCommand first = _writes.First(command => command.Ops.OfType<InsertThread>().Any());
        first.Ops.OfType<AppendEvent>().Select(op => op.Event.Kind).ShouldBe(
            [EventKinds.Message, EventKinds.StateChanged, EventKinds.Condition, EventKinds.Skipped, EventKinds.StepStarted]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'skipped'").ShouldBe(["""{"step":"fixer","path":[{"i":0,"branch":"else"},{"i":0}]}"""]);
    }

    [Fact]
    public async Task Nothing_of_a_conditions_values_is_logged_and_the_event_log_shows_its_path_kind_and_result_only()
    {
        // AC-12.
        const string Canary = "CONDITION-CANARY-71c2";
        Workflow($"name: Canary\nsteps:\n  - agent: developer\n  - if: developer.summary == \"{Canary}-LITERAL\"\n    steps:\n      - agent: reviewer\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning($$"""{"summary":"{{Canary}}-RETURNED","files":[]}"""));

        await RunAsync(ThreadState.Done);
        StoredEvent condition = Event("condition");
        StoredEvent skipped = Event("skipped");
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, Canary).ShouldBeEmpty();
        _fixture.Column($"SELECT count(*) FROM event WHERE kind IN ('condition', 'skipped') AND payload_json LIKE '%{Canary}%'").ShouldBe(["0"]);
        EventProjection.ToRow(condition).Fields.Select(field => $"{field.Name}={field.Value}").ShouldBe(["path=1", "kind=if", "result=false"]);
        EventProjection.ToRow(skipped).Fields.Select(field => $"{field.Name}={field.Value}").ShouldBe(["step=reviewer", "path=1:then.0"]);
    }

    [Fact]
    public async Task A_pause_that_lands_as_a_rounds_last_step_ends_begins_the_same_step_in_the_next_round_on_the_next_message()
    {
        // Section 2: a step begun again in a later round is a new execution, though its id is the same (as built).
        Workflow("name: Again\nsteps:\n  - loop:\n      until: developer.summary == \"Done.\"\n      max_rounds: 3\n      steps:\n        - agent: developer\n");
        await _fixture.StartAsync();
        TaskCompletionSource<ThreadId> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(EndsAfter(Built, async () => _ = Threads.PauseAsync(await started.Task, CancellationToken.None)));
        ThreadId thread = await StartAsync();
        started.SetResult(thread);
        await WaitForAsync(thread, ThreadState.Stopped);
        Cursor().ShouldBe("""{"frames":[{"i":0,"round":2},{"i":0}]}""");

        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Done.","files":[]}"""));
        await using ThreadView view = _fixture.Observe(thread);
        (await Threads.SendAsync(thread, "Carry on", Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);

        view.Items.OfType<StepHeaderItem>().Select(header => (header.Round, header.Outcome)).ShouldBe([(1, StepOutcome.HandedOff), (2, StepOutcome.Done)]);
        _fixture.Provider.Requests[^1].AfterPreamble().ShouldBe(Task + "\n\nCarry on");
        _fixture.Provider.Requests[^1].Session.ShouldBeOfType<NewSession>();
        _fixture.Column("SELECT json_extract(payload_json, '$.round') || ':' || coalesce(json_extract(payload_json, '$.begins'), 0) FROM event WHERE kind = 'step_started' ORDER BY seq")
            .ShouldBe(["1:1", "2:1"]);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("          context: fresh\n", false)]
    [InlineData("          fresh_each_round: true\n", false)]
    [InlineData("          context: continue\n", true)]
    [InlineData("          fresh_each_round: false\n", true)]
    public async Task A_steps_context_decides_whether_its_next_round_resumes_its_session(string context, bool resumes)
    {
        // AC-3 (review of stream A, minor 4): fresh and fresh_each_round: true start a new session each round.
        Workflow("name: Rounds\nsteps:\n  - loop:\n      until: reviewer.verdict == \"approved\"\n      max_rounds: 3\n      steps:\n        - agent: developer\n"
            + context + "        - agent: reviewer\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));

        await RunAsync(ThreadState.Done);

        TurnRequest second = _fixture.Provider.Requests[2];
        if (resumes)
        {
            second.Session.ShouldBe(new ResumeSession(((NewSession)_fixture.Provider.Requests[0].Session).Id.ToString()));
        }
        else
        {
            second.Session.ShouldBeOfType<NewSession>();
        }
    }

    [Fact]
    public async Task A_skip_is_rebuilt_at_load_so_a_condition_on_it_reads_the_same_after_a_restart()
    {
        // Review of stream A, Major 2a: round 2 skips the fixer; killed in round 2 and retried, until reads it as skipped.
        Workflow("""
            name: Skips
            steps:
              - loop:
                  until: fixer is skipped
                  max_rounds: 3
                  steps:
                    - agent: developer
                    - if: developer.summary == "Made it."
                      steps:
                        - agent: fixer
                    - agent: reviewer
            """);
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Fixed));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        ThreadId thread = await StartAsync();
        await never.Reached;

        await _fixture.StartAfterAKillAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.round') FROM event WHERE kind = 'step_started' ORDER BY seq")
            .ShouldBe(["developer:1", "fixer:1", "reviewer:1", "developer:2", "reviewer:2", "reviewer:2"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.result') FROM event WHERE kind = 'condition' AND json_extract(payload_json, '$.kind') = 'until' ORDER BY seq")
            .ShouldBe(["0", "1"]);
    }

    // --- Feature 0026, AC-2 (round 2, decided on record): `with:` gives a passed-over step's last fields, marked with the
    // round they are from; a condition reads them as null, as before the feature

    /// <summary>The critic runs in a round whose developer made it, and is passed over in the others; the developer is given its findings.</summary>
    private const string CriticRounds = """
        name: Critic rounds
        steps:
          - loop:
              until:
                all:
                  - developer.summary == "Done."
                  - critic is skipped
              max_rounds: 4
              steps:
                - agent: developer
                  with:
                    findings: critic.findings
                - if: developer.summary == "Made it."
                  steps:
                    - agent: critic
        """;

    private const string Findings = """{"findings":"findingscanary in round 2"}""";

    private const string Done = """{"summary":"Done.","files":[]}""";

    [Fact]
    public async Task A_step_passed_over_in_the_round_between_keeps_the_fields_of_the_round_it_ran()
    {
        WorkflowFiles.Agent(HomeRoot, "critic", "  findings: { type: text }\n");
        Workflow(CriticRounds);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Findings));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));

        (_, ThreadView view) = await RunAsync(ThreadState.Done);
        await view.DisposeAsync();

        // Round 4's developer, after the critic was passed over in round 3, is given round 2's findings; the loop ended in
        // round 4 because the critic's latest execution there is a skip.
        _fixture.Provider.Requests.Count.ShouldBe(5);
        _fixture.Provider.Requests[4].UserMessage.ShouldContain("### findings\n```\n(from round 2 of developer; passed over since)\nfindingscanary in round 2\n```");
    }

    [Fact]
    public async Task Stages_shows_the_developer_the_passed_over_steps_fields_with_their_round_as_it_was_sent()
    {
        WorkflowFiles.Agent(HomeRoot, "critic", "  findings: { type: text }\n");
        Workflow(CriticRounds);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Findings));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        (ThreadId thread, ThreadView view) = await RunAsync(ThreadState.Done);
        await view.DisposeAsync();

        await using IAsyncEnumerator<StagesView> views = _fixture.Engine.Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        StageRow last = views.Current.Sections.SelectMany(section => section.Rows).Last(row => row.Name == "developer");
        StageDetail detail = (await _fixture.Engine.Stages.ReadStageDetailAsync(thread, last.Key, Token))!;

        detail.Given.ShouldBe(SentWithoutPreamble(_fixture.Provider.Requests[4].UserMessage));
    }

    [Fact]
    public async Task A_condition_reads_a_step_passed_over_in_the_latest_round_as_null_so_a_stale_pass_never_ends_the_loop()
    {
        WorkflowFiles.Agent(HomeRoot, "critic", "  findings: { type: text }\n");
        Workflow("""
            name: Stale
            steps:
              - loop:
                  until:
                    all:
                      - developer.summary == "Done."
                      - critic.findings == "ok"
                  max_rounds: 3
                  on_exhausted: fail
                  steps:
                    - agent: developer
                    - if: developer.summary == "Made it."
                      steps:
                        - agent: critic
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"findings":"ok"}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));

        (_, ThreadView view) = await RunAsync(ThreadState.Failed);
        await view.DisposeAsync();

        // Round 1's "ok" is not read once the critic is passed over: each later round's until is false, and the rounds run out.
        _fixture.Provider.Requests.Count.ShouldBe(4);
        _fixture.Column("SELECT json_extract(payload_json, '$.result') FROM event WHERE kind = 'condition' AND json_extract(payload_json, '$.kind') = 'until' ORDER BY seq")
            .ShouldBe(["0", "0", "0"]);
    }

    [Fact]
    public async Task A_condition_in_a_later_walk_reads_a_step_passed_over_earlier_in_the_round_as_null()
    {
        WorkflowFiles.Agent(HomeRoot, "critic", "  findings: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "summariser", "  summary: { type: text }\n");
        Workflow("""
            name: Stale later
            steps:
              - loop:
                  until:
                    all:
                      - developer.summary == "Done."
                      - critic.findings == "ok"
                  max_rounds: 2
                  on_exhausted: fail
                  steps:
                    - agent: developer
                    - if: developer.summary == "Made it."
                      steps:
                        - agent: critic
                    - agent: summariser
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"findings":"ok"}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"s"}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"s"}"""));

        // Round 2: the critic is passed over after the developer, and the until is read after the summariser, a later walk.
        (_, ThreadView view) = await RunAsync(ThreadState.Failed);
        await view.DisposeAsync();

        _fixture.Column("SELECT json_extract(payload_json, '$.result') FROM event WHERE kind = 'condition' AND json_extract(payload_json, '$.kind') = 'until' ORDER BY seq")
            .ShouldBe(["0", "0"]);
    }

    [Fact]
    public async Task A_step_passed_over_keeps_the_fields_of_the_round_it_ran_after_a_restart()
    {
        WorkflowFiles.Agent(HomeRoot, "critic", "  findings: { type: text }\n");
        Workflow(CriticRounds);
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Findings));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        ThreadId thread = await StartAsync();
        await never.Reached;

        // The skip of round 3 is rebuilt from the store: the retried developer of round 4 is given round 2's findings.
        await _fixture.StartAfterAKillAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Provider.Requests[^1].UserMessage.ShouldContain("### findings\n```\n(from round 2 of developer; passed over since)\nfindingscanary in round 2\n```");
    }

    // --- Feature 0034, AC-11: in a loop inside a loop the mark gives both rounds (DQ-241)

    /// <summary>
    /// The fixer's loop holds the developer's; the critic runs in the developer's round 1 of the fixer's round 1 and is
    /// passed over after, so the developer of the fixer's round 2 is given round 1's findings.
    /// </summary>
    private const string NestedCritic = """
        name: Nested critic
        steps:
          - loop:
              until: fixer.summary == "Done."
              max_rounds: 2
              steps:
                - agent: fixer
                - loop:
                    until: developer.summary == "Done."
                    max_rounds: 3
                    steps:
                      - agent: developer
                        with:
                          findings: critic.findings
                      - if: developer.summary == "Made it."
                        steps:
                          - agent: critic
        """;

    private const string NestedMark = "### findings\n```\n(from round 1 of developer, in round 1 of fixer; passed over since)\nfindingscanary in round 2\n```";

    /// <summary>Queues the turns of <see cref="NestedCritic"/> up to the developer of the fixer's round 2.</summary>
    private void QueueNestedCriticUpToTheLastDeveloper()
    {
        WorkflowFiles.Agent(HomeRoot, "critic", "  findings: { type: text }\n");
        Workflow(NestedCritic);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Fixed));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Findings));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Done."}"""));
    }

    [Fact]
    public async Task A_step_passed_over_in_a_loop_inside_a_loop_is_marked_with_both_rounds()
    {
        QueueNestedCriticUpToTheLastDeveloper();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));

        (_, ThreadView view) = await RunAsync(ThreadState.Done);
        await view.DisposeAsync();

        _fixture.Provider.Requests.Count.ShouldBe(6);
        _fixture.Provider.Requests[5].UserMessage.ShouldContain(NestedMark);
    }

    [Fact]
    public async Task A_step_passed_over_in_a_loop_inside_a_loop_keeps_both_rounds_after_a_restart()
    {
        QueueNestedCriticUpToTheLastDeveloper();
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        ThreadId thread = await StartAsync();
        await never.Reached;

        await _fixture.StartAfterAKillAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Provider.Requests[^1].UserMessage.ShouldContain(NestedMark);
    }

    [Fact]
    public async Task Stages_shows_a_step_passed_over_in_a_loop_inside_a_loop_with_both_rounds_as_it_was_sent()
    {
        QueueNestedCriticUpToTheLastDeveloper();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        (ThreadId thread, ThreadView view) = await RunAsync(ThreadState.Done);
        await view.DisposeAsync();

        await using IAsyncEnumerator<StagesView> views = _fixture.Engine.Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        StageRow last = views.Current.Sections.SelectMany(section => section.Rows).Last(row => row.Name == "developer");
        StageDetail detail = (await _fixture.Engine.Stages.ReadStageDetailAsync(thread, last.Key, Token))!;

        _fixture.Provider.Requests[5].UserMessage.ShouldContain(NestedMark);
        detail.Given.ShouldBe(SentWithoutPreamble(_fixture.Provider.Requests[5].UserMessage));
    }

    [Fact]
    public async Task A_step_passed_over_keeps_its_round_after_a_restart_from_starts_written_without_frames()
    {
        // Review of D1, item 1: a step_started written before its cursor was stored gives its innermost round alone.
        WorkflowFiles.Agent(HomeRoot, "critic", "  findings: { type: text }\n");
        Workflow(CriticRounds);
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Findings));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Other));
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        ThreadId thread = await StartAsync();
        await never.Reached;

        _fixture.Execute("UPDATE event SET payload_json = json_remove(payload_json, '$.frames') WHERE kind = 'step_started'");
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.frames') IS NOT NULL").ShouldBe(["0"]);
        await _fixture.StartAfterAKillAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Provider.Requests[^1].UserMessage.ShouldContain("### findings\n```\n(from round 2 of developer; passed over since)\nfindingscanary in round 2\n```");
    }

    [Fact]
    public async Task Each_steps_header_names_the_run_of_the_loop_it_ran_in_live_and_after_a_restart()
    {
        // Third review of stream B, item 3: the inner loop's rounds share one name, and the outer loop's step has another.
        Workflow(Nested);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Done.","files":[]}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));

        (ThreadId thread, ThreadView view) = await RunAsync(ThreadState.Done);
        await using (view)
        {
            view.Items.OfType<StepHeaderItem>().Select(header => header.Loop).ShouldBe(["0r1.0then.0", "0r1.0then.0", "0"]);
        }

        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(rested => rested.Header is not null);
        again.Items.OfType<StepHeaderItem>().Select(header => header.Loop).ShouldBe(["0r1.0then.0", "0r1.0then.0", "0"]);
    }

    [Fact]
    public async Task A_thread_recovered_in_a_loops_round_two_inside_an_if_inside_a_loop_retries_that_step_there()
    {
        // AC-11 at any depth (review of stream A, Major 2b): loop › if (then) › loop round 2 › step.
        Workflow("""
            name: Nested
            inputs:
              brief: { from: task }
            steps:
              - loop:
                  until: reviewer.verdict == "approved"
                  max_rounds: 3
                  steps:
                    - if: inputs.brief == "Add a dark theme"
                      steps:
                        - loop:
                            until: developer.summary == "Done."
                            max_rounds: 3
                            steps:
                              - agent: developer
                    - agent: reviewer
            """);
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        ThreadId thread = await StartAsync();
        await never.Reached;

        await _fixture.StartAfterAKillAsync();

        Cursor().ShouldBe("""{"frames":[{"i":0,"round":1},{"i":0,"branch":"then"},{"i":0,"round":2},{"i":0}]}""");
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Done.","files":[]}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || json_extract(payload_json, '$.number') || ':' || json_extract(payload_json, '$.round') "
            + "FROM event WHERE kind = 'step_started' ORDER BY seq").ShouldBe(["developer:1:1", "developer:1:2", "developer:1:2", "reviewer:2:1"]);
        Cursor().ShouldBe("""{"frames":[{"i":1}],"last_ran":[{"i":0,"round":1},{"i":1}]}""");
    }

    [Fact]
    public async Task A_refused_handoff_in_a_one_step_loop_puts_back_the_steps_session_and_retry_resumes_it()
    {
        // Review of stream A, minor 1: the fresh step's next round forgot its session; the refusal puts it back.
        Workflow("name: Again\nsteps:\n  - loop:\n      until: developer.summary == \"Done.\"\n      max_rounds: 3\n      steps:\n        - agent: developer\n          context: fresh\n");
        await _fixture.StartAsync();
        _store!.FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Handoff);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));

        (ThreadId thread, ThreadView view) = await RunAsync(ThreadState.Failed);
        await view.DisposeAsync();

        Cursor().ShouldBe("""{"frames":[{"i":0,"round":1},{"i":0}]}""");
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Done.","files":[]}"""));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await WaitForAsync(thread, ThreadState.Done);

        _fixture.Provider.Requests[1].Session.ShouldBe(new ResumeSession(((NewSession)_fixture.Provider.Requests[0].Session).Id.ToString()));
        _fixture.Provider.Requests[2].Session.ShouldBeOfType<NewSession>();
        _fixture.Column("SELECT json_extract(payload_json, '$.round') FROM event WHERE kind = 'step_started' ORDER BY seq").ShouldBe(["1", "1", "2"]);
    }

    /// <summary>A step whose reply returns <paramref name="returned"/>; as it ends, <paramref name="act"/> stops the turn, whose end is read all the same.</summary>
    private static FakeTurn EndsAfter(string returned, Func<Task> act) =>
        new FakeTurn().Session().Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new OutputReturned(returned))
            .Host(async (_, cancellationToken) =>
            {
                await act();
                TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await using (cancellationToken.Register(() => stopped.TrySetResult()))
                {
                    await stopped.Task;
                }
            })
            .EmitEvenIfStopped(new TurnCompleted());

    private StoredEvent Event(string kind) =>
        new("t", 9, "s", kind, DateTimeOffset.UnixEpoch, _fixture.Column($"SELECT payload_json FROM event WHERE kind = '{kind}'").Single(), null, null);

    /// <summary>What an agent was sent after Saffron's preamble: what Stages shows as given.</summary>
    private static string SentWithoutPreamble(string sent) => sent[(sent.IndexOf(SaffronPreamble.Separator, StringComparison.Ordinal) + SaffronPreamble.Separator.Length)..];

    private void Workflow(string yaml) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), yaml);

    private IReadOnlyList<string> Finished() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_finished' ORDER BY seq");

    private string Cursor() => _fixture.Column("SELECT cursor FROM thread_workflow").Single();

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async Task<(ThreadId Thread, ThreadView View)> RunAsync(ThreadState state)
    {
        ThreadId thread = await StartAsync();
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
        return (thread, view);
    }

    private async Task WaitForAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }
}
