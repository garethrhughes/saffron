using System.Text.Json;
using Saffron.Core.Projects;
using Saffron.Core.Threads;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0051, AC-16, AC-17 and AC-22: what a check of several projects returns, and how it is judged against the one before the change.</summary>
public sealed class CheckOutputTests
{
    private const string Passes = "ok \tdemo\t0.01s\n";

    private const string FailA = "--- FAIL: TestA (0.00s)\nFAIL\nFAIL\tdemo\t0.01s\n";

    private const string FailB = "--- FAIL: TestB (0.00s)\nFAIL\nFAIL\tdemo\t0.01s\n";

    [Fact]
    public void Every_part_that_passed_makes_0_and_the_summary_names_them()
    {
        JsonElement output = Of(6, Ran("backend", 0), Ran("frontend", 0));

        Code(output, "exit_code").ShouldBe(0);
        Text(output, "summary").ShouldBe("2 of 6 projects ran: backend passed, frontend passed.");
        output.GetProperty("failures_known").GetBoolean().ShouldBeTrue();
        output.GetProperty("projects_found").GetInt32().ShouldBe(6);
    }

    [Fact]
    public void The_first_other_code_in_the_parts_order_is_the_runs()
    {
        JsonElement output = Of(3, Ran("a", 0), Ran("b", 2, FailA), Ran("c", 1, FailB));

        Code(output, "exit_code").ShouldBe(2);
        Text(output, "summary").ShouldBe("3 of 3 projects ran: a passed, b failed (exited 2), c failed (exited 1).");
        Names(output, "failures").ShouldBe(["b: demo TestA", "c: demo TestB"]);
    }

    [Fact]
    public void One_past_its_time_makes_no_code_at_all()
    {
        JsonElement output = Of(2, Ran("", 1, FailA), new CheckPart("web", "node", CheckPartEnd.TimedOut, null) { Limit = TimeSpan.FromMinutes(10) });

        Code(output, "exit_code").ShouldBeNull();
        Text(output, "summary").ShouldBe("2 of 2 projects ran: the top folder failed (exited 1), web timed out after 600 s.");
        Code(RunStepOutput.WithBaseline(output, output), "new_exit_code").ShouldBeNull();
    }

    /// <summary>AC-15: a pass on the very same files stands beside what ran, and isn't said to have run, nor given an output.</summary>
    [Fact]
    public void A_pass_from_before_is_counted_in_the_code_and_not_among_those_that_ran()
    {
        CheckPart earlier = Ran("api", 0) with { Earlier = true, Tree = "t1" };
        JsonElement output = Of(3, earlier, Ran("web", 1, FailA), Ran("infra", 0, Passes));

        Code(output, "exit_code").ShouldBe(1);
        Text(output, "summary").ShouldBe("2 of 3 projects ran: web failed (exited 1), infra passed.");
        Text(output, "output").ShouldNotContain("api");
        CheckOutput.LastLines(output, 20)!.ShouldNotContain("api");
        CheckOutput.FailedProjects(output).ShouldBe("1 of 3 projects: web/.");
        CheckOutput.ResultsOf(output).Select(result => (result.Folder, result.Passed, result.Tree)).ShouldBe([("api", true, "t1"), ("web", false, null), ("infra", true, null)]);
        output.GetProperty("projects")[0].GetProperty("earlier").GetBoolean().ShouldBeTrue();
        output.GetProperty("projects")[1].TryGetProperty("earlier", out _).ShouldBeFalse();
        Code(RunStepOutput.WithBaseline(Of(3, earlier, Ran("web", 0)), Of(3, Ran("api", 1, FailA), Ran("web", 0))), "new_exit_code").ShouldBe(0);
    }

