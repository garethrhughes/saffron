using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Saffron.Core.Workflows;

/// <summary>One step execution a report lists (feature 0016, section 8): the step, who or what ran it, its round, its outcome and what it returned.</summary>
/// <param name="Doer">"agent &lt;name&gt;", or the block's kind for a step that is not an agent's.</param>
/// <param name="Round">The round of the innermost loop it ran in; null outside a loop.</param>
/// <param name="Outcome">completed, failed, interrupted, skipped, or running for one that has not ended.</param>
/// <param name="Output">What a completed execution returned; null otherwise.</param>
/// <param name="Note">A line under its outcome: why a step was skipped when no condition did it (ADR 0064); null for none.</param>
public sealed record ReportExecution(string Step, string Doer, int? Round, string Outcome, JsonElement? Output, string? Note = null)
{
    /// <summary>The note is said at the top of the report too, once: what the reader mustn't miss.</summary>
    public bool IsSaidFirst { get; init; } = true;
}

/// <summary>
/// A workflow's <c>report</c> (feature 0016, section 8; ADR 0058, point 8): its file name, and its Markdown, each step execution
/// in order with its round, outcome and returned fields as a step is sent them (4a, section 4.3), a run step's exit code and
/// summary only. Pure. The content is the
/// thread's own (confidential): written into the user's folder, never logged.
/// </summary>
public static class WorkflowReport
{
    /// <summary>How much of the thread's id names the file: its last characters, the random part of a version 7 GUID (its first are the time).</summary>
    public const int IdCharacters = 8;

    /// <summary>The only fields of a <c>run</c> step a report keeps: never its <c>output</c> (infosec of stream D, L-3).</summary>
    private static readonly HashSet<string> RunFields = new(StringComparer.Ordinal) { "exit_code", "summary" };

    /// <summary>The line of a report whose workflow has run no step: not reached by a workflow, whose report comes after a step.</summary>
    public const string NothingRan = "No step has run.";

    /// <summary><c>&lt;yyyy-MM-dd&gt;-&lt;last 8 of the thread id&gt;.md</c>.</summary>
    public static string FileName(DateOnly date, string threadId)
    {
        ArgumentNullException.ThrowIfNull(threadId);
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "-" + threadId[^Math.Min(IdCharacters, threadId.Length)..] + ".md";
    }

    /// <summary>
    /// The report: its <paramref name="headline"/> when the workflow's report has one (infosec's final review of 4c, M-1:
    /// the first thing it says), then <c># name</c>, the date, then <c>## n. step (round r)</c>, its doer and outcome, and
    /// each returned field.
    /// </summary>
    public static string Compose(string workflowName, DateOnly date, IReadOnlyList<ReportExecution> executions, string? headline = null)
    {
        ArgumentNullException.ThrowIfNull(workflowName);
        ArgumentNullException.ThrowIfNull(executions);
        StringBuilder report = new();
        if (headline is not null)
        {
            report.Append(headline).Append("\n\n");
        }

        // Infosec of 697f054, L-1: a step skipped for want of its command is said at the top, after the headline, once.
        foreach (string note in executions.Where(execution => execution.IsSaidFirst).Select(execution => execution.Note).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            report.Append(note).Append("\n\n");
        }

        report.Append("# ").Append(workflowName).Append("\n\n").Append(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("\n\n");
        if (executions.Count == 0)
        {
            return report.Append(NothingRan).Append('\n').ToString();
        }

        for (int index = 0; index < executions.Count; index++)
        {
            ReportExecution execution = executions[index];
            report.Append("## ").Append((index + 1).ToString(CultureInfo.InvariantCulture)).Append(". ").Append(execution.Step);
            if (execution.Round is int round)
            {
                report.Append(" (round ").Append(round.ToString(CultureInfo.InvariantCulture)).Append(')');
            }

            report.Append("\n\n").Append(execution.Doer).Append(", ").Append(execution.Outcome).Append("\n\n");
            if (execution.Note is string note)
            {
                report.Append(note).Append("\n\n");
            }

            if (execution.Output is { ValueKind: JsonValueKind.Object } output)
            {
                foreach (JsonProperty field in output.EnumerateObject())
                {
                    if (execution.Doer == RunBlock.KindName && !RunFields.Contains(field.Name))
                    {
                        // Infosec of stream D, L-3: a command's output stays out of a file that may be checked in.
                        continue;
                    }

                    report.Append(StepMessage.Fenced(field.Name, field.Value)).Append("\n\n");
                }
            }
        }

        // One line break ends the file, not the blank line between parts.
        return report.ToString().TrimEnd('\n') + "\n";
    }
}
