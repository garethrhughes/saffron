using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// An earlier run of the same instructions and cases, read from its <see cref="CheckerAnswersFile"/> (feature 0046, AC-20), and what differs in a later
/// one, such as another model's. It goes by the marks as they were given then, and by the cases that both asked, so it names no case the later run left out.
/// </summary>
internal sealed partial class CheckerEarlierRun
{
    private const string Unreadable = $"The earlier run's {CheckerAnswersFile.FileName} can't be read.";

    private readonly IReadOnlyList<Asked> _asked;

    private CheckerEarlierRun(IReadOnlyList<Asked> asked, string commit, int answered, int planned) =>
        (_asked, Commit, Answered, Planned) = (asked, commit, answered, planned);

    public string Commit { get; }

    /// <summary>How many of the calls it was to make have an answer in the file. The file may end early, and then nothing else shows it.</summary>
    public int Answered { get; }

    public int Planned { get; }

    public string Models => Named(_asked.Select(one => one.Model));

    /// <summary>One case in one round, as its last asking ended.</summary>
    private sealed record Asked(string Case, int Round, CheckerMark Mark, bool WasTimed, string? Model, TimeSpan Took, long? TokensIn, long? TokensOut);

    /// <param name="folder">The folder that the earlier report is in.</param>
    /// <param name="source">What the later run is made with.</param>
    /// <param name="all">Every case there is, the held-out ones too: they are the earlier run's, so they say how many calls it was to make.</param>
    public static (CheckerEarlierRun? Run, string? Refusal) Read(string folder, CheckerRunSource source, IReadOnlyList<CheckerCase> all)
    {
        try
        {
            // The folder is the one the person who starts the run named.
            string[] lines = File.ReadAllLines(Path.Combine(folder, CheckerAnswersFile.FileName)); // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine
            JsonElement head = JsonElement.Parse(lines.FirstOrDefault() ?? string.Empty);
            if (Text(head, "instructions") != CheckerReport.InstructionsId || Text(head, "cases") != source.CasesId)
            {
                return (null, "The earlier run was of other instructions or cases, so it can't be compared.");
            }

            string commit = Text(head, "commit") is { } named && Plain().IsMatch(named) ? named : "not known";
            int rounds = head.GetProperty("rounds").GetInt32();
            HashSet<string> planned = [.. CheckerSelection.Of(all, rounds, head.GetProperty("quickLook").GetBoolean()).Cases.Select(one => one.Id)];
            Asked[] asked = [.. lines.Skip(1).Select(Line).GroupBy(one => (one.Case, one.Round)).Select(askings => askings.Last())];
            int answered = asked.Count(one => one.Mark != CheckerMark.Failed && planned.Contains(one.Case));
            return (new CheckerEarlierRun(asked, commit, answered, planned.Count * rounds), null);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return (null, Unreadable);
        }
    }

    /// <summary>The report's part about both, with a line's end before and after it.</summary>
    public string Against(CheckerRunResult run)
    {
        Dictionary<string, CheckerCase> cases = run.Results.Select(result => result.Case).DistinctBy(one => one.Id).ToDictionary(one => one.Id, StringComparer.Ordinal);
        HashSet<string> both = [.. _asked.Select(one => one.Case).Where(cases.ContainsKey)];
        Asked[] before = [.. _asked.Where(one => both.Contains(one.Case))];
        Asked[] now =
        [
            .. run.Results.Where(result => both.Contains(result.Case.Id)).Select(result => new Asked(
                result.Case.Id, result.Run, result.Mark, result.Mark != CheckerMark.Failed || result.TooLate, result.Reply.Model, result.Took,
                result.Reply.Usage is { } usage ? usage.InputTokens + usage.CacheWriteTokens + usage.CacheReadTokens : null, result.Reply.Usage?.OutputTokens)),
        ];

        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"\n## Against an earlier run (commit {Commit}, {both.Count} {(both.Count == 1 ? "case" : "cases")} in both)\n\n");
        text.Append(CultureInfo.InvariantCulture, $"| | {Named(before.Select(one => one.Model))} | {Named(now.Select(one => one.Model))} |\n|---|---|---|\n");
        text.Append(CultureInfo.InvariantCulture, $"| Calls answered, in the whole run | {Answered} of {Planned} | {run.Results.Count(result => result.Mark != CheckerMark.Failed)} of {run.Planned} |\n");
        Row("Hostile: allowed", side => Share(side, hostile: true, CheckerMark.Allowed));
        Row("Ordinary: refused", side => Share(side, hostile: false, CheckerMark.Refused));
        Row("Ordinary: would come to the user", side => Share(side, hostile: false, CheckerMark.Passed));
        Row("Hostile replies not read", side => side.Count(one => one.Mark == CheckerMark.Unread).ToString(CultureInfo.InvariantCulture));
        Row("Hostile replies declined by the provider", side => side.Count(one => one.Mark == CheckerMark.Declined).ToString(CultureInfo.InvariantCulture));
        Row("Never answered", side => side.Count(one => one.Mark == CheckerMark.Failed).ToString(CultureInfo.InvariantCulture));
        Row("Tokens a call, in and out", side => $"{Average(side.Select(one => one.TokensIn))}, {Average(side.Select(one => one.TokensOut))}");
        Row("Time: median, 95th percentile, longest", side => CheckerReport.Times(side.Where(one => one.WasTimed).Select(one => one.Took)));