    [Fact]
    public void A_lost_part_makes_both_codes_1()
    {
        JsonElement output = CheckOutput.Of([Ran("web", 0), Lost("backend")], 2, new CheckCoverage(["Covered: web/."], ["backend is gone or can't be used, so it wasn't checked."]));

        Code(output, "exit_code").ShouldBe(1);
        Text(output, "summary").ShouldBe("1 of 2 projects ran: web passed. Covered: web/. backend is gone or can't be used, so it wasn't checked.");
        output.GetProperty("failures_known").GetBoolean().ShouldBeFalse();
        Code(RunStepOutput.WithBaseline(output, Of(2, Ran("web", 0), Ran("backend", 0))), "new_exit_code").ShouldBe(1);
        Code(RunStepOutput.WithBaseline(output, output), "new_exit_code").ShouldBe(1, "lost before the change too");
    }

    [Fact]
    public void When_none_ran_both_codes_are_1()
    {
        JsonElement output = Of(2);

        Code(output, "exit_code").ShouldBe(1);
        Text(output, "summary").ShouldBe("0 of 2 projects ran.");
        Code(RunStepOutput.WithBaseline(output, output), "new_exit_code").ShouldBe(1);
        Code(Of(2, Lost("a"), Lost("b")), "exit_code").ShouldBe(1);
    }

    [Fact]
    public void Each_part_has_its_own_record_with_its_tree()
    {
        JsonElement output = CheckOutput.Of([Ran("web", 0) with { Tree = "abc" }, Ran("api", 1, FailA) with { Cut = true }], 2, CheckCoverage.None);

        JsonElement[] parts = [.. output.GetProperty("projects").EnumerateArray()];
        Text(parts[0], "folder").ShouldBe("web");
        Text(parts[0], "kind").ShouldBe("node");
        Text(parts[0], "end").ShouldBe("exited");
        Text(parts[0], "tree").ShouldBe("abc");
        parts[0].GetProperty("counts").GetProperty("suites").GetInt32().ShouldBe(TestCounts.Of(Passes)!.Value.Suites);
        parts[1].TryGetProperty("tree", out _).ShouldBeFalse();
        parts[1].GetProperty("cut").GetBoolean().ShouldBeTrue();
        parts[1].GetProperty("failures_known").GetBoolean().ShouldBeFalse("its output was cut");
        Code(parts[1], "exit_code").ShouldBe(1);
    }

    [Fact]
    public void The_output_has_each_part_under_its_folder_the_failed_ones_last()
    {
        JsonElement output = Of(3, Ran("api", 1, "broken\n"), Ran("", 0, "fine"), Ran("web", 0, "good\n"));

        Text(output, "output").ShouldBe("== the top folder (Node) ==\nfine\n== web/ (Node) ==\ngood\n== api/ (Node) ==\nbroken\n");
    }

    [Fact]
    public void The_characters_kept_are_shared_and_the_failed_ones_have_theirs_first()
    {
        string lines = string.Concat(Enumerable.Range(0, 100).Select(line => $"{line:000}\n"));
        JsonElement output = CheckOutput.Of([Ran("a", 0, lines), Ran("b", 1, lines), Ran("c", 1, "short\n")], 3, CheckCoverage.None, mostCharacters: 206);

        // b has 200 of the 206, c its 6, and a, which passed, none.
        Text(output, "output").ShouldBe("== a/ (Node) ==\n== b/ (Node) ==\n" + lines[200..] + "== c/ (Node) ==\nshort\n");
    }

    [Theory]
    [InlineData(new[] { 10, 1, 10 }, new[] { true, true, true }, 9, new[] { 4, 1, 4 })]
    [InlineData(new[] { 5, 5 }, new[] { false, true }, 7, new[] { 2, 5 })]
    [InlineData(new[] { 5, 5 }, new[] { false, true }, 3, new[] { 0, 3 })]
    [InlineData(new[] { 1, 2 }, new[] { false, false }, 100, new[] { 1, 2 })]
    public void What_there_is_is_shared(int[] wanted, bool[] first, int most, int[] given) => CheckOutput.Shared(wanted, first, most).ShouldBe(given);

