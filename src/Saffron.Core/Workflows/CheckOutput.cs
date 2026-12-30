using System.Globalization;
using System.Text;
using System.Text.Json;
using Saffron.Core.Projects;

namespace Saffron.Core.Workflows;

/// <summary>How one project's part of a check ended (feature 0051, AC-16).</summary>
public enum CheckPartEnd
{
    /// <summary>It ran to its end, with an exit code.</summary>
    Exited,

    /// <summary>It ran past its time.</summary>
    TimedOut,

    /// <summary>Its folder was usable at the thread's start and isn't now, or the files that gave its line are gone: nothing ran.</summary>
    Lost,
}

/// <summary>One project's part of a check, as it ended. Its folder and its output are the user's (confidential): never logged.</summary>
public sealed record CheckPart(string Folder, string Kind, CheckPartEnd End, int? ExitCode)
{
    /// <summary>The end of what it printed, whole lines; empty for a lost one.</summary>
    public string Output { get; init; } = string.Empty;

    /// <summary><see cref="Output"/> is the end of a longer one.</summary>
    public bool Cut { get; init; }

    /// <summary>What Saffron adds of one that seems not to have started (AC-26).</summary>
    public string? Note { get; init; }

    /// <summary>How long it had, for one that ran past its time.</summary>
    public TimeSpan Limit { get; init; }

    /// <summary>The tree of the thread's folder, only when it was the same before and after the part ran (AC-15); null otherwise.</summary>
    public string? Tree { get; init; }

    /// <summary>It isn't run in this check: it had passed before, on the very files this one runs on (AC-15). Its end is that run's.</summary>
    public bool Earlier { get; init; }

    public bool Passed => End == CheckPartEnd.Exited && ExitCode == 0;

    public override string ToString() => $"{nameof(CheckPart)} {{ {Kind}, {End}, {ExitCode} }}";
}

/// <summary>How a project's part of a stored check ended, for what later ones run (AC-14 and AC-15).</summary>
/// <param name="Tree">The files it ran on, when they were the same before and after it; null otherwise.</param>
internal sealed record CheckResult(string Folder, bool Passed, bool IsLost, string? Tree)
{
    public override string ToString() => $"{nameof(CheckResult)} {{ {Passed}, {IsLost} }}";
}

/// <summary>
/// What a run of <c>project.commands.check</c> over the projects of a repository returns (feature 0051, AC-16 and AC-17): a run step's fields, and
/// beside them each part's own record. Each part is judged from its own output; nothing is read back from the joined one.
/// </summary>
public static class CheckOutput
{
    /// <summary>The records, in the parts' order.</summary>
    public const string Projects = "projects";

    /// <summary>How many projects Saffron found, run or not.</summary>
    public const string Found = "projects_found";

    /// <summary>What was covered and what wasn't, in Saffron's sentences (<see cref="CheckCoverage"/>).</summary>
    public const string Coverage = "coverage";

    private const string FolderField = "folder";
    private const string KindField = "kind";
    private const string EndField = "end";
    private const string CutField = "cut";
    private const string CutShortField = "cut_short";
    private const string CountsField = "counts";
    private const string SuitesField = "suites";
    private const string NodeTestsField = "node_tests";
    private const string PlatformTestsField = "platform_tests";
    private const string TreeField = "tree";
    private const string EarlierField = "earlier";
    private const string AtField = "at";
    private const string LengthField = "length";
    private const string NotJudgedField = "not_judged";

    private const string ExitedName = "exited";
    private const string TimedOutName = "timed_out";
    private const string LostName = "lost";

    /// <summary>The fields a run step keeps for Saffron alone: no reply shows them, since its summary says what they hold.</summary>
    public static bool IsOwnField(string name) => name is RunStepOutput.NoteField or Projects or Found or Coverage;

