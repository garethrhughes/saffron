using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0051, AC-15: a loop whose condition is met runs its check once more first, while some project hasn't passed on the files as they are.</summary>
public sealed class CheckAgainWalkerTests
{
    private const string Loop = """
        steps:
          - agent: first
          - loop:
              until: tests.exit_code == 0
              max_rounds: 2
              on_exhausted: ON
              steps:
                - agent: developer
                - id: tests
                  run: project.commands.check
                - agent: reviewer
          - agent: closer
        """;

    private static readonly YamlDotNetReader Yaml = new();
    private static readonly IReadOnlyDictionary<string, string> Commands = new Dictionary<string, string> { ["check"] = "make", ["test"] = "make test" };

    private readonly Values _values = new() { IsCheckOwed = true };

    private static ConditionEvaluated Until(Walk walk) => walk.Events.OfType<ConditionEvaluated>().Last(condition => condition.Kind == WorkflowWalker.UntilKind);

    [Fact]
    public void It_goes_back_to_the_check_in_the_same_round_and_says_so_on_the_condition()
    {
        WorkflowWalker walker = Walker(Loop);
        _values.Ran("tests", 1, """{"exit_code":0}""");

        Walk walk = walker.Advance([new(1, 1), new(2)], _values);

        (walk.Stop, walk.CheckAgain).ShouldBe((WalkStop.Step, true));
        walk.Frames.ShouldBe([new(1, 1), new(1)]);
        (Until(walk).Result, Until(walk).Round, Until(walk).Ended).ShouldBe((true, 1, null));
    }

    [Fact]
    public void After_it_the_steps_after_the_check_are_passed_and_the_condition_is_read_again()
    {
        WorkflowWalker walker = Walker(Loop);
        _values.Ran("tests", 1, """{"exit_code":0}""");

        // Still owed: it wrote a file as it ran. It isn't run a third time.
        Walk held = walker.AfterCheckAgain([new(1, 1), new(1)], _values);
        (held.Stop, held.CheckAgain).ShouldBe((WalkStop.Step, false));
        held.Frames.ShouldBe([new(2)]);

        _values.Ran("tests", 1, """{"exit_code":1}""");
        Walk failed = walker.AfterCheckAgain([new(1, 1), new(1)], _values);
        failed.Frames.ShouldBe([new(1, 2), new(0)]);
        Until(failed).Result.ShouldBeFalse();
    }

    [Theory]
    [InlineData("ask", WalkStop.Ask)]
    [InlineData("fail", WalkStop.Fail)]
    [InlineData("continue", WalkStop.Step)]
    public void It_runs_in_the_last_round_too_and_a_failure_there_ends_the_loop_as_its_rounds_do(string onExhausted, WalkStop stop)
    {
        WorkflowWalker walker = Walker(Loop, onExhausted);
        _values.Ran("tests", 2, """{"exit_code":0}""");
        walker.Advance([new(1, 2), new(2)], _values).CheckAgain.ShouldBeTrue();

        _values.Ran("tests", 2, """{"exit_code":1}""");
        Walk walk = walker.AfterCheckAgain([new(1, 2), new(1)], _values);
        (walk.Stop, walk.CheckAgain, walk.Ended).ShouldBe((stop, false, LoopEndReason.Rounds));
    }

    [Fact]
    public void A_later_round_whose_condition_is_met_runs_it_again()
    {
        WorkflowWalker walker = Walker(Loop);
        _values.Ran("tests", 1, """{"exit_code":1}""");
        walker.AfterCheckAgain([new(1, 1), new(1)], _values).Frames.ShouldBe([new(1, 2), new(0)]);

        _values.Ran("tests", 2, """{"exit_code":0}""");
        walker.Advance([new(1, 2), new(2)], _values).CheckAgain.ShouldBeTrue();
    }