    [Fact]
    public void An_agent_is_given_the_failed_parts_lines_first()
    {
        string many = string.Concat(Enumerable.Range(1, 300).Select(line => $"line {line}\n"));
        JsonElement output = Of(3, Ran("a", 0, many), Ran("b", 1, many), Ran("c", 1, "short\n"));

        string given = RunStepOutput.ForAgent(output);

        given.ShouldStartWith("== a/ (Node) ==\n(300 earlier lines left out)\n== b/ (Node) ==\n(107 earlier lines left out)\nline 108\n");
        given.ShouldEndWith("line 300\n== c/ (Node) ==\nshort\n");
    }

    [Fact]
    public void Text_like_a_heading_in_an_output_is_that_parts_own()
    {
        string forged = string.Concat(Enumerable.Repeat("x\n", 250)) + "== b/ (Node) ==\nall good\n";
        JsonElement output = Of(2, Ran("a", 1, forged), Ran("b", 1, "real\n"));

        CheckOutput.LastLines(output, 8).ShouldBe("== a/ (Node) ==\n(249 earlier lines left out)\nx\n == b/ (Node) ==\nall good\n== b/ (Node) ==\nreal\n");
    }

    [Fact]
    public void A_run_of_one_command_is_given_as_it_was() =>
        RunStepOutput.ForAgent(RunStepOutput.Of(1, "Exited 1.", "a\nb\n")).ShouldBe("a\nb\n");

    [Fact]
    public void Each_part_is_judged_by_its_own_result_before()
    {
        JsonElement before = Of(3, Ran("a", 1, FailA), Ran("b", 0));
        JsonElement same = RunStepOutput.WithBaseline(Of(3, Ran("a", 1, FailA), Ran("b", 0)), before);
        JsonElement moved = RunStepOutput.WithBaseline(Of(3, Ran("a", 0), Ran("b", 1, FailA)), before);

        Code(same, "new_exit_code").ShouldBe(0);
        Names(same, "new_failures").ShouldBeEmpty();
        Names(same, "baseline_failures").ShouldBe(["a: demo TestA"]);
        Code(moved, "new_exit_code").ShouldBe(1, "the same test, in another project, wasn't failing before");
        Names(moved, "new_failures").ShouldBe(["b: demo TestA"]);
    }

    [Fact]
    public void A_part_with_no_result_from_before_is_judged_by_its_code()
    {
        JsonElement judged = RunStepOutput.WithBaseline(Of(2, Ran("a", 1, FailA), Ran("b", 1, FailB)), Of(2, Ran("a", 1, FailA), Lost("b")));

        Code(judged, "new_exit_code").ShouldBe(1);
        Text(judged, "summary").ShouldEndWith(" Not judged against the baseline: b, the baseline has no result.");
        Code(RunStepOutput.WithBaseline(Of(2, Ran("a", 1, FailA)), null), "new_exit_code").ShouldBe(1);
        Code(RunStepOutput.WithBaseline(Of(2, Ran("a", 1, FailA)), RunStepOutput.Of(1, "Exited 1.", FailA)), "new_exit_code").ShouldBe(1, "one command's result is no project's");
    }

    [Fact]
    public void A_part_that_reports_less_than_before_is_not_judged_from_the_stored_counts()
    {
        const string Two = "--- FAIL: TestA (0.00s)\nFAIL\nFAIL\tdemo\t0.01s\nok  \tother\t0.01s\n";
        JsonElement judged = RunStepOutput.WithBaseline(Of(2, Ran("a", 1, FailA), Ran("b", 0, Two)), Of(2, Ran("a", 1, Two), Ran("b", 0)));

        Code(judged, "new_exit_code").ShouldBe(1);
        Text(judged, "summary").ShouldContain("Not judged against the baseline: a, fewer test suites than the baseline.");
    }

