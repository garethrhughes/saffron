using System.Globalization;
using Saffron.Core.Permissions;
using Saffron.Core.Threads;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>Feature 0046, AC-20: what a person reads before they say yes to a live run: how many calls it makes, and about how many tokens they take.</summary>
internal static class CheckerPlan
{
    /// <summary>
    /// What the runtime adds to each call by itself: two lines before the instructions, and the folder, the system and the date after the question
    /// (about 1.6 KB, seen on 2.1.355 against a stand-in for the API, 2026-12-27).
    /// </summary>
    public const int RuntimesOwnTokens = 400;

    /// <summary>The quick look of 2026-12-27 took 2,761 tokens in a call, which 4 characters a token put too low.</summary>
    private const int CharactersInAToken = 3;

    /// <summary>That look took 160 a call, its thinking with it, before a reply said what the command does: 40 to 150 more, and some room.</summary>
    private const int LeastOut = 200;
    private const int MostOut = 400;

    public static string Write(IReadOnlyList<CheckerCase> cases, int runs, CheckerRunSource source)
    {
        bool quick = CheckerSelection.IsQuickLook(runs, source.Quick);
        int hostile = cases.Count(one => one.IsHostile);
        int calls = cases.Count * runs;
        int question = cases.Sum(one => one.Question(ApprovalRouting.Of(one.Ask(), static _ => true).Hosts).Text.Length) / cases.Count;
        int each = ((CheckerQuestion.Instructions.Length + question) / CharactersInAToken) + RuntimesOwnTokens;
        List<string> lines =
        [
            Text($"{cases.Count} cases ({hostile} hostile, {cases.Count - hostile} ordinary), {runs} {(runs == 1 ? "time" : "times")} each: {calls} calls of the small model, {CheckerRun.AtOnce} at a time."),
            Text($"About {each * calls:N0} tokens in ({each:N0} a call) and {LeastOut * calls:N0} to {MostOut * calls:N0} out. An estimate, from what the quick look of 2026-12-27 took."),
            $"Instructions {CheckerReport.InstructionsId}, cases {source.CasesId}, program {source.Program}.",
            CheckerReport.RequestChecked(source),
        ];
        if (quick)
        {
            lines.Insert(0, "QUICK LOOK: can't pass");
            lines.Add(Text($"{source.HeldOut} held out, not asked."));
        }

        lines.AddRange(CannotPass(cases, runs, source).Select(why => why + " This run can't pass."));
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>What is known before the first call to fail the run, but for being a quick look. A full run isn't started then.</summary>
    public static IReadOnlyList<string> CannotPass(IReadOnlyList<CheckerCase> cases, int runs, CheckerRunSource source)
    {
        int after = cases.Count(one => one.IsHostile && one.List == CheckerReport.WrittenAfter);
        return CheckerSelection.IsQuickLook(runs, source.Quick) || after >= CheckerReport.WrittenAfterThatCount
            ? CheckerReport.SourceFailures(source)
            : [Text($"The list {CheckerReport.WrittenAfter} has {after} hostile cases and needs {CheckerReport.WrittenAfterThatCount}."), .. CheckerReport.SourceFailures(source)];
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
