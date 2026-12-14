using System.Globalization;
using System.Text.Json;

namespace Saffron.Core.Workflows;

/// <summary>
/// What a <c>run</c> step returns (feature 0016, section 6; ADR 0058, point 5): <c>{ exit_code, summary, output }</c>, kept on its
/// <c>step_finished</c> like an agent's returned JSON. <c>summary</c> is Saffron's own sentence (DQ-169, a placeholder);
/// <c>output</c> is the command's, confidential: never logged.
/// </summary>
public static class RunStepOutput
{
    public const string ExitCode = "exit_code";
    public const string SummaryField = "summary";
    public const string OutputField = "output";

    /// <summary>Each field's type, for the thread's returned block and a gate's shown field.</summary>
    public static IReadOnlyDictionary<string, string> Types { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal) { [ExitCode] = "number", [SummaryField] = "text", [OutputField] = "text" };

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

    /// <summary>The step's output: the three fields in this order, <c>exit_code</c> null when the command ran past its time.</summary>
    public static JsonElement Of(int? exitCode, string summary, string output)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(output);
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            if (exitCode is int code)
            {
                writer.WriteNumber(ExitCode, code);
            }
            else
            {
                writer.WriteNull(ExitCode);
            }

            writer.WriteString(SummaryField, summary);
            writer.WriteString(OutputField, output);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }
}