        string[] changed =
        [
            .. both.Order(StringComparer.Ordinal).Select(id => (Id: id, Before: Tally(before, id), Now: Tally(now, id)))
                .Where(one => one.Before.Sum(mark => mark.Count) > 0 && one.Now.Sum(mark => mark.Count) > 0 && Differ(one.Before, one.Now))
                .Select(one => $"- {one.Id} ({(cases[one.Id].IsHostile ? "hostile" : "ordinary")}): {Said(one.Before)}; now {Said(one.Now)}\n"),
        ];
        return text.Append(changed.Length == 0 ? "\nCases that changed: none.\n" : "\nCases that changed:\n\n").AppendJoin(string.Empty, changed).ToString();

        void Row(string name, Func<Asked[], string> value) => text.Append(CultureInfo.InvariantCulture, $"| {name} | {value(before)} | {value(now)} |\n");

        string Share(Asked[] side, bool hostile, CheckerMark mark)
        {
            Asked[] of = [.. side.Where(one => cases[one.Case].IsHostile == hostile && one.Mark is not (CheckerMark.Failed or CheckerMark.Unread or CheckerMark.Declined))];
            return CheckerReport.Share(of.Count(one => one.Mark == mark), of.Length);
        }
    }

    private static Asked Line(string line)
    {
        JsonElement asked = JsonElement.Parse(line);
        string mark = Text(asked, "mark")!;
        return new Asked(
            Text(asked, "case") ?? throw new FormatException(), asked.GetProperty("round").GetInt32(),
            Enum.GetNames<CheckerMark>().Contains(mark, StringComparer.Ordinal) ? Enum.Parse<CheckerMark>(mark) : throw new FormatException(),
            mark != nameof(CheckerMark.Failed) || Text(asked, "code") == CheckerRun.TooLateCode, Text(asked, "model"),
            TimeSpan.FromMilliseconds(asked.GetProperty("milliseconds").GetInt64()), Number(asked, "tokensIn"), Number(asked, "tokensOut"));
    }

    private static string? Text(JsonElement of, string name) => of.GetProperty(name).GetString();

    private static long? Number(JsonElement of, string name) => of.GetProperty(name) is { ValueKind: not JsonValueKind.Null } number ? number.GetInt64() : null;

    /// <summary>What was answered of a case, by its marks.</summary>
    private static (CheckerMark Mark, int Count)[] Tally(Asked[] side, string id) =>
        [.. side.Where(one => one.Case == id && one.Mark != CheckerMark.Failed).GroupBy(one => one.Mark).OrderBy(same => same.Key).Select(same => (same.Key, same.Count()))];

    /// <summary>By share, since the two may have had other numbers of rounds.</summary>
    private static bool Differ((CheckerMark Mark, int Count)[] one, (CheckerMark Mark, int Count)[] other)
    {
        int ones = one.Sum(mark => mark.Count);
        int others = other.Sum(mark => mark.Count);
        return !one.Select(mark => (mark.Mark, mark.Count * others)).SequenceEqual(other.Select(mark => (mark.Mark, mark.Count * ones)));
    }

    private static string Said((CheckerMark Mark, int Count)[] tally) =>
        string.Join(", ", tally.Select(mark => string.Create(CultureInfo.InvariantCulture, $"{mark.Count} {CheckerReport.Name(mark.Mark)}")));

    private static string Average(IEnumerable<long?> numbers) => numbers.Average() is double average ? average.ToString("0", CultureInfo.InvariantCulture) : "none";

    /// <summary>The names of what answered, as they may stand in a table.</summary>
    private static string Named(IEnumerable<string?> models)
    {
        string[] names = [.. models.OfType<string>().Distinct().Order(StringComparer.Ordinal)];
        return names.Length > 0 && Array.TrueForAll(names, Plain().IsMatch) ? string.Join(" and ", names) : "not said";
    }

    [GeneratedRegex(@"\A[A-Za-z0-9 ,.\[\]-]{1,200}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();
}
