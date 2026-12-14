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
}
