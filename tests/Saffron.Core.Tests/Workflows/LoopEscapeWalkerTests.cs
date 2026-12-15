using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>
/// Feature 0028, AC-1 and AC-5 (ADR 0069, points 1 and 3): a loop round that changed nothing ends the loop as if its rounds
/// were used, with the reason <c>unchanged</c>; an agent that returns <c>blocked</c> ends its loop with <c>blocked</c>, and
/// outside a loop holds the thread at its step.
/// </summary>
public sealed class LoopEscapeWalkerTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private const string Checked = """
        name: Checked
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 5
              on_exhausted: ON
              UNCHANGED
              steps:
                - agent: developer
                - id: check
                  run: make test
          - agent: closer
        """;

    private const string Gated = """
        name: Gated
        steps:
          - loop:
              until: ok.decision == "accept"
              max_rounds: 5
              steps:
                - agent: developer
                - id: ok
                  gate: {}
        """;

    private const string Blocking = """
        name: Blocking
        steps:
          - agent: intake
          - loop:
              until: reviewer.verdict == "pass"
              max_rounds: 5
              on_exhausted: ON
              steps:
                - agent: developer
                - agent: reviewer
          - agent: closer
        """;

    private static readonly IReadOnlyList<Frame> CheckRan = [new Frame(0, Round: 2), new Frame(1)];

    private const string Failing = """{"exit_code":1,"summary":"Exited 1.","output":"","failures":["TestA"],"failures_known":true}""";

    private readonly Values _values = new() { RoundDiff = "tree-1" };

    [Theory]
    [InlineData("ask", WalkStop.Ask)]
    [InlineData("fail", WalkStop.Fail)]
    public void A_round_the_same_as_the_last_ends_the_loop_as_unchanged(string onExhausted, WalkStop stop)
    {
        WorkflowWalker walker = Walker(Checked, onExhausted);
        _values.Set("check", Failing);
        _values.Remember(walker, CheckRan, round: 1);

        Walk walk = walker.Advance(CheckRan, _values);

        (walk.Stop, walk.Ended).ShouldBe((stop, LoopEndReason.Unchanged));
        walk.Frames.ShouldBe([new Frame(0, Round: 2), new Frame(2)]);
        walk.Events.OfType<ConditionEvaluated>().Single().Ended.ShouldBe(LoopEndReason.Unchanged);
    }

    [Fact]
    public void A_round_whose_diff_changed_goes_round_again()
    {
        WorkflowWalker walker = Walker(Checked, "ask");
        _values.Set("check", Failing);
        _values.Remember(walker, CheckRan, round: 1);
        _values.RoundDiff = "tree-2";

        Walk walk = walker.Advance(CheckRan, _values);

        (walk.Stop, walk.Ended).ShouldBe((WalkStop.Step, (LoopEndReason?)null));
        walk.Frames.ShouldBe([new Frame(0, Round: 3), new Frame(0)]);
    }

    [Fact]
    public void A_round_whose_failing_tests_changed_goes_round_again()
    {
        WorkflowWalker walker = Walker(Checked, "ask");
        _values.Set("check", Failing);
        _values.Remember(walker, CheckRan, round: 1);
        _values.Set("check", Failing.Replace("TestA", "TestB", StringComparison.Ordinal));

        walker.Advance(CheckRan, _values).Stop.ShouldBe(WalkStop.Step);
    }

    [Fact]
    public void Failing_tests_are_compared_whatever_their_order()
    {
        WorkflowWalker walker = Walker(Checked, "ask");
        _values.Set("check", Failing.Replace("[\"TestA\"]", "[\"TestA\",\"TestB\"]", StringComparison.Ordinal));
        _values.Remember(walker, CheckRan, round: 1);
        _values.Set("check", Failing.Replace("[\"TestA\"]", "[\"TestB\",\"TestA\"]", StringComparison.Ordinal));

        walker.Advance(CheckRan, _values).Ended.ShouldBe(LoopEndReason.Unchanged);
    }

    [Fact]
    public void Output_that_differs_only_in_its_digits_is_the_same_when_no_test_was_recognised()
    {
        WorkflowWalker walker = Walker(Checked, "ask");
        _values.Set("check", """{"exit_code":1,"summary":"Exited 1 after 12 s.","output":"build failed in 12.3 s\n","failures":[],"failures_known":false}""");
        _values.Remember(walker, CheckRan, round: 1);
        _values.Set("check", """{"exit_code":1,"summary":"Exited 1 after 14 s.","output":"build failed in 14.9 s\n","failures":[],"failures_known":false}""");

        walker.Advance(CheckRan, _values).Ended.ShouldBe(LoopEndReason.Unchanged);
    }

    [Fact]
    public void A_loop_that_says_stop_when_unchanged_false_goes_round_again()
    {
        WorkflowWalker walker = Walker(Checked, "ask", "stop_when_unchanged: false");
        _values.Set("check", Failing);
        _values.Remember(walker, CheckRan, round: 1);

        walker.Advance(CheckRan, _values).Stop.ShouldBe(WalkStop.Step);
    }

    [Fact]
    public void A_round_is_not_judged_when_the_diff_could_not_be_read()
    {
        WorkflowWalker walker = Walker(Checked, "ask");
        _values.Set("check", Failing);
        _values.Remember(walker, CheckRan, round: 1);
        _values.RoundDiff = null;

        Walk walk = walker.Advance(CheckRan, _values);

        walk.Stop.ShouldBe(WalkStop.Step);
        walk.Events.OfType<ConditionEvaluated>().Single().Fingerprint.ShouldBeNull();
    }

    [Fact]
    public void A_round_is_compared_only_with_the_round_before_it()
    {
        WorkflowWalker walker = Walker(Checked, "ask");
        _values.Set("check", Failing);
        _values.Remember(walker, [new Frame(0, Round: 3), new Frame(1)], round: 3);

        walker.Advance(CheckRan, _values).Stop.ShouldBe(WalkStop.Step);
    }

    [Fact]
    public void Each_round_end_records_its_fingerprint_and_a_loop_that_goes_round_again_has_no_end_reason()
    {
        WorkflowWalker walker = Walker(Checked, "ask");
        _values.Set("check", Failing);

        ConditionEvaluated until = walker.Advance([new Frame(0, Round: 1), new Frame(1)], _values).Events.OfType<ConditionEvaluated>().Single();

        until.Fingerprint.ShouldNotBeNull().Length.ShouldBe(64);
        until.Ended.ShouldBeNull();
    }

    [Fact]
    public void A_scratchpad_round_with_nothing_but_agents_is_never_judged()
    {
        // No diff to compare and no check or gate in the round: nothing says it changed nothing.
        WorkflowWalker walker = Walker(Blocking, "ask");
        Values values = new() { RoundDiff = string.Empty };
        values.Set("reviewer", """{"verdict":"block"}""");

        walker.Advance([new Frame(1, Round: 1), new Frame(1)], values).Events.OfType<ConditionEvaluated>().Single().Fingerprint.ShouldBeNull();
    }

    [Theory]
    [InlineData("Make it blue.", "Make it green.")]
    [InlineData("Make it blue.", "Make it blue.")]
    public void A_round_whose_gate_was_answered_with_anything_but_accept_is_never_unchanged(string before, string now)
    {
        // Round 2 review: the user chose another round, so a revise is never "unchanged", even with the same feedback.
        WorkflowWalker walker = Walker(Gated, null);
        IReadOnlyList<Frame> gate = [new Frame(0, Round: 2), new Frame(1)];
        _values.Set("ok", $$"""{"decision":"revise","feedback":"{{before}}"}""");
        _values.Remember(walker, gate, round: 1);
        _values.Set("ok", $$"""{"decision":"revise","feedback":"{{now}}"}""");

        walker.Advance(gate, _values).Stop.ShouldBe(WalkStop.Step);
    }

    private const string CheckedAndGated = """
        name: Checked and gated
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 5
              steps:
                - agent: developer
                - id: check
                  run: make test
                - id: ok
                  gate: {}
        """;

    [Fact]
    public void The_same_feedback_with_a_new_decision_is_a_new_round()
    {
        WorkflowWalker walker = Walker(CheckedAndGated, null);
        IReadOnlyList<Frame> gate = [new Frame(0, Round: 2), new Frame(2)];
        _values.Set("check", Failing);
        _values.Set("ok", """{"decision":"accept","feedback":"Fine."}""");
        _values.Remember(walker, gate, round: 1);
        _values.Set("ok", """{"decision":"revise","feedback":"Fine."}""");

        walker.Advance(gate, _values).Stop.ShouldBe(WalkStop.Step);
    }

    [Fact]
    public void The_same_failures_with_a_different_exit_code_are_a_new_round()
    {
        WorkflowWalker walker = Walker(Checked, "ask");
        _values.Set("check", Failing);
        _values.Remember(walker, CheckRan, round: 1);
        _values.Set("check", Failing.Replace("\"exit_code\":1", "\"exit_code\":2", StringComparison.Ordinal));

        walker.Advance(CheckRan, _values).Stop.ShouldBe(WalkStop.Step);
    }

    [Fact]
    public void Gate_answers_accepted_in_both_rounds_with_the_same_results_are_unchanged()
    {
        WorkflowWalker walker = Walker(CheckedAndGated, null);
        IReadOnlyList<Frame> gate = [new Frame(0, Round: 2), new Frame(2)];
        _values.Set("check", Failing);
        _values.Set("ok", """{"decision":"accept","feedback":"Fine."}""");
        _values.Remember(walker, gate, round: 1);

        walker.Advance(gate, _values).Ended.ShouldBe(LoopEndReason.Unchanged);
    }

    [Fact]
    public void A_gate_accepted_with_the_same_results_ends_the_loop_as_it_always_did()
    {
        WorkflowWalker walker = Walker(Gated, null);
        IReadOnlyList<Frame> gate = [new Frame(0, Round: 2), new Frame(1)];
        _values.Set("ok", """{"decision":"accept","feedback":null}""");
        _values.Remember(walker, gate, round: 1);

        Walk walk = walker.Advance(gate, _values);

        (walk.Stop, walk.Ended).ShouldBe((WalkStop.Ended, (LoopEndReason?)null));
    }

    [Theory]
    [InlineData("ask", WalkStop.Ask)]
    [InlineData("fail", WalkStop.Fail)]
    public void An_agent_that_says_it_is_blocked_ends_its_loop_at_once(string onExhausted, WalkStop stop)
    {
        WorkflowWalker walker = Walker(Blocking, onExhausted);
        _values.Set("developer", """{"summary":"No.","blocked":"The failing tests are outside this task."}""");

        Walk walk = walker.Advance([new Frame(1, Round: 1), new Frame(0)], _values);

        (walk.Stop, walk.Ended).ShouldBe((stop, LoopEndReason.Blocked));
        walk.Frames.ShouldBe([new Frame(1, Round: 1), new Frame(2)]);
    }

    [Fact]
    public void A_round_a_blocked_agent_ended_never_reads_its_loops_condition()
    {
        // Round 2 review (Blocker): the condition may read outputs a step of an earlier round left; a blocked round asks.
        WorkflowWalker walker = Walker(Blocking, "ask");
        _values.Set("reviewer", """{"verdict":"pass"}""");
        _values.Set("developer", """{"summary":"No.","blocked":"The failing tests are outside this task."}""");

        Walk walk = walker.Advance([new Frame(1, Round: 2), new Frame(0)], _values);

        (walk.Stop, walk.Ended).ShouldBe((WalkStop.Ask, LoopEndReason.Blocked));
    }

    [Fact]
    public void A_blocked_agent_in_a_loop_that_continues_when_exhausted_still_asks()
    {
        WorkflowWalker walker = Walker(Blocking, "continue");
        _values.Set("developer", """{"summary":"No.","blocked":"I need the design."}""");

        Walk walk = walker.Advance([new Frame(1, Round: 1), new Frame(0)], _values);

        (walk.Stop, walk.Ended).ShouldBe((WalkStop.Ask, LoopEndReason.Blocked));
    }

    private const string Nested = """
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
                        run: make test
                      - agent: reviewer
                - agent: infosec
          - agent: closer
        """;

    [Fact]
    public void A_blocked_developer_in_the_feature_cycles_inner_loop_asks_with_the_last_rounds_passes_unread()
    {
        WorkflowWalker walker = Walker(Nested, null);
        _values.Set("check", """{"exit_code":0,"summary":"Exited 0.","output":"","failures":[],"failures_known":true}""");
        _values.Set("reviewer", """{"verdict":"pass"}""");
        _values.Set("infosec", """{"verdict":"requires_changes"}""");
        _values.Set("developer", """{"summary":"No.","blocked":"I need the design."}""");

        Walk walk = walker.Advance([new Frame(0, Round: 2), new Frame(0, Round: 1), new Frame(0)], _values);

        (walk.Stop, walk.Ended, walk.Frames.Count).ShouldBe((WalkStop.Ask, LoopEndReason.Blocked, 3));
    }

    [Fact]
    public void An_agent_outside_a_loop_that_says_it_is_blocked_holds_the_thread_at_its_step()
    {
        WorkflowWalker walker = Walker(Blocking, "ask");
        _values.Set("intake", """{"summary":"No.","blocked":"I need the design."}""");

        Walk walk = walker.Advance([new Frame(0)], _values);

        (walk.Stop, walk.Ended).ShouldBe((WalkStop.Held, LoopEndReason.Blocked));
        walk.Frames.ShouldBe([new Frame(0)]);
    }

    [Theory]
    [InlineData("""{"summary":"Done.","blocked":""}""")]
    [InlineData("""{"summary":"Done.","blocked":"   "}""")]
    [InlineData("""{"summary":"Done."}""")]
    public void An_empty_blocked_is_not_blocked(string returned)
    {
        WorkflowWalker walker = Walker(Blocking, "ask");
        _values.Set("intake", returned);

        walker.Advance([new Frame(0)], _values).Frames.ShouldBe([new Frame(1, Round: 1), new Frame(0)]);
    }

    [Fact]
    public void Going_on_past_a_held_step_does_not_read_its_blocked_again()
    {
        WorkflowWalker walker = Walker(Blocking, "ask");
        _values.Set("intake", """{"summary":"No.","blocked":"I need the design."}""");

        walker.Advance([new Frame(0)], _values, heedBlocked: false).Frames.ShouldBe([new Frame(1, Round: 1), new Frame(0)]);
    }

    // --- ADR 0069, amendment 2: a blocked agent's changed round ends at the loop's end

    private const string BranchBlocking = """
        name: Branch blocking
        steps:
          - agent: intake
          - loop:
              until: reviewer.verdict == "pass"
              max_rounds: 5
              steps:
                - if: intake.go == true
                  steps:
                    - agent: developer
                - agent: reviewer
        """;

    private const string BlockedOutput = """{"summary":"Stuck.","blocked":"Needs a decision."}""";

    [Fact]
    public void A_blocked_agents_changed_round_asks_at_its_end_even_when_its_condition_is_met()
    {
        WorkflowWalker walker = Walker(Blocking, "ask");
        _values.Set("developer", BlockedOutput);
        _values.RanIn["developer"] = 2;
        _values.Set("reviewer", """{"verdict":"pass"}""");

        Walk walk = walker.Advance([new Frame(1, Round: 2), new Frame(1)], _values);

        ConditionEvaluated until = walk.Events.OfType<ConditionEvaluated>().Single();
        (walk.Stop, until.Ended, until.BlockedStep, until.Met).ShouldBe((WalkStop.Ask, LoopEndReason.Blocked, "developer", true));
    }

    [Fact]
    public void A_blocked_output_left_from_an_earlier_round_does_not_end_this_one()
    {
        WorkflowWalker walker = Walker(Blocking, "ask");
        _values.Set("developer", BlockedOutput);
        _values.RanIn["developer"] = 1;
        _values.Set("reviewer", """{"verdict":"block"}""");

        Walk walk = walker.Advance([new Frame(1, Round: 2), new Frame(1)], _values);

        (walk.Stop, walk.Ended).ShouldBe((WalkStop.Step, (LoopEndReason?)null));
    }

    [Fact]
    public void A_blocked_agent_in_a_branch_passed_over_this_round_does_not_end_it()
    {
        WorkflowWalker walker = Walker(BranchBlocking, null);
        _values.Set("developer", BlockedOutput);
        _values.RanIn["developer"] = 2;
        _values.Skipped.Add("developer");
        _values.Set("reviewer", """{"verdict":"block"}""");

        Walk walk = walker.Advance([new Frame(1, Round: 2), new Frame(1)], _values);

        (walk.Stop, walk.Ended).ShouldBe((WalkStop.Step, (LoopEndReason?)null));
    }

    [Fact]
    public void A_blocked_agent_whose_round_changed_lets_the_round_go_on()
    {
        WorkflowWalker walker = Walker(Blocking, "ask");
        Values values = new() { RoundDiff = "tree-1", BlockedRoundChanged = true };
        values.Set("developer", BlockedOutput);

        walker.Advance([new Frame(1, Round: 1), new Frame(0)], values).Frames.ShouldBe([new Frame(1, Round: 1), new Frame(1)]);
    }

    private static WorkflowWalker Walker(string yaml, string? onExhausted, string unchanged = "") =>
        new(WorkflowParser.Parse(Yaml, "flow.yml", yaml.Replace("ON", onExhausted ?? "ask", StringComparison.Ordinal).Replace("UNCHANGED", unchanged, StringComparison.Ordinal)));

    /// <summary>Returned JSON by step id, the diff's hash, and each loop's last recorded round, as the runner holds them.</summary>
    private sealed class Values : IWorkflowValues
    {
        private readonly Dictionary<string, JsonElement> _outputs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, RoundMark> _rounds = new(StringComparer.Ordinal);

        public string? RoundDiff { get; set; }

        public void Set(string step, string json) => _outputs[step] = JsonElement.Parse(json);

        /// <summary>Records the round that ends at <paramref name="at"/> as it is now, as an earlier walk's condition event would.</summary>
        public void Remember(WorkflowWalker walker, IReadOnlyList<Frame> at, int round)
        {
            ConditionEvaluated until = walker.Advance(at, this).Events.OfType<ConditionEvaluated>().Single(condition => condition.Kind == WorkflowWalker.UntilKind);
            _rounds[RoundFingerprint.Key(until.Path)] = new RoundMark(round, until.Fingerprint!);
        }

        public JsonElement? Resolve(Reference reference) =>
            reference.Kind == ReferenceKind.Step && _outputs.TryGetValue(reference.Name, out JsonElement output) ? StepMessage.Field(output, reference.Fields) : null;

        public HashSet<string> Skipped { get; } = new(StringComparer.Ordinal);

        public bool IsSkipped(string stepId) => Skipped.Contains(stepId);

        public RoundMark? LastRound(string loopKey) => _rounds.GetValueOrDefault(loopKey);

        public bool BlockedRoundChanged { get; set; }

        /// <summary>The round each step's latest output was returned in.</summary>
        public Dictionary<string, int> RanIn { get; } = new(StringComparer.Ordinal);

        public int? RoundOf(string stepId) => RanIn.TryGetValue(stepId, out int round) ? round : null;
    }
}
