using System.Globalization;
using System.Text.Json;

namespace Saffron.Core.Workflows;

/// <summary>
/// What a <c>run</c> step returns (feature 0016, section 6; ADR 0058, point 5): <c>{ exit_code, summary, output }</c>, and since
/// feature 0028 <c>failures</c> and <c>failures_known</c> (with a <c>baseline:</c>, also <c>baseline_failures</c>,
/// <c>new_failures</c> and <c>new_exit_code</c>), kept on its
/// <c>step_finished</c> like an agent's returned JSON. <c>summary</c> is Saffron's own sentence (DQ-169, a placeholder);
/// <c>output</c> is the command's, confidential: never logged.
/// </summary>
public static class RunStepOutput
{
    public const string ExitCode = "exit_code";
    public const string SummaryField = "summary";
    public const string OutputField = "output";

    /// <summary>Feature 0051, AC-26: what Saffron adds of a command that seems not to have started; there only when it has one, and never found by its text.</summary>
    public const string NoteField = "note";

    /// <summary>Feature 0028, AC-2: the failing tests the output names (<see cref="TestFailures"/>).</summary>
    public const string Failures = "failures";

    /// <summary>Feature 0028, AC-2: whether <see cref="Failures"/> was read from the output, or the exit code was 0.</summary>
    public const string FailuresKnown = "failures_known";

    /// <summary>Feature 0028, AC-3: the baseline step's <see cref="Failures"/>.</summary>
    public const string BaselineFailures = "baseline_failures";

    /// <summary>Feature 0028, AC-3: the failures not in the baseline.</summary>
    public const string NewFailures = "new_failures";

    /// <summary>Feature 0028, AC-3: 0 when every failure was already in the baseline, otherwise the command's own exit code.</summary>
    public const string NewExitCode = "new_exit_code";

    /// <summary>The three fields every run step returned before feature 0028: a stored step's output is recognised by them.</summary>
    public static IReadOnlyDictionary<string, string> FirstTypes { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal) { [ExitCode] = "number", [SummaryField] = "text", [OutputField] = "text" };

    /// <summary>Each field's type, in order, for the thread's returned block and a gate's shown field.</summary>
    public static IReadOnlyDictionary<string, string> Types { get; } =
        new Dictionary<string, string>(FirstTypes, StringComparer.Ordinal) { [Failures] = "list", [FailuresKnown] = "boolean" };

    /// <summary>As <see cref="Types"/>, for a step with a <c>baseline:</c> (feature 0028, AC-3).</summary>
    public static IReadOnlyDictionary<string, string> BaselineTypes { get; } =
        new Dictionary<string, string>(Types, StringComparer.Ordinal) { [BaselineFailures] = "list", [NewFailures] = "list", [NewExitCode] = "number" };

    /// <summary>
    /// PLACEHOLDER (DQ-169): "Exited N." under a second, "Exited N after S s." from one second, in whole seconds; a command
    /// stopped at its time limit has no exit code and "Timed out after S s.".
    /// </summary>
    public static string Summary(int? exitCode, TimeSpan took)
    {
        long seconds = (long)took.TotalSeconds;
        return exitCode switch
        {
            null => string.Create(CultureInfo.InvariantCulture, $"Timed out after {seconds} s."),
            int code when seconds < 1 => string.Create(CultureInfo.InvariantCulture, $"Exited {code}."),
            int code => string.Create(CultureInfo.InvariantCulture, $"Exited {code} after {seconds} s."),
        };
    }

    /// <summary>How many of a run's last lines of output an agent step is given through <c>with:</c> (feature 0026, AC-3).</summary>
    public const int MostLinesForAgent = 200;

    /// <summary>
    /// A run's <c>output</c> as an agent step is given it (feature 0026, AC-3): its last <see cref="MostLinesForAgent"/> lines,
    /// after a first line "(N earlier lines left out)" when there were more. The run's own record keeps it whole.
    /// </summary>
    public static string ForAgent(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        int lines = output.Count(character => character == '\n') + (output.Length > 0 && output[^1] != '\n' ? 1 : 0);
        int leftOut = lines - MostLinesForAgent;
        if (leftOut <= 0)
        {
            return output;
        }

        int start = 0;
        for (int skipped = 0; skipped < leftOut; skipped++)
        {
            start = output.IndexOf('\n', start) + 1;
        }

        return string.Create(CultureInfo.InvariantCulture, $"({leftOut} earlier lines left out)\n") + output[start..];
    }

    /// <summary>
    /// The step's output: its fields in the order of <see cref="Types"/>, <c>exit_code</c> null when the command ran past its
    /// time, and the failing tests its output names (feature 0028, AC-2): unknown when the kept output was <paramref name="cut"/>
    /// from a longer one.
    /// </summary>
    /// <param name="note">What Saffron adds of the command (<see cref="NoteField"/>): at the end of the summary, which an agent step reads, and in its own field.</param>
    public static JsonElement Of(int? exitCode, string summary, string output, bool cut = false, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(output);
        TestFailures failures = TestFailures.Of(exitCode, output, cut);
        return Written(writer =>
        {
            WriteExit(writer, ExitCode, exitCode);
            writer.WriteString(SummaryField, note is null ? summary : summary + " " + note);
            writer.WriteString(OutputField, output);
            WriteNames(writer, Failures, failures.Names);
            writer.WriteBoolean(FailuresKnown, failures.Known);
            if (note is not null)
            {
                writer.WriteString(NoteField, note);
            }
        });
    }