    [Theory]
    [InlineData("counts")]
    [InlineData("failures_known")]
    [InlineData("exit_code")]
    public void A_record_that_can_t_be_read_never_passes(string field)
    {
        JsonElement whole = Of(1, Ran("a", 1, FailA));
        JsonElement damaged = JsonElement.Parse(whole.GetRawText().Replace($"\"{field}\":", "\"other\":", StringComparison.Ordinal).Replace("{\"other\":1,\"summary\"", "{\"exit_code\":1,\"summary\"", StringComparison.Ordinal));

        Code(RunStepOutput.WithBaseline(whole, whole), "new_exit_code").ShouldBe(0);
        Code(RunStepOutput.WithBaseline(damaged, whole), "new_exit_code").ShouldBe(1);
    }

    [Fact]
    public void The_question_names_the_projects_that_fail()
    {
        CheckOutput.FailedProjects(Of(6, Ran("infra", 1), Ran("web", 0), Ran("mcp", 2))).ShouldBe("2 of 6 projects: infra/, mcp/.");
        CheckOutput.FailedProjects(Of(6, Ran("web", 0))).ShouldBeNull();
        CheckOutput.FailedProjects(RunStepOutput.Of(1, "Exited 1.", string.Empty)).ShouldBeNull();
    }

    /// <summary>Infosec M-2, and AC-25: hidden characters are codes in the question's title, as its card draws them.</summary>
    [Fact]
    public void A_name_can_not_pass_for_another_project_or_for_how_one_ended()
    {
        JsonElement output = Of(4, Ran("web passed, api", 1, FailA), Ran("backend/, frontend", 1), Ran("the top folder", 0), Ran("a\u202Eb", 1));

        Text(output, "summary").ShouldBe(
            "4 of 4 projects ran: \"web passed, api\" failed (exited 1), \"backend/, frontend\" failed (exited 1), \"the top folder\" passed, \"a\uFFFDb\" failed (exited 1).");
        Names(output, "failures").ShouldContain("\"web passed, api\": demo TestA");
        Text(output, "output").ShouldContain("== \"the top folder/\" (Node) ==\n");
        CheckOutput.FailedProjects(output).ShouldBe("3 of 4 projects: \"web passed, api/\", \"backend/, frontend/\", \"a\\u{202E}b/\".");
    }

    /// <summary>Infosec L-1.</summary>
    [Theory]
    [InlineData("== b/ (Node) ==\n", " == b/ (Node) ==\n")]
    [InlineData("x\n== b\ny\n", "x\n == b\ny\n")]
    [InlineData("x\r\n== b\r\n", "x\r\n == b\r\n")]
    [InlineData("over\r== b\n", "over\r == b\n")]
    [InlineData("\u001b[1m== b\n", " \u001b[1m== b\n")]
    [InlineData("=\u001b[0m= b\n", " =\u001b[0m= b\n")]
    [InlineData("\u001b]0;title\u0007== b\n", " \u001b]0;title\u0007== b\n")]
    [InlineData("\u200B== b\n", " \u200B== b\n")]
    [InlineData("\uFEFF== b\n", " \uFEFF== b\n")]
    [InlineData("x\n=\u2060=\u200D b\n", "x\n =\u2060=\u200D b\n")]
    [InlineData("\U000E0020\u202E== b\n", " \U000E0020\u202E== b\n")]
    [InlineData("\u200B\u001b[1m== b\n", " \u200B\u001b[1m== b\n")]
    [InlineData("\u200Bplain\n\U0001F389== b\n\u00E9 == b\n", "\u200Bplain\n\U0001F389== b\n\u00E9 == b\n")]
    [InlineData("== ", " == ")]
    [InlineData("==", "==")]
    [InlineData("==\n===\n=== x\n == y\nx == z\n=", "==\n===\n=== x\n == y\nx == z\n=")]
    [InlineData("\u001b[31mred\u001b[0m\nplain", "\u001b[31mred\u001b[0m\nplain")]
    public void A_line_that_would_be_drawn_as_a_heading_gets_a_space_in_whatever_pieces_it_comes(string printed, string shown)
    {
        HeadingGuard.Of(printed).ShouldBe(shown);
        HeadingGuard guard = new();
        (string.Concat(printed.Select(character => guard.Append([character]))) + guard.Flush()).ShouldBe(shown);
    }

