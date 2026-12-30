using System.Globalization;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0028 (ADR 0069): a loop whose round changed nothing ends as if its rounds were used, with the reason
/// <c>unchanged</c>; an agent that returns <c>blocked</c> ends its loop, or outside a loop holds the thread; and a check judged
/// against a baseline passes on failures that were already there. Against a real SQLite file, the fake provider, the fake git
/// (which hashes the real files of the thread's folder) and the stand-in sandbox, which runs each command as a child process.
/// </summary>
public sealed class LoopEscapeTests : IAsyncDisposable
{
    private const string Task = "Make the tests pass";
    private const string Built = """{"summary":"Made it."}""";
    private const string Blocked = """{"summary":"Stuck.","blocked":"The three failing tests are outside this task."}""";

    /// <summary>A check that fails the test TestA of the package demo, as Go prints it.</summary>
    private const string FailsA = "printf -- '--- FAIL: TestA (0.00s)\\nFAIL\\nFAIL\\tdemo\\t0.01s\\n'; exit 1";

    private readonly EngineFixture _fixture = new();
    private string _projectId = string.Empty;
    private string _project = string.Empty;

    public LoopEscapeTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "intake", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "closer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    // --- AC-1: unchanged rounds stop the loop

    [Fact]
    public async Task A_loop_whose_developer_changes_nothing_with_a_failing_check_stops_after_round_2_as_unchanged()
    {
        await StartProjectAsync(LoopFlow(FailsA));
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        Rounds().ShouldBe(["developer:1", "check:1", "developer:2", "check:2"]);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        (view.Rounds!.Reason, view.Rounds.Rounds, view.Rounds.Blocked?.Text, view.Rounds.Checks).ShouldBe((LoopEndReason.Unchanged, 2, (string?)null, true));
        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.ended'), '') FROM event WHERE kind = 'condition' ORDER BY seq").ShouldBe(["", "unchanged"]);
        _fixture.Column("SELECT length(json_extract(payload_json, '$.fingerprint')) FROM event WHERE kind = 'condition' ORDER BY seq").ShouldBe(["64", "64"]);
    }

    /// <summary>
    /// Feature 0051, infosec of ce897a38, M-1: a folder with a submodule, say, never counts as whole for what a check passed on, and whether a round changed anything is still told from
    /// the tree alone, as ADR 0069 has it: the loop stops when it would have, and goes on when it would have.
    /// </summary>
    [Theory]
    [InlineData(FailsA, new[] { "", "unchanged" })]
    [InlineData("printf x >> grow.txt; exit 1", new[] { "", "", "rounds" })]
    public async Task A_folder_that_holds_what_no_snapshot_looks_into_does_not_change_when_a_loop_stops(string check, string[] ended)
    {
        _fixture.Git.HoldsUnseen = () => true;
        await StartProjectAsync(LoopFlow(check));
        EnqueueDevelopers(5);

        await AnswerEveryApprovalAsync(await StartAsync(), ThreadState.NeedsYou);

        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.ended'), '') FROM event WHERE kind = 'condition' ORDER BY seq").ShouldBe(ended);
    }

    [Fact]
    public async Task The_unchanged_question_and_the_header_say_why_across_a_restart()
    {
        await StartProjectAsync(LoopFlow(FailsA));
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        await _fixture.RestartAsync();

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        view.Rounds!.Reason.ShouldBe(LoopEndReason.Unchanged);
        view.Items.OfType<StepHeaderItem>().Last().LoopEnd.ShouldBe(LoopEndReason.Unchanged);
    }

    [Fact]
    public async Task One_more_round_after_unchanged_runs_another_round()
    {
        await StartProjectAsync(LoopFlow(FailsA));
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        (await Threads.AnswerRoundsAsync(thread, AskedSeq(), RoundsAnswer.OneMoreRound, note: null, Token)).ShouldBe(SendBlock.None);
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        Rounds().ShouldBe(["developer:1", "check:1", "developer:2", "check:2", "developer:3", "check:3"]);
    }