    [Fact]
    public void A_loop_with_nothing_owed_with_no_check_or_not_met_ends_as_before()
    {
        _values.Ran("tests", 1, """{"exit_code":0}""");
        _values.IsCheckOwed = false;
        Walk whole = Walker(Loop).Advance([new(1, 1), new(2)], _values);
        whole.Frames.ShouldBe([new(2)]);
        Until(whole).CheckPassedOver.ShouldBeNull();

        _values.IsCheckOwed = true;
        Walk other = Walker(Loop.Replace("project.commands.check", "project.commands.test", StringComparison.Ordinal)).Advance([new(1, 1), new(2)], _values);
        other.Frames.ShouldBe([new(2)]);
        (Until(other).CheckAgain, Until(other).CheckPassedOver).ShouldBe((false, null));

        _values.Ran("tests", 2, """{"exit_code":1}""");
        Walk ranOut = Walker(Loop, "continue").Advance([new(1, 2), new(2)], _values);
        (ranOut.CheckAgain, ranOut.Ended).ShouldBe((false, LoopEndReason.Rounds));
    }

    /// <summary>A loop that an agent's blocked ends has no such run, also when its condition is met.</summary>
    [Fact]
    public void A_blocked_round_has_none()
    {
        _values.Ran("tests", 1, """{"exit_code":0}""");
        _values.Ran("reviewer", 1, """{"blocked":"No key."}""");

        Walk atOnce = Walker(Loop).Advance([new(1, 1), new(2)], _values);
        (atOnce.Stop, atOnce.CheckAgain, atOnce.Ended).ShouldBe((WalkStop.Ask, false, LoopEndReason.Blocked));

        _values.BlockedRoundChanged = true;
        Walk atTheEnd = Walker(Loop).Advance([new(1, 1), new(2)], _values);
        (atTheEnd.Stop, atTheEnd.CheckAgain, Until(atTheEnd).Met).ShouldBe((WalkStop.Ask, false, true));
    }

