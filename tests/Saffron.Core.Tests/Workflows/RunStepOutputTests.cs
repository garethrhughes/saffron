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
    public void The_output_is_its_fields_in_order_with_their_types()
    {
        JsonElement output = RunStepOutput.Of(3, "Exited 3.", "line\n");

        // Feature 0028, AC-2: the failing tests it names follow, and whether any were recognised.
        output.GetRawText().ShouldBe("""{"exit_code":3,"summary":"Exited 3.","output":"line\n","failures":[],"failures_known":false}""");
        RunStepOutput.Of(null, "Timed out after 600 s.", string.Empty).GetProperty("exit_code").ValueKind.ShouldBe(JsonValueKind.Null);
        RunStepOutput.Types.ShouldBe(new Dictionary<string, string>
        {
            ["exit_code"] = "number",
            ["summary"] = "text",
            ["output"] = "text",
            ["failures"] = "list",
            ["failures_known"] = "boolean",
        });
    }

    // --- Feature 0028, AC-2 and AC-3: failures, and a check judged against a baseline

    private const string TwoFail = "--- FAIL: TestA (0.00s)\n--- FAIL: TestB (0.00s)\nFAIL\nFAIL\tdemo\t0.01s\n";

    private const string FailB = "--- FAIL: TestB (0.00s)\nFAIL\nFAIL\tdemo\t0.01s\n";

    private const string FailA = "--- FAIL: TestA (0.00s)\nFAIL\nFAIL\tdemo\t0.01s\n";

    [Fact]
    public void A_run_step_names_the_failing_tests_its_output_gives()
    {
        JsonElement output = RunStepOutput.Of(1, "Exited 1.", TwoFail);

        Names(output, "failures").ShouldBe(["demo TestA", "demo TestB"]);
        output.GetProperty("failures_known").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public void An_exit_code_of_0_has_no_failures_and_knows_it()
    {
        JsonElement output = RunStepOutput.Of(0, "Exited 0.", "ok\n");

        Names(output, "failures").ShouldBeEmpty();
        output.GetProperty("failures_known").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public void Failures_that_were_all_in_the_baseline_pass_as_new_exit_code_0()
    {
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", TwoFail);
        JsonElement output = RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", FailB), baseline);

        output.GetProperty("new_exit_code").GetInt32().ShouldBe(0);
        Names(output, "baseline_failures").ShouldBe(["demo TestA", "demo TestB"]);
        Names(output, "new_failures").ShouldBeEmpty();
    }

    [Fact]
    public void A_failure_not_in_the_baseline_keeps_the_commands_own_exit_code()
    {
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", FailA);
        JsonElement output = RunStepOutput.WithBaseline(RunStepOutput.Of(2, "Exited 2.", TwoFail), baseline);

        output.GetProperty("new_exit_code").GetInt32().ShouldBe(2);
        Names(output, "new_failures").ShouldBe(["demo TestB"]);
    }

    [Fact]
    public void Failures_Saffron_cannot_read_on_either_side_never_pass()
    {
        JsonElement unread = RunStepOutput.Of(1, "Exited 1.", "error: something\n");
        JsonElement known = RunStepOutput.Of(1, "Exited 1.", TwoFail);

        RunStepOutput.WithBaseline(unread, known).GetProperty("new_exit_code").GetInt32().ShouldBe(1);
        RunStepOutput.WithBaseline(known, unread).GetProperty("new_exit_code").GetInt32().ShouldBe(1);
    }

    [Fact]
    public void A_baseline_that_did_not_run_judges_by_the_commands_own_exit_code()
    {
        JsonElement output = RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", TwoFail), baseline: null);

        output.GetProperty("new_exit_code").GetInt32().ShouldBe(1);
        Names(output, "baseline_failures").ShouldBeEmpty();
        Names(output, "new_failures").ShouldBe(["demo TestA", "demo TestB"]);
    }

    [Fact]
    public void A_timeout_is_never_new_exit_code_0()
    {
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", TwoFail);

        RunStepOutput.WithBaseline(RunStepOutput.Of(null, "Timed out after 600 s.", TwoFail), baseline).GetProperty("new_exit_code").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void A_passing_check_is_new_exit_code_0()
    {
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", TwoFail);

        RunStepOutput.WithBaseline(RunStepOutput.Of(0, "Exited 0.", "ok\n"), baseline).GetProperty("new_exit_code").GetInt32().ShouldBe(0);
    }

    [Fact]
    public void A_baseline_adds_its_three_fields_after_the_others()
    {
        JsonElement output = RunStepOutput.WithBaseline(RunStepOutput.Of(0, "Exited 0.", string.Empty), baseline: null);

        output.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["exit_code", "summary", "output", "failures", "failures_known", "baseline_failures", "new_failures", "new_exit_code"]);
        RunStepOutput.BaselineTypes.Keys.ShouldBe(["exit_code", "summary", "output", "failures", "failures_known", "baseline_failures", "new_failures", "new_exit_code"]);
    }

    [Fact]
    public void A_stored_run_output_from_before_failures_reads_as_failures_unknown()
    {
        JsonElement old = JsonElement.Parse("""{"exit_code":1,"summary":"Exited 1.","output":"--- FAIL: TestA (0.00s)\nFAIL\nFAIL\tdemo\t0.01s\n"}""");

        RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", FailA), old).GetProperty("new_exit_code").GetInt32().ShouldBe(1);
    }

    // --- Issue #60 (ADR 0069, amendment 3): a check that may not have run to its end is never judged as 0

    [Theory]
    [InlineData(124)]
    [InlineData(125)]
    [InlineData(126)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(137)]
    [InlineData(139)]
    [InlineData(143)]
    [InlineData(255)]
    public void An_exit_code_no_runner_uses_for_a_failed_test_is_never_judged_as_0(int exitCode)
    {
        // The issue's live cases: pytest reports its known failure and count, then the shell or a later stage is killed (137),
        // pytest itself crashes as it exits (139), or timeout stops what followed (124).
        JudgedAgainst(exitCode, Sample("pytest-known-failure"), Sample("pytest-known-failure")).ShouldBe(exitCode);
    }

    [Theory]
    [InlineData("go-two-packages", 1)]
    [InlineData("go-verbose", 1)]
    [InlineData("cargo-no-fail-fast", 101)]
    [InlineData("node-complete", 1)]
    [InlineData("node-spec", 1)]
    [InlineData("node-tap", 1)]
    [InlineData("pytest-known-failure", 1)]
    [InlineData("pytest-verbose", 1)]
    [InlineData("jest-two-files", 1)]
    [InlineData("vitest-complete", 1)]
    [InlineData("mtp-complete", 2)]
    [InlineData("xunit-v3-mtp", 2)]
    [InlineData("xunit-v3-in-process", 1)]
    [InlineData("pytest-known-failure", 123)]
    public void A_check_that_ran_to_its_end_with_only_known_failures_is_judged_as_0(string sample, int exitCode)
    {
        JudgedAgainst(exitCode, Sample(sample), Sample(sample)).ShouldBe(0);
    }

    [Fact]
    public void A_go_package_whose_test_was_killed_is_not_judged_as_0()
    {
        // The issue's worse case: TestA is known, TestB kills the process, and TestC's new failure never ran. Go exits 1.
        const string Complete = "--- FAIL: TestA (0.00s)\n    a_test.go:3: known\nFAIL\nFAIL\tdemo\t0.002s\nFAIL\n";

        JudgedAgainst(1, Sample("go-killed"), Complete).ShouldBe(1);
    }

    [Fact]
    public void A_node_run_that_reports_fewer_tests_than_its_baseline_is_not_judged_as_0()
    {
        // Node says nothing when a test file is killed after one of its tests failed; only its count of tests is lower.
        JudgedAgainst(1, Sample("node-killed"), Sample("node-complete")).ShouldBe(1);
    }

    [Fact]
    public void A_testing_platform_run_that_reports_fewer_tests_than_its_baseline_is_not_judged_as_0()
    {
        // A test that calls Environment.Exit(2) ends the app with the code that means "a test failed".
        string complete = Sample("mtp-exited").Replace("  total: 2", "  total: 3", StringComparison.Ordinal);

        JudgedAgainst(2, Sample("mtp-exited"), complete).ShouldBe(2);
    }

    [Fact]
    public void More_tests_in_one_runner_do_not_make_up_for_fewer_in_another()
    {
        string own = Sample("node-killed") + Sample("mtp-complete").Replace("  total: 3", "  total: 9", StringComparison.Ordinal);

        JudgedAgainst(1, own, Sample("node-complete") + Sample("mtp-complete")).ShouldBe(1);
    }

    // --- Issue #60, code review: the summary says why a check was not judged, in Saffron's own fixed words (DQ-270)

    [Theory]
    [InlineData(137, "pytest-known-failure", "pytest-known-failure", "the run may have been cut short")]
    [InlineData(1, "go-killed", "go-killed", "the run may have been cut short")]
    [InlineData(1, "pytest-then-sh-killed", "pytest-known-failure", "the run may have been cut short")]
    [InlineData(1, "go-build-failed", "go-two-packages", "its failing tests couldn't all be read")]
    [InlineData(1, "pytest-known-failure", "pytest-interrupted", "the baseline's failing tests couldn't all be read")]
    [InlineData(1, "node-killed", "node-complete", "fewer tests than the baseline")]
    public void A_check_that_was_not_judged_says_why(int exitCode, string own, string baseline, string reason)
    {
        SummaryOf(RunStepOutput.WithBaseline(RunStepOutput.Of(exitCode, "Exited.", Sample(own)), RunStepOutput.Of(1, "Exited 1.", Sample(baseline))))
            .ShouldBe($"Exited. Not judged against the baseline: {reason}.");
    }

    [Fact]
    public void A_check_with_fewer_suites_with_cut_output_or_with_no_baseline_says_so()
    {
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", TwoFail + "ok  \tother\t0.01s\n");
        JsonElement own = RunStepOutput.Of(1, "Exited 1.", FailB);

        SummaryOf(RunStepOutput.WithBaseline(own, baseline)).ShouldBe("Exited 1. Not judged against the baseline: fewer test suites than the baseline.");
        SummaryOf(RunStepOutput.WithBaseline(own, baseline: null)).ShouldBe("Exited 1. Not judged against the baseline: the baseline has no result.");
        SummaryOf(RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", FailB, cut: true), baseline, cut: true))
            .ShouldBe("Exited 1. Not judged against the baseline: its output was too long to keep whole.");
    }

    [Fact]
    public void A_check_that_passed_was_judged_or_timed_out_keeps_its_summary()
    {
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", FailA);

        SummaryOf(RunStepOutput.WithBaseline(RunStepOutput.Of(0, "Exited 0.", "ok\n"), baseline: null)).ShouldBe("Exited 0.");
        SummaryOf(RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", FailA), baseline)).ShouldBe("Exited 1.");
        SummaryOf(RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", TwoFail), baseline)).ShouldBe("Exited 1.");
        SummaryOf(RunStepOutput.WithBaseline(RunStepOutput.Of(null, "Timed out after 600 s.", FailA), baseline)).ShouldBe("Timed out after 600 s.");
    }

    private static string SummaryOf(JsonElement output) => output.GetProperty("summary").GetString()!;

    private static string Sample(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Workflows", "TestOutputs", name + ".txt"));

    /// <summary>The <c>new_exit_code</c> of a check with this output, against a baseline that exited 1 with the other.</summary>
    private static int JudgedAgainst(int exitCode, string own, string baseline) =>
        RunStepOutput.WithBaseline(RunStepOutput.Of(exitCode, "Exited.", own), RunStepOutput.Of(1, "Exited 1.", baseline)).GetProperty("new_exit_code").GetInt32();

    // --- Feature 0028, round 2: a pass is never guessed from partial output

    [Fact]
    public void Output_that_was_cut_has_failures_unknown()
    {
        RunStepOutput.Of(1, "Exited 1.", TwoFail, cut: true).GetProperty("failures_known").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public void A_cut_check_whose_kept_failures_were_all_in_the_baseline_does_not_pass()
    {
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", TwoFail);

        RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", FailB, cut: true), baseline).GetProperty("new_exit_code").GetInt32().ShouldBe(1);
    }

    [Fact]
    public void A_check_that_reported_fewer_suites_than_its_baseline_does_not_pass()
    {
        // The reviewer's reproduction: a check that stops at its first failing test app reports one of two.
        string bothApps = TwoFail + "ok  \tother\t0.01s\n";
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", bothApps);

        RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", FailB), baseline).GetProperty("new_exit_code").GetInt32().ShouldBe(1);
    }

    [Fact]
    public void Same_failures_with_a_different_exit_code_keep_that_exit_code_when_one_is_new()
    {
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", FailA);

        RunStepOutput.WithBaseline(RunStepOutput.Of(3, "Exited 3.", TwoFail), baseline).GetProperty("new_exit_code").GetInt32().ShouldBe(3);
    }

    [Fact]
    public void Cargo_failing_fast_in_both_the_baseline_and_the_change_does_not_pass()
    {
        // Reviewer round 3, item 1: the change's new integration-test failure never ran, in either run.
        string stopped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Workflows", "TestOutputs", "cargo-stops-early.txt"));

        RunStepOutput.WithBaseline(RunStepOutput.Of(101, "Exited 101.", stopped), RunStepOutput.Of(101, "Exited 101.", stopped))
            .GetProperty("new_exit_code").GetInt32().ShouldBe(101);
    }

    [Fact]
    public void A_dotnet_check_that_reported_fewer_assemblies_than_its_baseline_does_not_pass()
    {
        // Reviewer round 3, item 3: xUnit's own runner, one summary line per assembly.
        const string Fail = "    A.Tests.Fails [FAIL]\n";
        const string Marker = "=== TEST EXECUTION SUMMARY ===\n";
        const string LineA = "   A.Tests  Total: 2, Errors: 0, Failed: 1, Skipped: 0, Not Run: 0, Time: 0.1s\n";
        const string LineB = "   B.Tests  Total: 2, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0, Time: 0.1s\n";
        JsonElement baseline = RunStepOutput.Of(1, "Exited 1.", Fail + Marker + LineA + LineB);

        RunStepOutput.WithBaseline(RunStepOutput.Of(1, "Exited 1.", Fail + Marker + LineA), baseline).GetProperty("new_exit_code").GetInt32().ShouldBe(1);
    }

    private static List<string> Names(JsonElement output, string field) => [.. output.GetProperty(field).EnumerateArray().Select(item => item.GetString()!)];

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

    [Theory]
    [InlineData(126)]
    [InlineData(127)]
    public void A_check_that_seems_not_to_have_started_is_never_judged_as_passed_and_keeps_its_note(int code)
    {
        // Feature 0051, AC-26: the note is Saffron's own words in the summary; the judgement is the one every such code gets.
        const string Note = "npm may not have started: its output says no version of it is set.";
        JsonElement before = RunStepOutput.Of(1, "Exited 1.", FailB);

        JsonElement output = RunStepOutput.WithBaseline(RunStepOutput.Of(code, $"Exited {code}.", FailB, note: Note), before);

        output.GetProperty("new_exit_code").GetInt32().ShouldBe(code);
        output.GetProperty("summary").GetString().ShouldBe($"Exited {code}. {Note} Not judged against the baseline: the run may have been cut short.");
        StartingCheck.NoteOf(output).ShouldBe(Note);
    }

    [Fact]
    public void Words_of_a_note_in_a_summary_or_an_output_are_no_note()
    {
        // Infosec M-2: it has its own field, and is never found by its text.
        const string Words = "x. npm may not have started: its output says no version of it is set.";

        StartingCheck.NoteOf(RunStepOutput.Of(126, Words, Words)).ShouldBeNull();
        RunStepOutput.Of(126, "Exited 126.", "x").TryGetProperty(RunStepOutput.NoteField, out _).ShouldBeFalse();
    }
}
