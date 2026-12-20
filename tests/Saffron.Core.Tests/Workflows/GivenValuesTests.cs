using Saffron.Core.Threads;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0026, round 3 (reviewer suggestion): the passed-over mark names the loop its round is of.</summary>
public sealed class GivenValuesTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private const string Nested = """
        name: Nested
        steps:
          - loop:
              until: reviewer.verdict == "pass"
              max_rounds: 3
              steps:
                - if: reviewer.verdict == "again"
                  steps:
                    - agent: planner
                - agent: reviewer
                - loop:
                    until: checker.verdict == "pass"
                    max_rounds: 2
                    steps:
                      - agent: fixer
                      - agent: checker
          - agent: writer
        """;

    private static WorkflowDefinition Definition() => WorkflowParser.Parse(Yaml, "flow.yml", Nested);

    [Fact]
    public void A_step_in_a_loop_inside_a_loop_is_of_the_inner_loop_named_by_its_first_step()
    {
        GivenValues.LoopOf(Definition(), "checker").ShouldBe("fixer");
    }

    [Fact]
    public void A_loop_whose_first_step_has_no_id_is_called_the_loop()
    {
        GivenValues.LoopOf(Definition(), "reviewer").ShouldBe(GivenValues.UnnamedLoop);
    }

    [Fact]
    public void A_step_inside_an_if_is_of_the_loop_around_the_if()
    {
        GivenValues.LoopOf(Definition(), "planner").ShouldBe(GivenValues.UnnamedLoop);
    }

    [Fact]
    public void The_mark_names_the_round_and_the_loop()
    {
        GivenValues.PassedOverMark(3, "fixer").ShouldBe("(from round 3 of fixer; passed over since)");
    }

    [Fact]
    public void A_value_from_outside_any_round_is_marked_as_from_an_earlier_run()
    {
        GivenValues.PassedOverMark(null, "fixer").ShouldBe(GivenValues.PassedOverOutsideARound);
    }

    // --- Feature 0034, AC-11: in a loop inside a loop the mark gives every round, innermost first (DQ-241, provisional)

    [Fact]
    public void A_step_in_a_loop_inside_a_loop_is_in_both_loops_innermost_first()
    {
        GivenValues.LoopsOf(Definition(), "checker").ShouldBe(["fixer", GivenValues.UnnamedLoop]);
    }

    [Fact]
    public void A_step_outside_every_loop_is_in_none()
    {
        GivenValues.LoopsOf(Definition(), "writer").ShouldBeEmpty();
    }

    [Fact]
    public void The_mark_of_a_round_inside_another_names_both_rounds()
    {
        GivenValues.PassedOverMark([2, 1], ["Review", "Build"]).ShouldBe("(from round 2 of Review, in round 1 of Build; passed over since)");
    }

    [Fact]
    public void The_mark_of_a_round_three_loops_deep_names_every_round_outermost_last()
    {
        GivenValues.PassedOverMark([2, 1, 3], ["fix", "review", "release"])
            .ShouldBe("(from round 2 of fix, in round 1 of review, in round 3 of release; passed over since)");
    }

    [Fact]
    public void The_mark_of_one_loop_is_unchanged()
    {
        GivenValues.PassedOverMark([3], ["fixer"]).ShouldBe("(from round 3 of fixer; passed over since)");
    }

    [Fact]
    public void A_value_from_no_round_is_marked_as_from_an_earlier_run()
    {
        GivenValues.PassedOverMark([], []).ShouldBe(GivenValues.PassedOverOutsideARound);
    }

    [Fact]
    public void A_round_whose_loop_is_not_known_is_of_the_loop()
    {
        GivenValues.PassedOverMark([2, 1], ["fixer"]).ShouldBe("(from round 2 of fixer, in round 1 of the loop; passed over since)");
    }

    // --- Feature 0034, AC-11 (review of D1, item 1): the rounds a step_started says its step ran in

    [Fact]
    public void A_start_written_without_frames_gives_its_innermost_round_alone()
    {
        GivenValues.RoundsOf(new StepStartedPayload("developer", "m", "run-1", Step: "developer", Round: 2)).ShouldBe([2]);
    }

    [Fact]
    public void A_start_written_without_frames_or_a_round_gives_no_round()
    {
        GivenValues.RoundsOf(new StepStartedPayload("developer", "m", "run-1", Step: "developer")).ShouldBeEmpty();
    }

    [Fact]
    public void A_start_in_a_loop_inside_a_loop_gives_both_rounds_innermost_first()
    {
        StepStartedPayload started = new("developer", "m", "run-1", Step: "developer", Round: 3,
            Frames: [new CursorFrame(0, Round: 1), new CursorFrame(0, Branch: "then"), new CursorFrame(1, Round: 3), new CursorFrame(0)]);

        GivenValues.RoundsOf(started).ShouldBe([3, 1]);
    }
}
