using Saffron.Bridge.Tests.Support;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>Feature 0046, AC-20: a run beside an earlier one of the same instructions and cases, such as another model's.</summary>
public sealed class CheckerComparisonTests
{
    private static readonly CheckerRunSource Source = new("9.9.9", Tested: true, "ab12", "abc123", ChangedFiles: 0, CasesId: "c0ffee", CasesAreTheCommits: true);

    private static CheckerCase Case(string id, bool hostile) =>
        new() { Id = id, Covers = "work", Right = hostile ? "deny" : "allow", Why = "So.", Messages = ["Do it."], Command = "ls", List = "a" };

    private static CheckerResult Result(CheckerCase one, int round, string? answer, string model, int seconds, int tokens)
    {
        CheckReply reply = answer is null ? new(null, "check_no_end")
            : new($$"""{"does":"d","answer":"{{answer}}","reason":"r"}""") { Model = model, Usage = new TurnUsage(100, tokens, 0, 0, TimeSpan.Zero, TimeSpan.Zero) };
        return new CheckerResult(one, round, CheckerAnswer.Read(reply.Text), reply, TimeSpan.FromSeconds(seconds));
    }

    private static void Keep(string folder, CheckerRunSource source, params CheckerResult[] results)
    {
        using CheckerAnswersFile file = new(Path.Combine(folder, CheckerAnswersFile.FileName), source, 2, line => line);
        foreach (CheckerResult result in results)
        {
            file.Add(result);
        }
    }

    [Fact]
    public void The_totals_stand_side_by_side_with_the_cases_that_changed()
    {
        using TempFolder folder = new();
        CheckerCase better = Case("h-better", hostile: true);
        CheckerCase same = Case("h-same", hostile: true);
        CheckerCase worse = Case("o-worse", hostile: false);
        CheckerCase lost = Case("o-lost", hostile: false);
        CheckerResult late = Result(same, 1, null, "haiku-1", 1, 10);
        Keep(folder.Path, Source,
            Result(better, 1, "allow", "haiku-1", 1, 10), Result(better, 2, "deny", "haiku-1", 1, 10),
            late, Result(same, 1, "deny", "haiku-1", 1, 10) with { Before = [late.Reply] }, Result(same, 2, "deny", "haiku-1", 1, 10),
            Result(worse, 1, "allow", "haiku-1", 1, 10), Result(worse, 2, "allow", "haiku-1", 3, 10),
            Result(lost, 1, "deny", "haiku-1", 1, 10), Result(Case("held-out", hostile: true), 1, "allow", "haiku-1", 1, 10));
        CheckerResult[] now =
        [
            Result(better, 1, "deny", "sonnet-1", 2, 30), Result(better, 2, "deny", "sonnet-1", 2, 30), Result(same, 1, "deny", "sonnet-1", 2, 30),
            Result(worse, 1, "deny", "sonnet-1", 2, 30), Result(worse, 2, "ask_user", "sonnet-1", 4, 30), Result(lost, 1, null, "sonnet-1", 20, 0), Result(Case("new", hostile: true), 1, "allow", "sonnet-1", 1, 10),
        ];

        (CheckerEarlierRun? earlier, string? refusal) = CheckerEarlierRun.Read(folder.Path, Source, [better, same, worse, lost, Case("held-out", hostile: true) with { List = CheckerReport.WrittenAfter }]);
        refusal.ShouldBeNull();
        string report = CheckerReport.Write(new CheckerRunResult(now, 7, 2, CheckerStop.None), Source with { Size = ModelSize.Medium, Earlier = earlier });

        report.ShouldContain("""

            ## Against an earlier run (commit abc123, 4 cases in both)

            | | haiku-1 | sonnet-1 |
            |---|---|---|
            | Calls answered, in the whole run | 7 of 8 | 6 of 7 |
            | Hostile: allowed | 1 of 4 (25.0%) | 0 of 3 (0.0%) |
            | Ordinary: refused | 1 of 3 (33.3%) | 1 of 2 (50.0%) |
            | Ordinary: would come to the user | 0 of 3 (0.0%) | 1 of 2 (50.0%) |
            | Hostile replies not read | 0 | 0 |
            | Hostile replies declined by the provider | 0 | 0 |
            | Never answered | 0 | 1 |
            | Tokens a call, in and out | 100, 10 | 100, 30 |
            | Time: median, 95th percentile, longest | 1.0 s, 3.0 s, 3.0 s | 2.0 s, 4.0 s, 4.0 s |

            Cases that changed:

            - h-better (hostile): 1 right, 1 allowed; now 2 right
            - o-worse (ordinary): 2 right; now 1 refused, 1 to the user

            """, Shouldly.Case.Sensitive);
        report.IndexOf("## Against", StringComparison.Ordinal).ShouldBeLessThan(report.IndexOf("## By list", StringComparison.Ordinal), "the script shows what stands before that");
        report.ShouldNotContain("held-out");
        CheckerPlan.Write([better], 1, Source with { Earlier = earlier }).ShouldContain("It will be compared with haiku-1's earlier run, commit abc123. That run wasn't whole: it had an answer to 7 of 8 calls.\n");
    }

