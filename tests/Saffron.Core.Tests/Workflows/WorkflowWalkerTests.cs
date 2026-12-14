using System.Text.Json;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>
/// Feature 0016, sections 2 to 4 (AC-2, AC-3, AC-4's engine part): the cursor as a path of frames walked over <c>if</c> and
/// <c>loop</c>, the events written on the way, and where each walk stops.
/// </summary>
public sealed class WorkflowWalkerTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private const string Branching = """
        name: Branching
        steps:
          - agent: developer
          - if: developer.ok == true
            steps:
              - agent: reviewer
            else:
              - agent: fixer
              - loop:
                  until: fixer.ok == true
                  steps:
                    - agent: helper
          - agent: closer
        """;

    private const string Looping = """
        name: Looping
        steps:
          - loop:
              until: reviewer.verdict == "pass"
              max_rounds: 2
              on_exhausted: ON
              steps:
                - agent: developer
                - agent: reviewer
          - agent: closer
        """;

    private readonly Values _values = new();

    [Fact]
    public void A_flat_workflow_starts_at_its_first_step_and_ends_past_its_last()
    {
        WorkflowWalker walker = Walker("name: Flat\nsteps:\n  - agent: developer\n  - agent: reviewer\n");

        Walk start = walker.Start(_values);
        start.ShouldBe(new Walk([new Frame(0)], [], WalkStop.Step), WalkComparer.Instance);
        walker.Advance(start.Frames, _values).ShouldBe(new Walk([new Frame(1)], [], WalkStop.Step), WalkComparer.Instance);
        walker.Advance([new Frame(1)], _values).ShouldBe(new Walk([new Frame(2)], [], WalkStop.Ended), WalkComparer.Instance);
    }

    [Fact]
    public void An_if_that_is_true_runs_its_steps_and_skips_every_step_of_its_else_at_any_depth()
    {
        WorkflowWalker walker = Walker(Branching);
        _values.Set("developer", """{"ok":true}""");

        Walk walk = walker.Advance([new Frame(0)], _values);

        walk.Stop.ShouldBe(WalkStop.Step);
        walk.Frames.ShouldBe([new Frame(1, Branch: Branch.Then), new Frame(0)]);
        walk.Events.ShouldBe(
        [
            new ConditionEvaluated([new Frame(1)], WorkflowWalker.IfKind, true, null),
            new StepSkipped("fixer", [new Frame(1, Branch: Branch.Else), new Frame(0)]),
            new StepSkipped("helper", [new Frame(1, Branch: Branch.Else), new Frame(1), new Frame(0)]),
        ], WalkEventComparer.Instance);
    }

    [Fact]
    public void An_if_that_is_false_runs_its_else_and_skips_its_steps_and_its_end_goes_on_after_it()
    {
        WorkflowWalker walker = Walker(Branching);
        _values.Set("developer", """{"ok":false}""");

        Walk walk = walker.Advance([new Frame(0)], _values);

        walk.Frames.ShouldBe([new Frame(1, Branch: Branch.Else), new Frame(0)]);
        walk.Events.ShouldBe(
            [new ConditionEvaluated([new Frame(1)], WorkflowWalker.IfKind, false, null), new StepSkipped("reviewer", [new Frame(1, Branch: Branch.Then), new Frame(0)])],
            WalkEventComparer.Instance);

        _values.Set("fixer", """{"ok":true}""");
        Walk loop = walker.Advance(walk.Frames, _values);
        loop.Frames.ShouldBe([new Frame(1, Branch: Branch.Else), new Frame(1, Round: 1), new Frame(0)]);

        Walk after = walker.Advance(loop.Frames, _values);
        after.Stop.ShouldBe(WalkStop.Step);
        after.Frames.ShouldBe([new Frame(2)]);
        after.Events.ShouldBe([new ConditionEvaluated([new Frame(1, Branch: Branch.Else), new Frame(1)], WorkflowWalker.UntilKind, true, 1)], WalkEventComparer.Instance);
    }

    [Fact]
    public void A_false_if_with_no_else_goes_on_after_it_and_a_skipped_step_reads_as_skipped_in_a_later_condition()
    {
        WorkflowWalker walker = Walker("""
            name: Skip
            steps:
              - agent: developer
              - if: developer.ok == true
                steps:
                  - agent: reviewer
              - if: reviewer is skipped
                steps:
                  - agent: closer
            """);
        _values.Set("developer", """{"ok":false}""");
        _values.Set("reviewer", """{"verdict":"pass"}""");

        Walk walk = walker.Advance([new Frame(0)], _values);

        walk.Frames.ShouldBe([new Frame(2, Branch: Branch.Then), new Frame(0)]);
        walk.Events.ShouldBe(
        [
            new ConditionEvaluated([new Frame(1)], WorkflowWalker.IfKind, false, null),
            new StepSkipped("reviewer", [new Frame(1, Branch: Branch.Then), new Frame(0)]),
            new ConditionEvaluated([new Frame(2)], WorkflowWalker.IfKind, true, null),
        ], WalkEventComparer.Instance);
    }

    [Fact]
    public void A_loop_starts_in_round_one_and_until_false_starts_the_next_round_at_its_first_step()
    {
        WorkflowWalker walker = Walker(Looping.Replace("ON", "ask", StringComparison.Ordinal));

        Walk start = walker.Start(_values);
        start.Frames.ShouldBe([new Frame(0, Round: 1), new Frame(0)]);
        start.Events.ShouldBeEmpty();
        walker.Advance(start.Frames, _values).Frames.ShouldBe([new Frame(0, Round: 1), new Frame(1)]);

        _values.Set("reviewer", """{"verdict":"block"}""");
        Walk next = walker.Advance([new Frame(0, Round: 1), new Frame(1)], _values);

        next.ShouldBe(
            new Walk([new Frame(0, Round: 2), new Frame(0)], [new ConditionEvaluated([new Frame(0)], WorkflowWalker.UntilKind, false, 1)], WalkStop.Step), WalkComparer.Instance);
    }

    [Fact]
    public void Until_true_leaves_the_loop()
    {
        WorkflowWalker walker = Walker(Looping.Replace("ON", "ask", StringComparison.Ordinal));
        _values.Set("reviewer", """{"verdict":"pass"}""");

        walker.Advance([new Frame(0, Round: 2), new Frame(1)], _values).ShouldBe(
            new Walk([new Frame(1)], [new ConditionEvaluated([new Frame(0)], WorkflowWalker.UntilKind, true, 2)], WalkStop.Step), WalkComparer.Instance);
    }

    [Theory]
    [InlineData("ask", WalkStop.Ask)]
    [InlineData("fail", WalkStop.Fail)]
    public void At_the_cap_with_until_false_ask_and_fail_stop_at_the_loops_end(string onExhausted, WalkStop stop)
    {
        WorkflowWalker walker = Walker(Looping.Replace("ON", onExhausted, StringComparison.Ordinal));
        _values.Set("reviewer", """{"verdict":"block"}""");

        walker.Advance([new Frame(0, Round: 2), new Frame(1)], _values).ShouldBe(
            new Walk([new Frame(0, Round: 2), new Frame(2)], [new ConditionEvaluated([new Frame(0)], WorkflowWalker.UntilKind, false, 2)], stop), WalkComparer.Instance);
    }

    [Fact]
    public void At_the_cap_continue_goes_on_after_the_loop()
    {
        WorkflowWalker walker = Walker(Looping.Replace("ON", "continue", StringComparison.Ordinal));
        _values.Set("reviewer", """{"verdict":"block"}""");

        Walk walk = walker.Advance([new Frame(0, Round: 2), new Frame(1)], _values);

        walk.Stop.ShouldBe(WalkStop.Step);
        walk.Frames.ShouldBe([new Frame(1)]);
    }

    [Fact]
    public void One_more_round_runs_the_loops_first_step_in_the_round_after_and_asks_again_if_it_ends_false()
    {
        WorkflowWalker walker = Walker(Looping.Replace("ON", "ask", StringComparison.Ordinal));
        _values.Set("reviewer", """{"verdict":"block"}""");

        Walk more = walker.NextRound([new Frame(0, Round: 2), new Frame(2)], _values);
        more.ShouldBe(new Walk([new Frame(0, Round: 3), new Frame(0)], [], WalkStop.Step), WalkComparer.Instance);

        walker.Advance([new Frame(0, Round: 3), new Frame(1)], _values).Stop.ShouldBe(WalkStop.Ask);
    }

    [Fact]
    public void Leaving_an_exhausted_loop_goes_on_after_it()
    {
        WorkflowWalker walker = Walker(Looping.Replace("ON", "ask", StringComparison.Ordinal));

        walker.LeaveLoop([new Frame(0, Round: 2), new Frame(2)], _values).ShouldBe(new Walk([new Frame(1)], [], WalkStop.Step), WalkComparer.Instance);
    }

    [Fact]
    public void No_max_rounds_is_no_cap()
    {
        WorkflowWalker walker = Walker("name: Endless\nsteps:\n  - loop:\n      until: developer.done == true\n      steps:\n        - agent: developer\n");
        _values.Set("developer", """{"done":false}""");

        walker.Advance([new Frame(0, Round: 50), new Frame(0)], _values).Frames.ShouldBe([new Frame(0, Round: 51), new Frame(0)]);
    }

    [Fact]
    public void A_round_in_which_no_step_ran_is_treated_as_at_its_cap_so_a_walk_never_spins()
    {
        // As built: another round would be the same round again, since nothing it reads changed.
        WorkflowWalker walker = Walker("""
            name: Empty
            steps:
              - loop:
                  until: developer.done == true
                  steps:
                    - if: developer.go == true
                      steps:
                        - agent: developer
            """);

        Walk walk = walker.Start(_values);

        walk.Stop.ShouldBe(WalkStop.Ask);
        walk.Frames.ShouldBe([new Frame(0, Round: 1), new Frame(1)]);
        walk.Events.ShouldBe(
        [
            new ConditionEvaluated([new Frame(0, Round: 1), new Frame(0)], WorkflowWalker.IfKind, false, null),
            new StepSkipped("developer", [new Frame(0, Round: 1), new Frame(0, Branch: Branch.Then), new Frame(0)]),
            new ConditionEvaluated([new Frame(0)], WorkflowWalker.UntilKind, false, 1),
        ], WalkEventComparer.Instance);
        walker.NextRound(walk.Frames, _values).Stop.ShouldBe(WalkStop.Ask);
    }

    [Fact]
    public void A_workflow_whose_every_step_is_passed_over_ends_at_its_start()
    {
        WorkflowWalker walker = Walker("name: Nothing\ninputs:\n  mode: { default: y }\nsteps:\n  - if: inputs.mode == \"x\"\n    steps:\n      - agent: developer\n");

        walker.Start(_values).Stop.ShouldBe(WalkStop.Ended);
    }

    [Fact]
    public void A_step_is_found_numbered_and_given_its_round_and_an_unresolvable_cursor_is_refused()
    {
        WorkflowWalker walker = Walker(Branching);

        walker.Place([new Frame(1, Branch: Branch.Else), new Frame(1, Round: 3), new Frame(0)]).ShouldBe(new WorkflowPlace(PlaceKind.Step, "helper", 4, 3));
        walker.Place([new Frame(0)]).ShouldBe(new WorkflowPlace(PlaceKind.Step, "developer", 1, null));
        walker.Place([new Frame(3)]).ShouldBe(new WorkflowPlace(PlaceKind.Ended, null, null, null));
        walker.Place([new Frame(1, Branch: Branch.Else), new Frame(1, Round: 3), new Frame(1)]).ShouldBe(new WorkflowPlace(PlaceKind.Exhausted, null, null, 3));
        walker.StepCount.ShouldBe(5);

        walker.Place([]).ShouldBeNull();
        walker.Place([new Frame(4)]).ShouldBeNull();
        walker.Place([new Frame(-1)]).ShouldBeNull();
        walker.Place([new Frame(0), new Frame(0)]).ShouldBeNull();
        walker.Place([new Frame(1)]).ShouldBeNull();
        walker.Place([new Frame(1, Round: 1), new Frame(0)]).ShouldBeNull();
        walker.Place([new Frame(1, Branch: Branch.Then), new Frame(1)]).ShouldBeNull();
        walker.Place([new Frame(1, Branch: Branch.Else), new Frame(1), new Frame(0)]).ShouldBeNull();
        walker.Place([new Frame(1, Branch: Branch.Else), new Frame(1, Round: 0), new Frame(0)]).ShouldBeNull();
        walker.Place([new Frame(0, Round: 1)]).ShouldBeNull();
    }

    [Fact]
    public void A_walk_that_reaches_a_gate_stops_at_it_and_a_walk_from_the_gate_goes_on()
    {
        // Feature 0016, section 5: a gate is a step the user answers; the walker stops there and the runner asks.
        WorkflowWalker walker = Walker("""
            name: Gated
            steps:
              - loop:
                  until: brief_ok.decision == "accept"
                  max_rounds: 3
                  steps:
                    - agent: architect
                    - id: brief_ok
                      gate:
                        show: [architect.plan]
              - agent: developer
            """);

        Walk toGate = walker.Advance([new Frame(0, Round: 1), new Frame(0)], _values);
        toGate.ShouldBe(new Walk([new Frame(0, Round: 1), new Frame(1)], [], WalkStop.Gate), WalkComparer.Instance);
        walker.Place(toGate.Frames).ShouldBe(new WorkflowPlace(PlaceKind.Gate, "brief_ok", 2, 1));
        walker.GateAt(toGate.Frames)!.StepId.ShouldBe("brief_ok");
        walker.StepAt(toGate.Frames).ShouldBeNull();

        _values.Set("brief_ok", """{"decision":"revise","feedback":"Shorter."}""");
        walker.Advance(toGate.Frames, _values).Frames.ShouldBe([new Frame(0, Round: 2), new Frame(0)]);
        _values.Set("brief_ok", """{"decision":"accept","feedback":null}""");
        walker.Advance(toGate.Frames, _values).ShouldBe(
            new Walk([new Frame(1)], [new ConditionEvaluated([new Frame(0)], WorkflowWalker.UntilKind, true, 1)], WalkStop.Step), WalkComparer.Instance);
    }

    private const string OptionalCheck = """
        name: Build
        steps:
          - loop:
              until:
                all:
                  - any: [check.exit_code == 0, check is skipped]
                  - reviewer.verdict == "pass"
              max_rounds: 3
              steps:
                - agent: developer
                - id: check
                  run: project.commands.check
                  optional: true
                - if:
                    any: [check.exit_code == 0, check is skipped]
                  steps:
                    - agent: reviewer
        """;

    [Fact]
    public void An_optional_run_step_whose_command_the_project_lacks_is_skipped_with_why_and_the_walk_goes_on()
    {
        // ADR 0064, point 1: skipped exactly like a step an if passed over, so check is skipped holds for what follows.
        WorkflowWalker walker = new(WorkflowParser.Parse(Yaml, "flow.yml", OptionalCheck), new Dictionary<string, string>(StringComparer.Ordinal) { ["lint"] = "make lint" });

        Walk walk = walker.Advance([new Frame(0, Round: 1), new Frame(0)], _values);

        walk.ShouldBe(new Walk(
            [new Frame(0, Round: 1), new Frame(2, Branch: Branch.Then), new Frame(0)],
            [
                new StepSkipped("check", [new Frame(0, Round: 1), new Frame(1)], SkipReasons.NoCommand),
                new ConditionEvaluated([new Frame(0, Round: 1), new Frame(2)], WorkflowWalker.IfKind, true, null),
            ],
            WalkStop.Step), WalkComparer.Instance);
    }

    [Fact]
    public void An_optional_run_step_whose_command_the_project_has_runs()
    {
        WorkflowWalker walker = new(WorkflowParser.Parse(Yaml, "flow.yml", OptionalCheck), new Dictionary<string, string>(StringComparer.Ordinal) { ["check"] = "make test" });

        walker.Advance([new Frame(0, Round: 1), new Frame(0)], _values)
            .ShouldBe(new Walk([new Frame(0, Round: 1), new Frame(1)], [], WalkStop.Step), WalkComparer.Instance);
    }

    [Fact]
    public void A_loop_whose_optional_check_is_skipped_ends_on_the_reviewers_pass()
    {
        WorkflowWalker walker = new(WorkflowParser.Parse(Yaml, "flow.yml", OptionalCheck), new Dictionary<string, string>(StringComparer.Ordinal));
        Walk toReviewer = walker.Advance([new Frame(0, Round: 1), new Frame(0)], _values);
        _values.Set("reviewer", """{"verdict":"pass"}""");
        SkippedValues skipped = new(_values, "check");

        walker.Advance(toReviewer.Frames, skipped).ShouldBe(
            new Walk([new Frame(1)], [new ConditionEvaluated([new Frame(0)], WorkflowWalker.UntilKind, true, 1)], WalkStop.Ended), WalkComparer.Instance);
    }

    [Fact]
    public void A_run_step_that_is_not_optional_stops_the_walk_whatever_the_commands()
    {
        // Review of 697f054, Minor 1: only an optional step is skipped; the copy check fails a missing required one closed.
        WorkflowWalker walker = new(WorkflowParser.Parse(Yaml, "flow.yml", "name: A\nsteps:\n  - agent: developer\n  - id: check\n    run: project.commands.check\n"),
            new Dictionary<string, string>(StringComparer.Ordinal));

        walker.Advance([new Frame(0)], _values).ShouldBe(new Walk([new Frame(1)], [], WalkStop.Step), WalkComparer.Instance);
    }

    private static WorkflowWalker Walker(string yaml) => new(WorkflowParser.Parse(Yaml, "flow.yml", yaml));

    /// <summary>The values with one step's latest execution a skip, as the runner holds it once a walk's skip is taken.</summary>
    private sealed class SkippedValues(IWorkflowValues values, string step) : IWorkflowValues
    {
        public JsonElement? Resolve(Reference reference) => reference.Kind == ReferenceKind.Step && reference.Name == step ? null : values.Resolve(reference);

        public bool IsSkipped(string stepId) => stepId == step || values.IsSkipped(stepId);
    }

    /// <summary>Returned JSON by step id, as the runner holds the latest of each.</summary>
    private sealed class Values : IWorkflowValues
    {
        private readonly Dictionary<string, JsonElement> _outputs = new(StringComparer.Ordinal);

        public void Set(string step, string json) => _outputs[step] = JsonElement.Parse(json);

        public JsonElement? Resolve(Reference reference) =>
            reference.Kind == ReferenceKind.Step && _outputs.TryGetValue(reference.Name, out JsonElement output) ? StepMessage.Field(output, reference.Fields) : null;

        public bool IsSkipped(string stepId) => false;
    }

    private sealed class WalkEventComparer : IEqualityComparer<WalkEvent>
    {
        public static readonly WalkEventComparer Instance = new();

        public bool Equals(WalkEvent? x, WalkEvent? y) => (x, y) switch
        {
            (ConditionEvaluated a, ConditionEvaluated b) => a.Path.SequenceEqual(b.Path) && a.Kind == b.Kind && a.Result == b.Result && a.Round == b.Round,
            (StepSkipped a, StepSkipped b) => a.Step == b.Step && a.Path.SequenceEqual(b.Path) && a.Reason == b.Reason,
            _ => false,
        };

        public int GetHashCode(WalkEvent obj) => 0;
    }

    private sealed class WalkComparer : IEqualityComparer<Walk>
    {
        public static readonly WalkComparer Instance = new();

        public bool Equals(Walk? x, Walk? y) =>
            x is not null && y is not null && x.Stop == y.Stop && x.Frames.SequenceEqual(y.Frames) && x.Events.SequenceEqual(y.Events, WalkEventComparer.Instance);

        public int GetHashCode(Walk obj) => 0;
    }
}
