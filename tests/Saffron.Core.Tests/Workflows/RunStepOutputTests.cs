using System.Text.Json;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0016, section 6 and ADR 0058, point 5: a run step returns <c>{ exit_code, summary, output }</c>; the summary is Saffron's own sentence (DQ-169).</summary>
public sealed class RunStepOutputTests
{
    [Theory]
    [InlineData(0, 0.4, "Exited 0.")]
    [InlineData(2, 0.999, "Exited 2.")]
    [InlineData(1, 1.0, "Exited 1 after 1 s.")]
    [InlineData(0, 75.6, "Exited 0 after 75 s.")]
    public void The_summary_says_the_exit_and_how_long_it_ran_from_one_second(int exit, double seconds, string summary) =>
        RunStepOutput.Summary(exit, TimeSpan.FromSeconds(seconds)).ShouldBe(summary);

    [Fact]
    public void A_command_that_ran_past_its_time_has_no_exit_and_says_so() =>
        RunStepOutput.Summary(null, TimeSpan.FromMinutes(10)).ShouldBe("Timed out after 600 s.");

    [Fact]
    public void The_output_is_the_three_fields_in_order_with_their_types()
    {
        JsonElement output = RunStepOutput.Of(3, "Exited 3.", "line\n");

        output.GetRawText().ShouldBe("""{"exit_code":3,"summary":"Exited 3.","output":"line\n"}""");
        RunStepOutput.Of(null, "Timed out after 600 s.", string.Empty).GetProperty("exit_code").ValueKind.ShouldBe(JsonValueKind.Null);
        RunStepOutput.Types.ShouldBe(new Dictionary<string, string> { ["exit_code"] = "number", ["summary"] = "text", ["output"] = "text" });
    }

    // --- Feature 0026, AC-3: what an agent step is given

    [Theory]
    [InlineData("")]
    [InlineData("one line, no break")]
    [InlineData("a\nb\n")]
    public void Output_of_200_lines_or_fewer_is_given_as_it_is(string output) => RunStepOutput.ForAgent(output).ShouldBe(output);

    [Fact]
    public void Output_of_exactly_200_lines_is_given_whole() =>
        RunStepOutput.ForAgent(Lines(1, 200)).ShouldBe(Lines(1, 200));

    [Fact]
    public void Output_of_201_lines_leaves_the_first_out_and_says_so() =>
        RunStepOutput.ForAgent(Lines(1, 201)).ShouldBe("(1 earlier lines left out)\n" + Lines(2, 201));

    [Fact]
    public void A_last_line_with_no_break_counts_as_a_line() =>
        RunStepOutput.ForAgent(Lines(1, 200) + "tail").ShouldBe("(1 earlier lines left out)\n" + Lines(2, 200) + "tail");

    private static string Lines(int first, int last) => string.Concat(Enumerable.Range(first, last - first + 1).Select(line => "line " + line + "\n"));
}