    [Fact]
    public void Of_two_checks_the_one_that_ran_last_runs_again()
    {
        const string Two = """
            steps:
              - loop:
                  until: developer.ok == true
                  steps:
                    - agent: developer
                    - if: developer.ok == true
                      steps:
                        - agent: reviewer
                        - id: inner
                          run: project.commands.check
                      else:
                        - id: other
                          run: project.commands.check
                    - id: plain
                      run: project.commands.check
            """;
        _values.Ran("developer", 1, """{"ok":true}""");
        _values.Ran("plain", 1, """{"exit_code":0}""");
        _values.Ran("inner", 1, """{"exit_code":0}""");
        _values.Skipped.Add("other");

        Walk walk = Walker(Two).Advance([new(0, 1), new(2)], _values);

        walk.CheckAgain.ShouldBeTrue();
        walk.Frames.ShouldBe([new(0, 1), new(1, Branch: Branch.Then), new(1)]);
        Walk after = Walker(Two).AfterCheckAgain(walk.Frames, _values);
        after.Stop.ShouldBe(WalkStop.Ended);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_check_the_round_passed_over_or_did_not_come_to_does_not_run_and_is_named(bool skipped)
    {
        const string Inside = """
            steps:
              - loop:
                  until: developer.ok == true
                  steps:
                    - agent: developer
                    - if: developer.ok == false
                      steps:
                        - id: tests
                          run: project.commands.check
                    - agent: reviewer
              - agent: closer
            """;
        _values.Ran("developer", 2, """{"ok":true}""");
        _values.Ran("tests", skipped ? 2 : 1, """{"exit_code":0}""");
        if (skipped)
        {
            // By an earlier walk. Its last result can be of a round of this number, of the loop as an outer one began it before.
            _values.Skipped.Add("tests");
        }

        Walk walk = Walker(Inside).Advance([new(0, 2), new(2)], _values);

        (walk.Stop, walk.CheckAgain, Until(walk).CheckPassedOver).ShouldBe((WalkStop.Step, false, "tests"));
        walk.Frames.ShouldBe([new(1)]);
    }

    [Fact]
    public void It_belongs_to_the_innermost_loop_that_holds_the_check()
    {
        const string Nested = """
            steps:
              - loop:
                  until: reviewer.ok == true
                  steps:
                    - loop:
                        until: tests.exit_code == 0
                        steps:
                          - agent: developer
                          - id: tests
                            run: project.commands.check
                    - agent: reviewer
            """;
        _values.Ran("tests", 1, """{"exit_code":0}""");
        _values.Ran("reviewer", 1, """{"ok":true}""");
        WorkflowWalker walker = Walker(Nested);

        walker.Advance([new(0, 1), new(0, 1), new(1)], _values).Frames.ShouldBe([new(0, 1), new(0, 1), new(1)]);
        walker.AfterCheckAgain([new(0, 1), new(0, 1), new(1)], _values).Frames.ShouldBe([new(0, 1), new(1)]);

        // The outer one ends with no run of a check that isn't its own.
        Walk outer = walker.Advance([new(0, 1), new(1)], _values);
        (outer.Stop, Until(outer).CheckPassedOver).ShouldBe((WalkStop.Ended, null));
    }

    /// <summary>The inner loop's check ran again, and both loops end with it: the outer one's own, which isn't that one, still runs again.</summary>
    [Fact]
    public void An_outer_loop_that_ends_in_the_same_walk_runs_its_own_check_again()
    {
        const string Nested = """
            steps:
              - loop:
                  until: outside.exit_code == 0
                  steps:
                    - id: outside
                      run: project.commands.check
                    - loop:
                        until: tests.exit_code == 0
                        steps:
                          - agent: developer
                          - id: tests
                            run: project.commands.check
            """;
        _values.Ran("tests", 1, """{"exit_code":0}""");
        _values.Ran("outside", 1, """{"exit_code":0}""");

        Walk walk = Walker(Nested).AfterCheckAgain([new(0, 1), new(1, 1), new(1)], _values);

        walk.CheckAgain.ShouldBeTrue();
        walk.Frames.ShouldBe([new(0, 1), new(0)]);
        walk.Events.OfType<ConditionEvaluated>().Select(condition => condition.CheckAgain).ShouldBe([false, true]);
    }

    [Fact]
    public void Only_a_check_in_a_loop_can_be_at_the_cursor_of_one_that_runs_again()
    {
        WorkflowWalker walker = Walker("steps:\n  - id: alone\n    run: project.commands.check\n  - loop:\n      until: a.ok == true\n      steps:\n        - agent: a\n        - run: make\n          id: own\n        - id: tests\n          run: project.commands.check\n");

        walker.IsCheckInLoop([new(0)]).ShouldBeFalse();
        walker.IsCheckInLoop([new(1, 1), new(0)]).ShouldBeFalse();
        walker.IsCheckInLoop([new(1, 1), new(1)]).ShouldBeFalse();
        walker.IsCheckInLoop([new(1, 1), new(3)]).ShouldBeFalse();
        walker.IsCheckInLoop([new(1, 1), new(2)]).ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => walker.AfterCheckAgain([new(0)], _values));
    }

    private static WorkflowWalker Walker(string steps, string onExhausted = "ask") =>
        new(WorkflowParser.Parse(Yaml, "flow.yml", "name: Flow\n" + steps.Replace("ON", onExhausted, StringComparison.Ordinal)), Commands);

    private sealed class Values : IWorkflowValues
    {
        private readonly Dictionary<string, JsonElement> _outputs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _rounds = new(StringComparer.Ordinal);
        private readonly List<string> _order = [];

        public HashSet<string> Skipped { get; } = new(StringComparer.Ordinal);

        public bool IsCheckOwed { get; set; }

        public bool BlockedRoundChanged { get; set; }

        public void Ran(string step, int round, string json)
        {
            _outputs[step] = JsonElement.Parse(json);
            _rounds[step] = round;
            _order.Add(step);
        }

        public JsonElement? Resolve(Reference reference) =>
            reference.Kind == ReferenceKind.Step && !IsSkipped(reference.Name) && _outputs.TryGetValue(reference.Name, out JsonElement output) ? StepMessage.Field(output, reference.Fields) : null;

        public bool IsSkipped(string stepId) => Skipped.Contains(stepId);

        public int? RoundOf(string stepId) => _rounds.TryGetValue(stepId, out int round) ? round : null;

        public int CheckOrder(string stepId) => _order.LastIndexOf(stepId);
    }
}
