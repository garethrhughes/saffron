using System.Text.Json;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Workflows;

/// <summary>
/// Feature 0023, AC-8 to AC-10 (ADR 0067, point 5): a workflow that runs the project's check runs it once on the starting tree,
/// before its first step, and asks before going on when it already fails. Built as Saffron's own blocks put before the
/// workflow's, so the cursor, the events, the gate and a restart work as they do for any step; never written in a file.
/// </summary>
public static class StartingCheck
{
    /// <summary>The run step's reserved id: its events, its output and "baseline.exit_code".</summary>
    public const string StepId = "baseline";

    /// <summary>The gate's reserved id.</summary>
    public const string GateId = "baseline-gate";

    /// <summary>The project command it runs.</summary>
    public const string Command = "check";

    /// <summary>The run row's name in the stage list (AC-8).</summary>
    public const string RowName = "Check before the change";

    /// <summary>The gate's title, its row's name in the stage list, and its card's title (AC-9).</summary>
    public const string GateTitle = "The check fails before any change.";

    /// <summary>What the stage list and the report say once the user carried on past it (AC-9).</summary>
    public const string FailedNote = "The check failed before the change.";

    /// <summary>The one answer besides Stop: Carry on.</summary>
    public const string CarryOn = GateAnswers.Accept;

    /// <summary>A file's step id that would take one of Saffron's own: refused by the parser.</summary>
    public static bool IsOwnId(string id) => id is StepId or GateId;

    /// <summary>
    /// Whether <paramref name="definition"/> starts with the check: it has a run of <c>project.commands.check</c> and the
    /// thread's copy of the project's commands has one, so an optional check the project lacks is skipped and not run (ADR 0064).
    /// A workflow whose first block is that run already checks the starting tree: it gets no check before it.
    /// </summary>
    public static bool Applies(WorkflowDefinition definition, IReadOnlyDictionary<string, string> commands)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(commands);
        return commands.ContainsKey(Command)
            && definition.Steps is not [RunBlock { ProjectCommand: Command }, ..]
            && definition.AllBlocks().OfType<RunBlock>().Any(step => step.ProjectCommand == Command);
    }

    /// <summary><paramref name="definition"/> with the check and its question before its first block.</summary>
    /// <param name="optional">
    /// Feature 0034, AC-8: put after <c>command-finder</c>, whose commands are not known yet. The check is skipped when it found
    /// none, as an optional check is (ADR 0064), and its question is then not asked.
    /// </param>
    public static WorkflowDefinition Before(WorkflowDefinition definition, bool optional = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Reference exitCode = new(ReferenceKind.Step, StepId, [RunStepOutput.ExitCode]);
        Condition failed = new AnyCondition(
        [
            new CompareCondition(exitCode, CompareOp.NotEqual, new Literal(LiteralKind.Number, "0")),
            new CompareCondition(exitCode, CompareOp.Equal, new Literal(LiteralKind.Null, "null")),
        ]);
        GateBlock asks = new(GateId, 0, [new Reference(ReferenceKind.Step, StepId, [RunStepOutput.OutputField])], [CarryOn]) { Own = true };
        RunBlock check = new(StepId, 0, RunBlock.ProjectCommandsPrefix + Command, []) { Own = true, Optional = optional };
        IfBlock when = new(null, 0, failed, [asks], []) { Own = true };
        if (optional)
        {
            // A check passed over has no exit code, which reads as failed: its question is asked only when it ran.
            when = new IfBlock(null, 0, new SkippedCondition(StepId), [], [when]) { Own = true };
        }

        return definition with { Steps = [check, when, .. definition.Steps] };
    }

    /// <summary>Whether the check's output says it failed: a non-zero exit, or none (it ran past its time).</summary>
    public static bool Failed(JsonElement output) =>
        output.ValueKind == JsonValueKind.Object
        && (!output.TryGetProperty(RunStepOutput.ExitCode, out JsonElement code) || code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out int exit) || exit != 0);

    /// <summary>The check's output text, or empty.</summary>
    public static string OutputOf(JsonElement output) => TextOf(output, RunStepOutput.OutputField);

    /// <summary>Feature 0051, AC-28: what Saffron adds of a check that seems not to have started; null when it has none.</summary>
    public static string? NoteOf(JsonElement output) => TextOf(output, RunStepOutput.NoteField) is { Length: > 0 } note ? note : null;

    private static string TextOf(JsonElement output, string field) =>
        output.ValueKind == JsonValueKind.Object && output.TryGetProperty(field, out JsonElement text) && text.ValueKind == JsonValueKind.String
            ? text.GetString() ?? string.Empty
            : string.Empty;
}