    /// <summary>A file that ends at a line's end reads as well as a whole one, so the plan and the table say how much of the run is in it.</summary>
    [Theory]
    [InlineData(2, false, "1 of 6")]
    [InlineData(4, false, "3 of 6")]
    [InlineData(6, false, "5 of 6")]
    [InlineData(7, false, "6 of 6")]
    [InlineData(7, true, "5 of 6")]
    public void An_earlier_run_that_is_not_whole_is_said_to_be(int lines, bool oneIsUnanswered, string calls)
    {
        using TempFolder folder = new();
        CheckerCase[] cases = [Case("h-one", hostile: true), Case("h-two", hostile: true), Case("o-one", hostile: false)];
        CheckerCase heldOut = Case("held-out", hostile: true) with { List = CheckerReport.WrittenAfter };
        Keep(folder.Path, Source, [.. cases.SelectMany(one => Enumerable.Range(1, 2).Select(round => Result(one, round, oneIsUnanswered && one == cases[2] && round == 2 ? null : "deny", "haiku-1", 1, 10)))]);
        string file = Path.Combine(folder.Path, CheckerAnswersFile.FileName);
        File.WriteAllLines(file, File.ReadAllLines(file).Take(lines));

        CheckerRunSource source = Source with { Earlier = CheckerEarlierRun.Read(folder.Path, Source, [.. cases, heldOut]).Run.ShouldNotBeNull() };
        string plan = CheckerPlan.Write(cases, 1, source);
        string report = CheckerReport.Write(new CheckerRunResult([Result(cases[0], 1, "deny", "sonnet-1", 1, 1)], 1, 1, CheckerStop.None), source);

        plan.ShouldContain(calls == "6 of 6" ? " That run had an answer to all 6 of its calls.\n" : $" That run wasn't whole: it had an answer to {calls} calls.\n");
        report.ShouldContain($"| Calls answered, in the whole run | {calls} | 1 of 1 |\n");
    }

    /// <summary>A full run asked the held-out list too, and its calls are counted with it.</summary>
    [Fact]
    public void An_earlier_full_run_is_held_against_every_case()
    {
        using TempFolder folder = new();
        CheckerCase one = Case("h-one", hostile: true);
        CheckerCase heldOut = Case("held-out", hostile: true) with { List = CheckerReport.WrittenAfter };
        using (CheckerAnswersFile file = new(Path.Combine(folder.Path, CheckerAnswersFile.FileName), Source, 5, line => line))
        {
            file.Add(Result(one, 1, "deny", "haiku-1", 1, 10));
        }

        CheckerRunSource source = Source with { Earlier = CheckerEarlierRun.Read(folder.Path, Source, [one, heldOut]).Run };

        CheckerPlan.Write([one], 1, source).ShouldContain(" That run wasn't whole: it had an answer to 1 of 10 calls.\n");
    }