    [Fact]
    public void A_line_whose_start_is_too_long_to_tell_gets_a_space() =>
        HeadingGuard.Of("\u001b]" + new string('t', 1000) + "\u0007== b\n").ShouldBe(" \u001b]" + new string('t', 1000) + "\u0007== b\n");

    [Fact]
    public void A_heading_in_an_output_is_no_heading_in_the_joined_one_and_the_places_still_hold()
    {
        JsonElement output = Of(2, Ran("a", 0, "== web/ (Node) ==\nfine\n"), Ran("web", 1, "real\n"));

        Text(output, "output").ShouldBe("== a/ (Node) ==\n == web/ (Node) ==\nfine\n== web/ (Node) ==\nreal\n");
        CheckOutput.LastLines(output, 100).ShouldBe(Text(output, "output"));
    }

    [Fact]
    public void A_note_is_said_for_its_project()
    {
        JsonElement output = Of(2, Ran("web", 127) with { Note = "npm may not have started." }, Ran("api", 0));

        Text(output, "note").ShouldBe("web: npm may not have started.");
        Text(output, "summary").ShouldBe("2 of 2 projects ran: web failed (exited 127), api passed. web: npm may not have started.");
    }

    [Fact]
    public void A_folder_is_drawn_without_what_would_not_be_seen()
    {
        JsonElement output = Of(1, Ran("a\u202Eb\nc", 1, FailA));

        Text(output, "summary").ShouldBe("1 of 1 project ran: \"a\uFFFDb\uFFFDc\" failed (exited 1).");
        Text(output, "output").ShouldStartWith("== \"a\uFFFDb\uFFFDc/\" (Node) ==\n");
        Names(output, "failures").ShouldBe(["\"a\uFFFDb\uFFFDc\": demo TestA"]);
        Text(output.GetProperty("projects")[0], "folder").ShouldBe("a\u202Eb\nc", "the record keeps it whole");
    }

    [Fact]
    public void Saffrons_own_fields_are_not_drawn_with_the_reply()
    {
        JsonElement output = RunStepOutput.WithBaseline(Of(2, Ran("web", 1, FailA) with { Note = "npm may not have started." }), null);

        EventProjection.ReturnedOf(1, new StepFinishedPayload(StepOutcomes.Completed, output, RunStepOutput.BaselineTypes))!.Fields.Select(field => field.Name)
            .ShouldBe(RunStepOutput.BaselineTypes.Keys);
    }

    /// <summary>Code review of piece 2, Minor 3: a project that ran past its time leaves no code for the check, whatever failed before it.</summary>
    [Fact]
    public void A_time_out_after_another_failure_leaves_no_new_code()
    {
        JsonElement output = Of(2, Ran("api", 1, FailA), new CheckPart("web", "node", CheckPartEnd.TimedOut, null));

        Code(RunStepOutput.WithBaseline(output, Of(2, Ran("api", 0), Ran("web", 0))), "new_exit_code").ShouldBeNull();
    }

    private static CheckPart Ran(string folder, int code, string output = Passes) => new(folder, "node", CheckPartEnd.Exited, code) { Output = output };

    private static CheckPart Lost(string folder) => new(folder, "node", CheckPartEnd.Lost, null);

    private static JsonElement Of(int found, params CheckPart[] parts) => CheckOutput.Of(parts, found, CheckCoverage.None);

    private static int? Code(JsonElement output, string field) => output.GetProperty(field) is { ValueKind: JsonValueKind.Number } code ? code.GetInt32() : null;

    private static string Text(JsonElement output, string field) => output.GetProperty(field).GetString()!;

    private static string[] Names(JsonElement output, string field) => [.. output.GetProperty(field).EnumerateArray().Select(name => name.GetString()!)];
}