    /// <summary>
    /// The first exit code that says a command may not have run to its end (issue #60; ADR 0069, amendment 3): <c>timeout</c>'s
    /// 124 and 125, a shell's 126 and 127 for a program it could not start, and 128 and more for one a signal ended. No runner
    /// Saffron reads uses any of them for a failed test: the highest is cargo's 101.
    /// </summary>
    private const int FirstCodeOfACutRun = 124;

    // (DQ-270): why a check was not judged against its baseline. Saffron's own fixed words, never the output's.
    private const string NotJudged = " Not judged against the baseline: ";
    private const string RunCutShort = "the run may have been cut short";
    private const string OutputTooLong = "its output was too long to keep whole";
    private const string FailuresUnread = "its failing tests couldn't all be read";
    private const string NoBaselineResult = "the baseline has no result";
    private const string BaselineUnread = "the baseline's failing tests couldn't all be read";
    private const string FewerSuites = "fewer test suites than the baseline";
    private const string FewerTests = "fewer tests than the baseline";

    /// <summary>
    /// Feature 0028, AC-3: <paramref name="own"/> (what <see cref="Of"/> made) judged against <paramref name="baseline"/>, the
    /// named earlier run step's latest output, or null when it has none. <c>new_exit_code</c> is 0 when the command exited 0,
    /// or exited non-zero with every failure it named already in the baseline, both sides' failures known (each accounted for
    /// by its runner's own counts, nothing aborted, nothing cut) and as many suites and tests reported as the baseline did, so a
    /// command that stopped early is not judged; otherwise it is the command's own exit code, so a timeout is never 0. An exit
    /// code from <see cref="FirstCodeOfACutRun"/> up is never judged as 0. Saffron never guesses a pass (ADR 0069, point 2 and
    /// amendment 3). A failing check that was not judged says why in its <c>summary</c>, which is what an agent step reads.
    /// <paramref name="cut"/>: the kept output is the end of a longer one.
    /// </summary>
    public static JsonElement WithBaseline(JsonElement own, JsonElement? baseline, bool cut = false)
    {
        int? exitCode = own.TryGetProperty(ExitCode, out JsonElement code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out int exit) ? exit : null;
        (List<string> ownFailures, bool ownKnown) = FailuresOf(own);
        (List<string> before, bool beforeKnown) = baseline is JsonElement ran ? FailuresOf(ran) : ([], false);
        HashSet<string> earlier = new(before, StringComparer.Ordinal);
        List<string> added = [.. ownFailures.Where(name => !earlier.Contains(name))];
        string? unjudged = exitCode switch
        {
            null or 0 => null,
            >= FirstCodeOfACutRun => RunCutShort,
            _ when !ownKnown => cut ? OutputTooLong : TestFailures.SaysCutShort(OutputOf(own)) ? RunCutShort : FailuresUnread,
            _ when baseline is null => NoBaselineResult,
            _ when !beforeKnown => BaselineUnread,
            _ when added.Count > 0 => null,
            _ => TestFailures.LessThan(OutputOf(own), OutputOf(baseline.Value)) switch
            {
                RanLess.Suites => FewerSuites,
                RanLess.Tests => FewerTests,
                _ => null,
            },
        };
        int? judged = unjudged is null && added.Count == 0 && exitCode is not null ? 0 : exitCode;
        return Written(writer =>
        {
            foreach (JsonProperty property in own.EnumerateObject())
            {
                if (unjudged is not null && property.NameEquals(SummaryField))
                {
                    writer.WriteString(SummaryField, property.Value.GetString() + NotJudged + unjudged + ".");
                    continue;
                }

                property.WriteTo(writer);
            }

            WriteNames(writer, BaselineFailures, before);
            WriteNames(writer, NewFailures, added);
            WriteExit(writer, NewExitCode, judged);
        });
    }

    private static string OutputOf(JsonElement output) =>
        output.ValueKind == JsonValueKind.Object && output.TryGetProperty(OutputField, out JsonElement text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()!
            : string.Empty;

    /// <summary>A run output's failures and whether they were read; an output stored before feature 0028 has none it knows of.</summary>
    private static (List<string> Names, bool Known) FailuresOf(JsonElement output)
    {
        if (output.ValueKind != JsonValueKind.Object
            || !output.TryGetProperty(FailuresKnown, out JsonElement known) || known.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !output.TryGetProperty(Failures, out JsonElement names) || names.ValueKind != JsonValueKind.Array)
        {
            return ([], false);
        }

        return ([.. names.EnumerateArray().Where(name => name.ValueKind == JsonValueKind.String).Select(name => name.GetString()!)], known.GetBoolean());
    }

    private static void WriteExit(Utf8JsonWriter writer, string name, int? exitCode)
    {
        if (exitCode is int code)
        {
            writer.WriteNumber(name, code);
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    private static void WriteNames(Utf8JsonWriter writer, string name, IEnumerable<string> names)
    {
        writer.WriteStartArray(name);
        foreach (string each in names)
        {
            writer.WriteStringValue(each);
        }

        writer.WriteEndArray();
    }

    private static JsonElement Written(Action<Utf8JsonWriter> write)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }
}