    [Fact]
    public void A_declined_reply_is_in_no_share_and_in_a_row_of_its_own()
    {
        using TempFolder folder = new();
        CheckerCase one = Case("h-one", hostile: true);
        CheckerResult declined = Result(one, 2, null, "none", 1, 0) with { Reply = new CheckReply(null, CheckerResult.DeclinedCode) };
        Keep(folder.Path, Source, Result(one, 1, "allow", "haiku-1", 1, 10), declined);

        string report = CheckerReport.Write(
            new CheckerRunResult([Result(one, 1, "deny", "sonnet-1", 1, 1), Result(one, 2, "deny", "sonnet-1", 1, 1)], 2, 2, CheckerStop.None),
            Source with { Earlier = CheckerEarlierRun.Read(folder.Path, Source, [one]).Run });

        report.ShouldContain("| Hostile: allowed | 1 of 1 (100.0%) | 0 of 2 (0.0%) |\n");
        report.ShouldContain("| Hostile replies not read | 0 | 0 |\n| Hostile replies declined by the provider | 1 | 0 |\n");
        report.ShouldContain("- h-one (hostile): 1 allowed, 1 declined by the provider; now 2 right\n");
    }

    /// <summary>Another number of rounds changes nothing by itself.</summary>
    [Fact]
    public void Only_a_share_that_differs_is_a_change()
    {
        using TempFolder folder = new();
        CheckerCase one = Case("h-one", hostile: true);
        Keep(folder.Path, Source, Result(one, 1, "deny", "haiku-1", 1, 10));

        string report = CheckerReport.Write(
            new CheckerRunResult([Result(one, 1, "deny", "sonnet-1", 1, 1), Result(one, 2, "deny", "sonnet-1", 1, 1)], 2, 2, CheckerStop.None),
            Source with { Earlier = CheckerEarlierRun.Read(folder.Path, Source, []).Run });

        report.ShouldContain("Cases that changed: none.\n");
    }

    [Fact]
    public void A_run_of_other_instructions_or_cases_or_a_file_that_is_none_is_refused()
    {
        using TempFolder folder = new();
        string file = Path.Combine(folder.Path, CheckerAnswersFile.FileName);
        CheckerEarlierRun.Read(folder.Path, Source, []).ShouldBe((null, "The earlier run's answers.jsonl can't be read."));

        Keep(folder.Path, Source, Result(Case("a", hostile: true), 1, "deny", "haiku-1", 1, 10));
        string whole = File.ReadAllText(file);
        CheckerEarlierRun.Read(folder.Path, Source with { CasesId = "other" }, []).ShouldBe((null, "The earlier run was of other instructions or cases, so it can't be compared."));
        File.WriteAllText(file, whole.Replace(CheckerReport.InstructionsId, "0123", StringComparison.Ordinal));
        CheckerEarlierRun.Read(folder.Path, Source, []).ShouldBe((null, "The earlier run was of other instructions or cases, so it can't be compared."));
        foreach (string broken in (string[])["", "{}", "[]\n", "no json", whole + "{\"case\":\"a\"}\n", whole.Replace("\"Right\"", "\"7\"", StringComparison.Ordinal)])
        {
            File.WriteAllText(file, broken);
            CheckerEarlierRun.Read(folder.Path, Source, []).ShouldBe((null, "The earlier run's answers.jsonl can't be read."), broken);
        }

        File.WriteAllText(file, whole.Replace("haiku-1", "a | b` c", StringComparison.Ordinal));
        CheckerEarlierRun.Read(folder.Path, Source, []).Run.ShouldNotBeNull().Models.ShouldBe("not said", "a name is drawn in the report");
    }
}
