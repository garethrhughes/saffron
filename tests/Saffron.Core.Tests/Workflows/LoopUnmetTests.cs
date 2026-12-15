using System.Text.Json;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>
/// Feature 0028, round 2 (infosec I-1): the step of a loop's condition that is not met, so the rounds card can say whether a
/// check failed, an agent (infosec, say) did not approve, or a sign-off was not given.
/// </summary>
public sealed class LoopUnmetTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private const string Flow = """
        name: Flow
        steps:
          - loop:
              until:
                all:
                  - any: [check.exit_code == 0, check is skipped]
                  - reviewer.verdict in ["pass", "pass_with_comments"]
              steps:
                - agent: developer
                - id: check
                  run: make test
                - agent: reviewer
        """;

    private static Condition Until => ((LoopBlock)WorkflowParser.Parse(Yaml, "flow.yml", Flow).Steps[0]).Until;

    [Fact]
    public void A_failing_check_is_the_part_not_met()
    {
        Values values = new() { ["check"] = """{"exit_code":1}""", ["reviewer"] = """{"verdict":"pass"}""" };

        LoopUnmet.StepOf(Until, values).ShouldBe("check");
    }

    [Fact]
    public void A_reviewer_that_did_not_pass_is_the_part_not_met_when_the_check_passed()
    {
        Values values = new() { ["check"] = """{"exit_code":0}""", ["reviewer"] = """{"verdict":"fail"}""" };

        LoopUnmet.StepOf(Until, values).ShouldBe("reviewer");
    }

    [Fact]
    public void A_condition_that_is_met_has_no_part_not_met()
    {
        Values values = new() { ["check"] = """{"exit_code":0}""", ["reviewer"] = """{"verdict":"pass"}""" };

        LoopUnmet.StepOf(Until, values).ShouldBeNull();
    }

    private sealed class Values : Dictionary<string, string>, IWorkflowValues
    {
        public JsonElement? Resolve(Reference reference) =>
            reference.Kind == ReferenceKind.Step && TryGetValue(reference.Name, out string? json) ? StepMessage.Field(JsonElement.Parse(json), reference.Fields) : null;

        public bool IsSkipped(string stepId) => false;
    }
}
