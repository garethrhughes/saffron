using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0013, section 2.3: each form of condition, each literal, and the malformed ones.</summary>
public sealed class ConditionParserTests
{
    private static Reference Step(string id, params string[] fields) => new(ReferenceKind.Step, id, fields);

    [Fact]
    public void A_step_id_with_a_trailing_line_break_is_not_a_step_id()
    {
        // Infosec I-B, third re-review of 4a: .NET's $ matches before a final line break; the name patterns end at \z.
        References.StepIdPattern().IsMatch("developer\n").ShouldBeFalse();
    }

    [Fact]
    public void A_field_name_with_a_trailing_line_break_is_not_a_field_name()
    {
        References.FieldPattern().IsMatch("summary\n").ShouldBeFalse();
    }

    [Theory]
    [InlineData("reviewer.verdict == \"pass\"", CompareOp.Equal, LiteralKind.Text, "pass")]
    [InlineData("reviewer.verdict != \"block\"", CompareOp.NotEqual, LiteralKind.Text, "block")]
    [InlineData("reviewer.count > 2", CompareOp.Greater, LiteralKind.Number, "2")]
    [InlineData("reviewer.count < -1.5", CompareOp.Less, LiteralKind.Number, "-1.5")]
    [InlineData("reviewer.count >= 0", CompareOp.GreaterOrEqual, LiteralKind.Number, "0")]
    [InlineData("reviewer.count <= 10", CompareOp.LessOrEqual, LiteralKind.Number, "10")]
    [InlineData("reviewer.ok == true", CompareOp.Equal, LiteralKind.Boolean, "true")]
    [InlineData("reviewer.ok==false", CompareOp.Equal, LiteralKind.Boolean, "false")]
    [InlineData("reviewer.note == null", CompareOp.Equal, LiteralKind.Null, "null")]
    public void A_comparison_parses(string text, CompareOp op, LiteralKind kind, string value)
    {
        ConditionParser.Parse(text).ShouldBe(new CompareCondition(text.StartsWith("reviewer.ok", StringComparison.Ordinal)
            ? Step("reviewer", "ok")
            : text.StartsWith("reviewer.note", StringComparison.Ordinal) ? Step("reviewer", "note")
            : text.StartsWith("reviewer.verdict", StringComparison.Ordinal) ? Step("reviewer", "verdict") : Step("reviewer", "count"),
            op, new Literal(kind, value)));
    }

    [Fact]
    public void A_string_escapes_its_quote_and_backslash_only()
    {
        ConditionParser.Parse("a.b == \"say \\\"hi\\\" \\\\ there\"").ShouldBeOfType<CompareCondition>().Value.Text.ShouldBe("say \"hi\" \\ there");
        Should.Throw<FormatException>(() => ConditionParser.Parse("a.b == \"\\n\"")).Message.ShouldContain("escape only");
    }

    [Fact]
    public void In_skipped_inputs_and_nested_fields_parse()
    {
        InCondition among = ConditionParser.Parse("infosec.verdict in [\"approved\", \"approved_with_exception\"]").ShouldBeOfType<InCondition>();
        among.Reference.ShouldBe(Step("infosec", "verdict"));
        among.Values.ShouldBe([new Literal(LiteralKind.Text, "approved"), new Literal(LiteralKind.Text, "approved_with_exception")]);

        ConditionParser.Parse("infosec is skipped").ShouldBe(new SkippedCondition("infosec"));
        ConditionParser.Parse("inputs.mode == \"fast\"").ShouldBeOfType<CompareCondition>().Reference.ShouldBe(new Reference(ReferenceKind.Input, "mode", []));
        ConditionParser.Parse("brief_ok.result.score >= 3").ShouldBeOfType<CompareCondition>().Reference.ShouldBe(Step("brief_ok", "result", "score"));
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("\"x\" == a.b", "starts with a reference")]
    [InlineData("reviewer", "is not a reference")]
    [InlineData("reviewer.verdict", "is not followed by")]
    [InlineData("reviewer.verdict =", "= is not an operator")]
    [InlineData("reviewer.verdict == ", "no value after it")]
    [InlineData("reviewer.verdict == pass", "pass is not a value")]
    [InlineData("reviewer.verdict == \"pass", "no closing double quote")]
    [InlineData("reviewer.verdict == \"a\" and b.c == 1", "has more after its value")]
    [InlineData("reviewer.verdict in \"pass\"", "list of values in [ and ]")]
    [InlineData("reviewer.verdict in []", "The list after in is empty.")]
    [InlineData("reviewer.verdict in [\"a\" \"b\"]", "separated by commas")]
    [InlineData("reviewer.verdict in [\"a\",]", "ends with a comma")]
    [InlineData("reviewer.verdict is done", "is not ==")]
    [InlineData("reviewer.x is skipped", "names a step id, without a field")]
    [InlineData("thread.task == \"x\"", "cannot be compared")]
    [InlineData("thread.title == \"x\"", "thread.task or thread.diff")]
    [InlineData("a.b.c.d.e == 1", "more than 3 fields")]
    [InlineData("a.Bad == 1", "B is not part of a condition")]
    [InlineData("a.b == 1 ; rm", "; is not part of a condition")]
    [InlineData("a.b == 1.2.3", "1.2.3 is not a number")]
    [InlineData("a.b == \"appro\u202Eved\"", "draws as nothing or moves its neighbours")]
    [InlineData("a.b in [\"ok\", \"appro\u200Bved\"]", "draws as nothing or moves its neighbours")]
    public void A_malformed_condition_says_why(string text, string reason)
    {
        Should.Throw<FormatException>(() => ConditionParser.Parse(text)).Message.ShouldContain(reason);
    }

    [Fact]
    public void Length_and_list_size_are_capped()
    {
        Should.Throw<FormatException>(() => ConditionParser.Parse("a.b == \"" + new string('x', ConditionParser.MaxLength) + "\"")).Message.ShouldContain("longer than 1,000");
        string list = string.Join(", ", Enumerable.Range(0, ConditionParser.MaxInValues + 1).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Should.Throw<FormatException>(() => ConditionParser.Parse($"a.b in [{list}]")).Message.ShouldContain("more than 32 values");
    }
}
