using System.Text.Json;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0016, section 1 and AC-1: every operator over the latest returned JSON, nulls, skips, nesting and inputs (ADR 0058, point 2).</summary>
public sealed class ConditionEvaluatorTests
{
    private static readonly Values Outputs = new(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["reviewer"] = """{"verdict":"pass","count":2,"ratio":1.0,"tiny":1e-30,"ok":true,"note":null,"list":["a"],"result":{"inner":{"score":3}}}""",
            ["check"] = """{"exit_code":0}""",
        },
        skipped: ["infosec"],
        inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["mode"] = "fast" });

    [Theory]
    [InlineData("reviewer.verdict == \"pass\"", true)]
    [InlineData("reviewer.verdict == \"Pass\"", false)]
    [InlineData("reviewer.verdict != \"block\"", true)]
    [InlineData("reviewer.verdict != \"pass\"", false)]
    [InlineData("reviewer.count == 2", true)]
    [InlineData("reviewer.count == 2.0", true)]
    [InlineData("reviewer.ratio == 1", true)]
    [InlineData("reviewer.tiny == 0", false)]
    [InlineData("reviewer.count == \"2\"", false)]
    [InlineData("reviewer.count != \"2\"", true)]
    [InlineData("reviewer.ok == true", true)]
    [InlineData("reviewer.ok == false", false)]
    [InlineData("reviewer.ok == \"true\"", false)]
    [InlineData("check.exit_code == 0", true)]
    [InlineData("check.exit_code != 0", false)]
    public void Equality_is_by_json_value(string condition, bool expected) => Evaluate(condition).ShouldBe(expected);

    [Theory]
    [InlineData("reviewer.count > 1", true)]
    [InlineData("reviewer.count > 2", false)]
    [InlineData("reviewer.count >= 2", true)]
    [InlineData("reviewer.count < 2.5", true)]
    [InlineData("reviewer.count <= 1.99", false)]
    [InlineData("reviewer.count < -1", false)]
    [InlineData("reviewer.verdict > 1", false)]
    [InlineData("reviewer.verdict < 1", false)]
    [InlineData("reviewer.ok >= 0", false)]
    [InlineData("reviewer.tiny > 0", true)]
    [InlineData("reviewer.tiny <= 0", false)]
    [InlineData("reviewer.tiny < 0.000001", true)]
    public void The_four_orderings_compare_numbers_only_and_a_string_compared_is_false(string condition, bool expected) => Evaluate(condition).ShouldBe(expected);

    [Theory]
    [InlineData("reviewer.verdict in [\"pass\", \"pass_with_comments\"]", true)]
    [InlineData("reviewer.verdict in [\"block\"]", false)]
    [InlineData("reviewer.count in [1, 2.0]", true)]
    [InlineData("reviewer.note in [null]", true)]
    [InlineData("never.field in [\"x\", null]", true)]
    [InlineData("never.field in [\"x\"]", false)]
    public void In_is_equality_with_any_value(string condition, bool expected) => Evaluate(condition).ShouldBe(expected);

    [Theory]
    [InlineData("never.field == null", true)]
    [InlineData("never.field != null", false)]
    [InlineData("never.field == \"x\"", false)]
    [InlineData("never.field != \"x\"", false)]
    [InlineData("never.field > 0", false)]
    [InlineData("never.field <= 0", false)]
    [InlineData("infosec.verdict == null", true)]
    [InlineData("infosec.verdict != \"x\"", false)]
    [InlineData("reviewer.note == null", true)]
    [InlineData("reviewer.missing == null", true)]
    [InlineData("reviewer.verdict.deeper == null", true)]
    [InlineData("reviewer.verdict == null", false)]
    [InlineData("reviewer.verdict != null", true)]
    public void A_step_that_never_ran_or_was_skipped_or_a_missing_field_is_null(string condition, bool expected) => Evaluate(condition).ShouldBe(expected);

    [Theory]
    [InlineData("infosec is skipped", true)]
    [InlineData("reviewer is skipped", false)]
    [InlineData("never is skipped", false)]
    public void Is_skipped_is_true_when_the_latest_execution_is_a_skip(string condition, bool expected) => Evaluate(condition).ShouldBe(expected);

    [Theory]
    [InlineData("reviewer.result.inner.score >= 3", true)]
    [InlineData("reviewer.result.inner.score > 3", false)]
    [InlineData("reviewer.list == \"a\"", false)]
    [InlineData("inputs.mode == \"fast\"", true)]
    [InlineData("inputs.mode == \"slow\"", false)]
    [InlineData("inputs.other == null", true)]
    public void Nested_fields_and_inputs_are_read(string condition, bool expected) => Evaluate(condition).ShouldBe(expected);

    [Fact]
    public void All_is_true_only_when_every_part_is()
    {
        ConditionEvaluator.Evaluate(new AllCondition([Parse("check.exit_code == 0"), Parse("reviewer.verdict == \"pass\"")]), Outputs).ShouldBeTrue();
        ConditionEvaluator.Evaluate(new AllCondition([Parse("check.exit_code == 0"), Parse("reviewer.verdict == \"block\"")]), Outputs).ShouldBeFalse();
    }

    [Fact]
    public void Any_is_true_when_one_part_is_and_nests_inside_all()
    {
        ConditionEvaluator.Evaluate(new AnyCondition([Parse("check.exit_code == 1"), Parse("reviewer.verdict == \"pass\"")]), Outputs).ShouldBeTrue();
        ConditionEvaluator.Evaluate(new AnyCondition([Parse("check.exit_code == 1"), Parse("reviewer.verdict == \"block\"")]), Outputs).ShouldBeFalse();
        ConditionEvaluator.Evaluate(
            new AllCondition([Parse("infosec is skipped"), new AnyCondition([Parse("check.exit_code == 1"), Parse("reviewer.count >= 2")])]), Outputs).ShouldBeTrue();
    }

    private static bool Evaluate(string condition) => ConditionEvaluator.Evaluate(Parse(condition), Outputs);

    private static Condition Parse(string condition) => ConditionParser.Parse(condition);

    /// <summary>Returned JSON by step id, the steps whose latest execution is a skip, and inputs, as the runner holds them.</summary>
    private sealed class Values(IReadOnlyDictionary<string, string> outputs, IReadOnlyList<string> skipped, IReadOnlyDictionary<string, string> inputs) : IWorkflowValues
    {
        public JsonElement? Resolve(Reference reference) => reference.Kind switch
        {
            ReferenceKind.Input => inputs.TryGetValue(reference.Name, out string? text) ? JsonSerializer.SerializeToElement(text) : null,
            ReferenceKind.Step when outputs.TryGetValue(reference.Name, out string? json) => StepMessage.Field(JsonElement.Parse(json), reference.Fields),
            _ => null,
        };

        public bool IsSkipped(string stepId) => skipped.Contains(stepId);
    }
}