    [Fact]
    public async Task A_note_after_unchanged_goes_to_the_next_rounds_developer()
    {
        // Issue #36.
        await StartProjectAsync(LoopFlow(FailsA));
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        (await Threads.AnswerRoundsAsync(thread, AskedSeq(), RoundsAnswer.OneMoreRound, "The test is in demo.", Token)).ShouldBe(SendBlock.None);
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        _fixture.Provider.Requests.Select(request => request.AfterPreamble()).ShouldBe([Task, Task, Task + "\n\nThe test is in demo."]);
    }

    [Fact]
    public async Task Fail_fails_an_unchanged_loop_retryably_and_Retry_runs_another_round()
    {
        await StartProjectAsync(LoopFlow(FailsA, onExhausted: "fail"));
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.Failed);

        _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe(["loop_unchanged"]);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await AnswerEveryApprovalAsync(thread, ThreadState.Failed);

        Rounds().ShouldBe(["developer:1", "check:1", "developer:2", "check:2", "developer:3", "check:3"]);
    }

    [Fact]
    public async Task A_round_that_changes_the_diff_goes_round_again_until_its_rounds_are_used()
    {
        await StartProjectAsync(LoopFlow("printf x >> grow.txt; exit 1"));
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        Rounds().ShouldBe(["developer:1", "check:1", "developer:2", "check:2", "developer:3", "check:3"]);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        view.Rounds!.Reason.ShouldBe(LoopEndReason.Rounds);
    }

    [Fact]
    public async Task A_loop_that_says_stop_when_unchanged_false_uses_its_rounds()
    {
        await StartProjectAsync(LoopFlow(FailsA, unchanged: "stop_when_unchanged: false"));
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        Rounds().Count.ShouldBe(6);
    }

    // --- AC-3: checks judged against a baseline

    [Fact]
    public async Task Failures_that_were_already_in_the_baseline_pass_the_loops_check()
    {
        await StartProjectAsync(BaselineFlow(), check: FailsA);
        EnqueueDevelopers(1);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.Done, carryOn: true);

        Steps().ShouldBe([StartingCheck.StepId, StartingCheck.GateId, "developer", "touch", "check", "closer"]);
        OutputField("check", "new_exit_code").ShouldBe("0");
        OutputField("check", "baseline_failures").ShouldBe("""["demo TestA"]""");
    }

    [Fact]
    public async Task A_new_failure_does_not_pass_and_is_named_to_the_developer()
    {
        // The marker is written by a step in the loop, so the check fails TestB too from the first round on.
        string check = "if [ -f marker ]; then printf -- '--- FAIL: TestA (0.00s)\\n--- FAIL: TestB (0.00s)\\nFAIL\\nFAIL\\tdemo\\t0.01s\\n'; else printf -- '--- FAIL: TestA (0.00s)\\nFAIL\\nFAIL\\tdemo\\t0.01s\\n'; fi; exit 1";
        await StartProjectAsync(BaselineFlow(touch: true), check: check);
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou, carryOn: true);

        OutputField("check", "new_exit_code").ShouldBe("1");
        OutputField("check", "new_failures").ShouldBe("""["demo TestB"]""");
        _fixture.Provider.Requests[1].UserMessage.ShouldContain("TestB");
    }

    [Theory]
    [InlineData("signal: killed", 1)]
    [InlineData("FAIL", 137)]
    public async Task A_check_cut_short_after_a_known_failure_does_not_pass_the_loop(string end, int exit)
    {
        // Issue #60: complete in the baseline, killed once the loop's own step has run. Go exits 1 when a test kills its
        // process; a shell says 137 when what followed the tests was killed.
        const string Known = "printf -- '--- FAIL: TestA (0.00s)\\n";
        string check = $"if [ -f marker ]; then {Known}{end}\\nFAIL\\tdemo\\t0.01s\\n'; exit {exit}; else {Known}FAIL\\nFAIL\\tdemo\\t0.01s\\n'; exit 1; fi";
        await StartProjectAsync(BaselineFlow(touch: true), check: check);
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou, carryOn: true);

        OutputField("check", "baseline_failures").ShouldBe("""["demo TestA"]""");
        OutputField("check", "new_exit_code").ShouldBe(exit.ToString(CultureInfo.InvariantCulture));
        Steps().ShouldNotContain("closer");
        _fixture.Provider.Requests[1].UserMessage.ShouldContain("Not judged against the baseline: the run may have been cut short.");
    }

    // --- AC-5: an agent can say it is blocked

    [Fact]
    public async Task A_blocked_developer_ends_the_loop_in_round_1_and_the_question_shows_why()
    {
        await StartProjectAsync(LoopFlow(FailsA));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await view.WaitForAsync(seen => seen.Rounds is not null);

        Rounds().ShouldBe(["developer:1"]);
        (view.Rounds!.Reason, view.Rounds.Blocked?.Text, view.Rounds.OutsideLoop).ShouldBe((LoopEndReason.Blocked, "The three failing tests are outside this task.", false));

        // Feature 0047, DQ-484: the header says it too, in the agent's place and without its reason.
        view.Items.OfType<StepHeaderItem>().Last().ShouldSatisfyAllConditions(
            header => header.Word.ShouldBe(new StepWord("Blocked", StepWordMeaning.Blocked)),
            header => header.LoopEnd.ShouldBe(LoopEndReason.Blocked));
        view.Items.OfType<ReturnedItem>().Last().Fields.Select(field => field.Name).ShouldContain("blocked");
    }

    /// <summary>DQ-236: it comes first on the card, so no gap in it pushes the card's own sentence and buttons away; what Saffron put in it is marked.</summary>
    [Fact]
    public async Task What_a_blocked_agent_said_has_its_hidden_characters_as_codes_and_its_gaps_folded()
    {
        await StartProjectAsync(LoopFlow(FailsA));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Stuck.","blocked":"No key\u202E store.\n\n\n\n\nApproved."}"""));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await view.WaitForAsync(seen => seen.Rounds is not null);

        MarkedText said = view.Rounds!.Blocked!;
        said.Text.ShouldBe("No key\\u{202E} store.\n[4 blank lines]\nApproved.");
        said.Marks.Select(mark => said.Text.Substring(mark.Start, mark.Length)).ShouldBe(["[4 blank lines]"]);
    }

    // --- ADR 0069, amendment 2: a round that changed the working tree goes on to review

    [Fact]
    public async Task A_blocked_developer_whose_round_changed_the_tree_is_still_reviewed_then_the_loop_asks_with_its_reason()
    {
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        await StartProjectAsync(ChangedFlow);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"requires_changes"}"""));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        Steps().ShouldBe(["change", "developer", "check", "reviewer"]);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        (view.Rounds!.Reason, view.Rounds.Agent, view.Rounds.Blocked?.Text, view.Rounds.RoundRan).ShouldBe(
            (LoopEndReason.Blocked, "developer", "The three failing tests are outside this task.", true));
    }

    [Fact]
    public async Task A_blocked_developer_whose_round_changed_nothing_stops_the_round_at_once()
    {
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        await StartProjectAsync(ChangedFlow.Replace("printf x >> grow.txt", "true", StringComparison.Ordinal));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        Steps().ShouldBe(["change", "developer"]);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        (view.Rounds!.Reason, view.Rounds.RoundRan).ShouldBe((LoopEndReason.Blocked, false));
    }

    [Fact]
    public async Task A_blocked_developer_whose_changed_round_then_passes_still_asks_and_says_the_round_passed()
    {
        // ADR 0069, amendment 2 (owner): the loop asks after review whenever an agent said blocked, its condition met or not.
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        await StartProjectAsync(ChangedFlow);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass"}"""));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        Steps().ShouldBe(["change", "developer", "check", "reviewer"]);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        (view.Rounds!.Reason, view.Rounds.Blocked?.Text, view.Rounds.RoundRan, view.Rounds.Met).ShouldBe(
            (LoopEndReason.Blocked, "The three failing tests are outside this task.", true, true));
    }

    [Fact]
    public async Task Accept_after_a_blocked_round_that_passed_goes_on_past_the_loop()
    {
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        await StartProjectAsync(ChangedFlow);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass"}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        (await Threads.AnswerRoundsAsync(thread, AskedSeq(), RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await AnswerEveryApprovalAsync(thread, ThreadState.Done);

        Steps().ShouldBe(["change", "developer", "check", "reviewer", "closer"]);
    }

    [Fact]
    public async Task A_changed_blocked_round_asks_the_same_way_after_a_restart()
    {
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        await StartProjectAsync(ChangedFlow);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass"}"""));
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        await _fixture.RestartAsync();

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        (view.Rounds!.Reason, view.Rounds.Agent, view.Rounds.RoundRan, view.Rounds.Met).ShouldBe((LoopEndReason.Blocked, "developer", true, true));
    }

    [Fact]
    public async Task A_changed_blocked_round_in_a_loop_that_fails_fails_after_its_review()
    {
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        await StartProjectAsync(ChangedFlow.Replace("max_rounds: 3", "max_rounds: 3\n      on_exhausted: fail", StringComparison.Ordinal));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"requires_changes"}"""));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.Failed);

        (string.Join(' ', Steps()), string.Join(' ', _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'")))
            .ShouldBe(("change developer check reviewer", "agent_blocked"));
    }

    [Fact]
    public async Task An_outer_loops_agent_after_an_inner_loop_sees_the_inner_loops_change_as_its_rounds()
    {
        // Review of amendment 2, Minor 3: each loop keeps its own round's start, so the outer round starts before the inner loop.
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "infosec", "  verdict: { type: text }\n");
        await StartProjectAsync("""
            name: Outer
            steps:
              - loop:
                  until: infosec.verdict == "approved"
                  max_rounds: 3
                  steps:
                    - loop:
                        until: reviewer.verdict == "pass"
                        max_rounds: 3
                        steps:
                          - id: change
                            run: "printf x >> grow.txt"
                          - agent: reviewer
                    - agent: infosec
                    - id: after
                      run: "true"
              - agent: closer
            """);
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass"}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"no","blocked":"Needs a decision on the key store."}"""));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        Steps().ShouldBe(["change", "reviewer", "infosec", "after"]);
    }

    [Fact]
    public async Task A_blocked_step_outside_a_loop_asks_and_Accept_goes_on_past_it()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Held\nsteps:\n  - agent: intake\n  - agent: closer\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartScratchpadAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Rounds is not null);
            (view.Header!.State, view.Rounds!.Reason, view.Rounds.OutsideLoop).ShouldBe((ThreadState.NeedsYou, LoopEndReason.Blocked, true));
        }

        await _fixture.RestartAsync();
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Rounds is not null);
        again.Rounds!.Blocked!.Text.ShouldBe("The three failing tests are outside this task.");

        (await Threads.AnswerRoundsAsync(thread, again.Rounds.RequestSeq, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await again.WaitForStateAsync(ThreadState.Done);
        Steps().ShouldBe(["intake", "closer"]);
    }

    [Fact]
    public async Task One_more_round_at_a_blocked_step_outside_a_loop_runs_that_step_again()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Held\nsteps:\n  - agent: intake\n  - agent: closer\n");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartScratchpadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);

        (await Threads.AnswerRoundsAsync(thread, view.Rounds!.RequestSeq, RoundsAnswer.OneMoreRound, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);

        Steps().ShouldBe(["intake", "intake", "closer"]);
    }

    [Fact]
    public async Task A_blocked_developer_in_the_feature_cycles_second_outer_round_asks_and_never_reads_round_1s_check_and_review()
    {
        // Round 2 review (Blocker; infosec High): the inner loop's condition holds on round 1's passing check and review, so
        // reading it after a blocked round would go on to infosec with stale outputs. A blocked round always asks.
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "infosec", "  verdict: { type: text }\n");
        await StartProjectAsync(NestedFlow);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass"}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"requires_changes"}"""));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        ThreadId thread = await StartAsync();

        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Rounds is not null);
        (view.Header!.State, view.Rounds!.Reason, view.Rounds.Blocked?.Text).ShouldBe((ThreadState.NeedsYou, LoopEndReason.Blocked, "The three failing tests are outside this task."));
        Steps().ShouldBe(["developer", "check", "reviewer", "infosec", "developer"]);

        // Infosec round 2, item 7: the card names the blocked agent, never a step of the condition that did not run.
        (view.Rounds.Agent, view.Rounds.Gate).ShouldBe(("developer", (string?)null));
    }

    [Fact]
    public async Task A_blocked_developer_in_a_loop_that_continues_when_exhausted_still_asks()
    {
        await StartProjectAsync(LoopFlow(FailsA, onExhausted: "continue"));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await view.WaitForAsync(seen => seen.Rounds is not null);

        (view.Header!.State, view.Rounds!.Reason).ShouldBe((ThreadState.NeedsYou, LoopEndReason.Blocked));
        Steps().ShouldBe(["developer"]);
    }

    [Fact]
    public async Task A_blocked_card_never_names_the_sign_off_its_loop_waits_on()
    {
        // Reviewer round 4, item 4: the gate after the blocked agent did not run this round, so it is not named.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Signed
            steps:
              - loop:
                  until: ok.decision == "accept"
                  max_rounds: 3
                  steps:
                    - agent: developer
                    - id: ok
                      gate: {}
              - agent: closer
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Blocked));
        ThreadId thread = await StartScratchpadAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await view.WaitForAsync(seen => seen.Rounds is not null);

        (view.Rounds!.Reason, view.Rounds.Agent, view.Rounds.Gate).ShouldBe((LoopEndReason.Blocked, "developer", (string?)null));
    }

    /// <summary>A round whose first step changes the tree (amendment 2), then the developer, a check and the reviewer.</summary>
    private const string ChangedFlow = """
        name: Changed
        steps:
          - loop:
              until: reviewer.verdict == "pass"
              max_rounds: 3
              steps:
                - id: change
                  run: "printf x >> grow.txt"
                - agent: developer
                - id: check
                  run: "exit 0"
                - agent: reviewer
          - agent: closer
        """;

    private const string NestedFlow = """
        name: Nested
        steps:
          - loop:
              until: infosec.verdict == "approved"
              max_rounds: 3
              on_exhausted: ask
              steps:
                - loop:
                    until:
                      all:
                        - check.exit_code == 0
                        - reviewer.verdict == "pass"
                    max_rounds: 4
                    on_exhausted: ask
                    steps:
                      - agent: developer
                      - id: check
                        run: "exit 0"
                      - agent: reviewer
                - agent: infosec
          - agent: closer
        """;

    // --- AC-6: what the user sees

    [Fact]
    public async Task Stages_says_the_loop_stopped_because_a_round_changed_nothing()
    {
        await StartProjectAsync(LoopFlow(FailsA));
        EnqueueDevelopers(5);
        ThreadId thread = await StartAsync();
        await AnswerEveryApprovalAsync(thread, ThreadState.NeedsYou);

        await using IAsyncEnumerator<StagesView> views = _fixture.Engine.Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        StageRow last = views.Current.Sections.SelectMany(section => section.Rows).Last(row => row.Name == "check");
        StageDetail detail = (await _fixture.Engine.Stages.ReadStageDetailAsync(thread, last.Key, Token))!;

        (detail.Next!.Kind, detail.Next.Sentence).ShouldBe((StageNextKind.LoopStopped, "The loop stopped: round 2 changed nothing."));
    }

    [Fact]
    public async Task A_loop_that_stops_after_a_gate_marks_the_last_step_header_live()
    {
        // Review round 2, item 9: the gate path's "loop stopped" shows on the header at once, not only after a reload.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), $$"""
            name: Gated
            steps:
              - loop:
                  until: check.exit_code == 0
                  max_rounds: 1
                  steps:
                    - agent: developer
                    - id: check
                      run: "exit 1"
                    - id: ok
                      gate: {}
              - agent: closer
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartScratchpadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForAsync(seen => seen.Gate is not null);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Rounds is not null);

        view.Items.OfType<StepHeaderItem>().Last().LoopEnd.ShouldBe(LoopEndReason.Rounds);
    }

    private static string LoopFlow(string command, string onExhausted = "ask", string unchanged = "") => $$"""
        name: Looped
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 3
              on_exhausted: {{onExhausted}}
              {{unchanged}}
              steps:
                - agent: developer
                - id: check
                  run: "{{command.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}}"
          - agent: closer
        """;

    private static string BaselineFlow(bool touch = false) => $$"""
        name: Baselined
        steps:
          - loop:
              until: check.new_exit_code == 0
              max_rounds: 3
              steps:
                - agent: developer
                  with:
                    check: check.summary
                    new_failures: check.new_failures
                - id: touch
                  run: "{{(touch ? "touch marker" : "true")}}"
                - id: check
                  run: project.commands.check
                  baseline: baseline
          - agent: closer
        """;

    private async System.Threading.Tasks.Task StartProjectAsync(string flow, string? check = null)
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), flow);
        await _fixture.StartAsync();
        _project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(_project);

        // A git repository, so the thread has a diff Saffron can measure.
        string common = Path.Combine(_project, ".git");
        _fixture.Git.AddRepository(_project, new Core.Git.RepositoryFacts(_project, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
        if (check is not null)
        {
            WorkflowFiles.Write(Path.Combine(_project, AppIdentity.ProjectFolderName, "commands.yml"), "check: \"" + check.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"\n");
        }

        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_project, Token)).ProjectId;
    }

    private void EnqueueDevelopers(int count)
    {
        for (int index = 0; index < count; index++)
        {
            _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        }
    }

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async Task<ThreadId> StartScratchpadAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>
    /// Answers each approval as it is asked, and with <paramref name="carryOn"/> the question when the check fails before the
    /// change, until the thread rests at <paramref name="state"/>. The rest is a definite signal, never "no card shown"
    /// (ADR 0056): the state can be projected before the card that comes with it. NeedsYou is a rounds question newer than
    /// any asked before the call, Failed is an error newer than any before it, and Done is Done.
    /// </summary>
    private async System.Threading.Tasks.Task AnswerEveryApprovalAsync(ThreadId thread, ThreadState state, bool carryOn = false)
    {
        Func<ThreadView, bool> rested = RestOf(state);
        await using ThreadView view = _fixture.Observe(thread);
        while (true)
        {
            await view.WaitForAsync(seen => seen.Approval is not null || (carryOn && seen.Gate is not null) || rested(seen));
            if (view.Approval is ApprovalCard card)
            {
                (await Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
                await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
                continue;
            }

            if (carryOn && view.Gate is GateCard gate)
            {
                (await Threads.AnswerGateAsync(thread, gate.RequestSeq, new GateAnswer(StartingCheck.CarryOn), Token)).ShouldBe(SendBlock.None);
                await view.WaitForAsync(seen => seen.Gate?.RequestSeq != gate.RequestSeq);
                continue;
            }

            return;
        }
    }

    /// <summary>The definite signal that the thread rests at <paramref name="state"/>, read against the store as it is now.</summary>
    private Func<ThreadView, bool> RestOf(ThreadState state)
    {
        switch (state)
        {
            case ThreadState.NeedsYou:
                long asked = LastSeq("kind = 'request' AND json_extract(payload_json, '$.kind') = 'rounds_exhausted'");
                return seen => seen.Rounds?.RequestSeq > asked;
            case ThreadState.Failed:
                // The error row comes in the same batch as the state: the store is never read inside the condition, which is
                // checked only as batches arrive and may see a write that has not committed yet (a lost wakeup).
                long failed = LastSeq("kind = 'error'");
                return seen => seen.Header?.State == ThreadState.Failed && seen.Items.OfType<RunErrorItem>().Any(error => error.Seq > failed);
            case ThreadState.Done:
                return seen => seen.Header?.State == ThreadState.Done;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, "No definite rest is known for this state.");
        }
    }

    /// <summary>The seq of the newest event that matches <paramref name="where"/>, or 0 when there is none.</summary>
    private long LastSeq(string where) =>
        long.Parse(_fixture.Column($"SELECT coalesce(max(seq), 0) FROM event WHERE {where}").Single(), System.Globalization.CultureInfo.InvariantCulture);

    private long AskedSeq() =>
        long.Parse(_fixture.Column("SELECT seq FROM event WHERE kind = 'request' AND json_extract(payload_json, '$.kind') = 'rounds_exhausted' ORDER BY seq DESC LIMIT 1").Single(), System.Globalization.CultureInfo.InvariantCulture);

    private IReadOnlyList<string> Steps() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");

    private IReadOnlyList<string> Rounds() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') || ':' || coalesce(json_extract(payload_json, '$.round'), '') FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') IN ('developer', 'check') ORDER BY seq");

    private string OutputField(string step, string field) =>
        _fixture.Column($"SELECT json_extract(payload_json, '$.output.{field}') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{step}' ORDER BY seq DESC LIMIT 1").Single();
}