    /// <summary>The step's output for <paramref name="parts"/>, in the parts' order.</summary>
    /// <param name="found">How many projects Saffron found.</param>
    public static JsonElement Of(IReadOnlyList<CheckPart> parts, int found, CheckCoverage coverage, int mostCharacters = Commands.OutputTail.RunStepCharacters)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(coverage);
        (string output, (int At, int Length)[] places) = Joined(parts, mostCharacters);
        TestFailures[] failures = [.. parts.Select(part => TestFailures.Of(part.End == CheckPartEnd.Exited ? part.ExitCode : null, part.Output, part.Cut))];
        string? note = NoteOf(parts);
        return RunStepOutput.Written(writer =>
        {
            RunStepOutput.WriteExit(writer, RunStepOutput.ExitCode, CodeOf(parts));
            writer.WriteString(RunStepOutput.SummaryField, string.Join(' ', [Ran(parts, found), .. note is null ? (string[])[] : [note], .. coverage.Sentences]));
            writer.WriteString(RunStepOutput.OutputField, output);
            RunStepOutput.WriteNames(writer, RunStepOutput.Failures, parts.SelectMany((part, index) => failures[index].Names.Select(name => Named(part.Folder, name))));
            writer.WriteBoolean(RunStepOutput.FailuresKnown, parts.Count > 0 && parts.All(part => part.End != CheckPartEnd.Lost) && failures.All(each => each.Known));
            if (note is not null)
            {
                writer.WriteString(RunStepOutput.NoteField, note);
            }

            writer.WriteStartArray(Projects);
            for (int index = 0; index < parts.Count; index++)
            {
                WritePart(writer, parts[index], failures[index], places[index]);
            }

            writer.WriteEndArray();
            writer.WriteNumber(Found, found);
            coverage.Write(writer, Coverage);
        });
    }

    /// <summary>What Saffron adds of the parts that seem not to have started, each after its folder; null when there is none.</summary>
    internal static string? NoteOf(IReadOnlyList<CheckPart> parts) =>
        string.Join(' ', parts.Where(part => part.Note is not null).Select(part => $"{CheckCoverage.ProjectName(part.Folder)}: {part.Note}")) is { Length: > 0 } notes ? notes : null;

    private static void WritePart(Utf8JsonWriter writer, CheckPart part, TestFailures failures, (int At, int Length) place)
    {
        writer.WriteStartObject();
        writer.WriteString(FolderField, part.Folder);
        writer.WriteString(KindField, part.Kind);
        writer.WriteString(EndField, part.End switch { CheckPartEnd.Exited => ExitedName, CheckPartEnd.TimedOut => TimedOutName, _ => LostName });
        RunStepOutput.WriteExit(writer, RunStepOutput.ExitCode, part.ExitCode);
        RunStepOutput.WriteNames(writer, RunStepOutput.Failures, failures.Names);
        writer.WriteBoolean(RunStepOutput.FailuresKnown, failures.Known);
        writer.WriteBoolean(CutField, part.Cut);
        writer.WriteBoolean(CutShortField, TestFailures.SaysCutShort(part.Output));
        if (TestCounts.Of(part.Output) is TestCounts counts)
        {
            writer.WriteStartObject(CountsField);
            writer.WriteNumber(SuitesField, counts.Suites);
            writer.WriteNumber(NodeTestsField, counts.NodeTests);
            writer.WriteNumber(PlatformTestsField, counts.PlatformTests);
            writer.WriteEndObject();
        }

        if (part.Tree is not null)
        {
            writer.WriteString(TreeField, part.Tree);
        }

        if (part.Earlier)
        {
            writer.WriteBoolean(EarlierField, true);
        }

        writer.WriteNumber(AtField, place.At);
        writer.WriteNumber(LengthField, place.Length);
        writer.WriteEndObject();
    }

    /// <summary>
    /// AC-17: <paramref name="own"/> (what <see cref="Of"/> made) judged against <paramref name="baseline"/>, part by part, each from its own stored counts and failures by the rules of
    /// <see cref="RunStepOutput.WithBaseline"/>. <c>new_exit_code</c> is 0 only when a part ran, each that ran is judged as 0 and none is lost.
    /// </summary>
    public static JsonElement WithBaseline(JsonElement own, JsonElement? baseline)
    {
        IReadOnlyList<Record> parts = RecordsOf(own);
        Dictionary<string, Record> before = new(StringComparer.Ordinal);
        foreach (Record part in baseline is JsonElement ran ? RecordsOf(ran) : [])
        {
            before.TryAdd(part.Folder, part);
        }

        Judgement[] judged = [.. parts.Select(part => RunStepOutput.Judge(part.ToJudge, part.End == LostName ? null : before.GetValueOrDefault(part.Folder) is { End: not LostName } earlier ? earlier.ToJudge : null))];
        string[] unjudged = [.. parts.Select((part, index) => judged[index].NotJudged is string why ? $"{CheckCoverage.ProjectName(part.Folder)}, {why}" : null).OfType<string>()];
        return RunStepOutput.Written(writer =>
        {
            foreach (JsonProperty property in own.EnumerateObject())
            {
                if (property.NameEquals(RunStepOutput.SummaryField) && unjudged.Length > 0)
                {
                    writer.WriteString(RunStepOutput.SummaryField, property.Value.GetString() + RunStepOutput.NotJudged + string.Join("; ", unjudged) + ".");
                }
                else if (property.NameEquals(Projects))
                {
                    WriteJudged(writer, property.Value, judged);
                }
                else
                {
                    property.WriteTo(writer);
                }
            }

            RunStepOutput.WriteNames(writer, RunStepOutput.BaselineFailures, before.Values.SelectMany(part => part.Failures.Select(name => Named(part.Folder, name))));
            RunStepOutput.WriteNames(writer, RunStepOutput.NewFailures, parts.SelectMany((part, index) => judged[index].Added.Select(name => Named(part.Folder, name))));
            RunStepOutput.WriteExit(writer, RunStepOutput.NewExitCode, parts.Count == 0 || parts.Any(part => part.End == LostName) ? 1
                : parts.Any(part => part.End == TimedOutName) ? null
                : judged.Select(each => each.ExitCode).FirstOrDefault(code => code != 0, 0));
        });
    }

    private static void WriteJudged(Utf8JsonWriter writer, JsonElement records, Judgement[] judged)
    {
        writer.WriteStartArray(Projects);
        int index = 0;
        foreach (JsonElement record in records.EnumerateArray())
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in record.EnumerateObject())
            {
                property.WriteTo(writer);
            }

            Judgement each = judged[index++];
            RunStepOutput.WriteNames(writer, RunStepOutput.NewFailures, each.Added);
            RunStepOutput.WriteExit(writer, RunStepOutput.NewExitCode, each.ExitCode);
            if (each.NotJudged is not null)
            {
                writer.WriteString(NotJudgedField, each.NotJudged);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// AC-16: the last lines of a run step's output, <paramref name="most"/> with the headings, as an agent step and the question before the change are given them: of several parts, each under
    /// its folder, the lines shared among those that failed first. Which text is a part's is known from its record, never from the text. Null when <paramref name="output"/> is not of several parts.
    /// </summary>
    public static string? LastLines(JsonElement output, int most)
    {
        IReadOnlyList<Record> parts = RecordsOf(output);
        string text = TextOf(output);
        List<(Record Part, string Text)> shown = [.. parts.Where(part => part.End != LostName && !part.Earlier).OrderBy(part => part.At).Select(part => (part, part.At >= 0 && part.Length >= 0 && (long)part.At + part.Length <= text.Length ? text.Substring(part.At, part.Length) : string.Empty))];
        if (shown.Count == 0)
        {
            return null;
        }

        // A heading each, and the line that says how many were left out.
        int[] lines = Shared([.. shown.Select(each => LinesIn(each.Text))], [.. shown.Select(each => each.Part.Failed)], Math.Max(0, most - (2 * shown.Count)));
        return string.Concat(shown.Select((each, index) => HeadingOf(each.Part.Folder, each.Part.Kind) + Ended(RunStepOutput.LastLines(each.Text, lines[index]))));
    }

    /// <summary>AC-22: "2 of 6 projects: infra/, mcp/." of an output of several parts, those that didn't pass, hidden characters in a name as codes, as the card has them (AC-25); null for any other, and when none failed.</summary>
    public static string? FailedProjects(JsonElement output)
    {
        string[] failed = [.. RecordsOf(output).Where(part => part.Failed)
            .Select(part => part.Folder.Length == 0 ? CheckCoverage.TopFolder : CheckCoverage.Quoted(Text.ServerText.OnOneLine(part.Folder), "/"))];
        if (failed.Length == 0 || !output.TryGetProperty(Found, out JsonElement count) || count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out int found) || found < 2)
        {
            return null;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{failed.Length} of {found} projects: {string.Join(", ", failed)}.");
    }

    /// <summary>"2 of 6 projects ran: backend passed, frontend failed (exited 1)."</summary>
    private static string Ran(IReadOnlyList<CheckPart> parts, int found)
    {
        List<CheckPart> ran = [.. parts.Where(part => part.End != CheckPartEnd.Lost && !part.Earlier)];
        string counted = string.Create(CultureInfo.InvariantCulture, $"{ran.Count} of {found} {(found == 1 ? "project" : "projects")} ran");
        return ran.Count == 0 ? counted + "." : counted + ": " + string.Join(", ", ran.Select(part => CheckCoverage.ProjectName(part.Folder) + part switch
        {
            { End: CheckPartEnd.TimedOut } => string.Create(CultureInfo.InvariantCulture, $" timed out after {(long)part.Limit.TotalSeconds} s"),
            { ExitCode: 0 } => " passed",
            _ => string.Create(CultureInfo.InvariantCulture, $" failed (exited {part.ExitCode})"),
        })) + ".";
    }

    /// <summary>AC-16: 0 only when a part ran, each that ran ended with 0 and none was lost; null when one ran past its time; else the first other code.</summary>
    internal static int? CodeOf(IReadOnlyList<CheckPart> parts) =>
        parts.Count == 0 || parts.Any(part => part.End == CheckPartEnd.Lost) ? 1
        : parts.Any(part => part.End == CheckPartEnd.TimedOut) ? null
        : parts.Select(part => part.ExitCode).FirstOrDefault(code => code != 0, 0);

    /// <summary>The parts' texts under their folders, the failed ones last, the characters shared among the failed ones first.</summary>
    private static (string Output, (int At, int Length)[] Places) Joined(IReadOnlyList<CheckPart> parts, int most)
    {
        // What a project printed is judged as it is; here it stands under headings, which it must not pass for (infosec L-1).
        string[] printed = [.. parts.Select(part => HeadingGuard.Of(part.Output))];
        int[] kept = Shared([.. printed.Select(text => text.Length)], [.. parts.Select(part => !part.Passed)], most);
        (int At, int Length)[] places = new (int, int)[parts.Count];
        StringBuilder joined = new();
        foreach (int index in Enumerable.Range(0, parts.Count).Where(index => parts[index].End != CheckPartEnd.Lost && !parts[index].Earlier).OrderBy(index => !parts[index].Passed))
        {
            joined.Append(HeadingOf(parts[index].Folder, parts[index].Kind));
            string text = WholeLinesFrom(printed[index], kept[index]);
            places[index] = (joined.Length, text.Length);
            joined.Append(Ended(text));
        }

        return (joined.ToString(), places);
    }

    /// <summary>The last whole lines of <paramref name="text"/> that fit in <paramref name="most"/> characters.</summary>
    private static string WholeLinesFrom(string text, int most)
    {
        if (text.Length <= most)
        {
            return text;
        }

        int line = text.IndexOf('\n', text.Length - most - 1);
        return line < 0 ? string.Empty : text[(line + 1)..];
    }

    /// <summary>
    /// <paramref name="most"/> shared among <paramref name="wanted"/>: those that are <paramref name="first"/> get theirs before the others, and among equals none gets
    /// less than another that has more than it needs could leave it.
    /// </summary>
    internal static int[] Shared(IReadOnlyList<int> wanted, IReadOnlyList<bool> first, int most)
    {
        int[] given = new int[wanted.Count];
        int left = most;
        foreach (bool turn in (ReadOnlySpan<bool>)[true, false])
        {
            int[] these = [.. Enumerable.Range(0, wanted.Count).Where(index => first[index] == turn).OrderBy(index => wanted[index])];
            for (int at = 0; at < these.Length; at++)
            {
                given[these[at]] = Math.Min(wanted[these[at]], left / (these.Length - at));
                left -= given[these[at]];
            }
        }

        return given;
    }

    internal static string HeadingOf(string folder, string kind) =>
        $"== {CheckCoverage.FolderName(folder)}{(PartKinds.Shown(kind) is { Length: > 0 } shown ? $" ({shown})" : string.Empty)} ==\n";

    private static string Ended(string text) => text.Length == 0 || text[^1] == '\n' ? text : text + "\n";

    private static int LinesIn(string text) => text.Count(character => character == '\n') + (text.Length > 0 && text[^1] != '\n' ? 1 : 0);

    private static string Named(string folder, string failure) => $"{CheckCoverage.ProjectName(folder)}: {failure}";

    private static string TextOf(JsonElement output) =>
        output.ValueKind == JsonValueKind.Object && output.TryGetProperty(RunStepOutput.OutputField, out JsonElement text) && text.ValueKind == JsonValueKind.String ? text.GetString()! : string.Empty;

    /// <summary>Each part of a stored check; none for the output of anything else.</summary>
    internal static IReadOnlyList<CheckResult> ResultsOf(JsonElement output) =>
        [.. RecordsOf(output).Select(part => new CheckResult(part.Folder, !part.Failed, part.End == LostName, part.Tree))];

    /// <summary>A part's stored record, as far as it can be read: what is missing or of another kind reads as not known, never as a pass.</summary>
    private sealed record Record(string Folder, string Kind, string End, int? ExitCode, IReadOnlyList<string> Failures, bool Known, bool Cut, bool CutShort, TestCounts? Counts, int At, int Length)
    {
        public string? Tree { get; init; }

        public bool Earlier { get; init; }

        public bool Failed => End != ExitedName || ExitCode != 0;

        public ToJudge ToJudge => new(End == ExitedName ? ExitCode : null, Failures, Known, Counts) { Cut = Cut, CutShort = CutShort };
    }

    private static IReadOnlyList<Record> RecordsOf(JsonElement output)
    {
        if (output.ValueKind != JsonValueKind.Object || !output.TryGetProperty(Projects, out JsonElement projects) || projects.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. projects.EnumerateArray().Where(part => part.ValueKind == JsonValueKind.Object).Select(part =>
        {
            (List<string> failures, bool known) = RunStepOutput.FailuresOf(part);
            int? exit = Int(part, RunStepOutput.ExitCode);
            string end = Text(part, EndField);
            return new Record(
                Text(part, FolderField), Text(part, KindField), end == ExitedName && exit is null ? LostName : end, exit, failures, known, !IsFalse(part, CutField), !IsFalse(part, CutShortField),
                part.TryGetProperty(CountsField, out JsonElement counts) && counts.ValueKind == JsonValueKind.Object
                    && Int(counts, SuitesField) is int suites && Int(counts, NodeTestsField) is int node && Int(counts, PlatformTestsField) is int platform ? new TestCounts(suites, node, platform) : null,
                Int(part, AtField) ?? -1, Int(part, LengthField) ?? -1)
            {
                Tree = Text(part, TreeField) is { Length: > 0 } tree ? tree : null,
                Earlier = part.TryGetProperty(EarlierField, out JsonElement earlier) && earlier.ValueKind == JsonValueKind.True,
            };
        })];

        static string Text(JsonElement of, string name) => of.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
        static int? Int(JsonElement of, string name) => of.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;
        static bool IsFalse(JsonElement of, string name) => of.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.False;
    }
}
