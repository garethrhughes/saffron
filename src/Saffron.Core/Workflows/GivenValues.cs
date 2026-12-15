using System.Globalization;
using System.Text.Json;
using Saffron.Core.Threads;

namespace Saffron.Core.Workflows;

/// <summary>
/// What an agent step is given for a step's field through <c>with:</c> (feature 0026, AC-2 and AC-3, as decided in its
/// second round): the one rule the composer and Stages share, so Stages shows what the agent was sent.
/// <list type="bullet">
/// <item>A run step's <c>output</c> is cut to its last lines (<see cref="RunStepOutput.ForAgent"/>).</item>
/// <item>A step passed over in its latest execution gives the fields of the round it last ran in, after a first line that
/// says so (<see cref="PassedOverMark"/>). A condition never reads them: it reads null, as before.</item>
/// </list>
/// Confidential (returned fields): never logged.
/// </summary>
public static class GivenValues
{
    /// <summary>
    /// The first line of a passed-over step's value; {0} is the round it is from, {1} the loop's name (feature 0026, round 3:
    /// the id of the loop's first step, or <see cref="UnnamedLoop"/>), so a loop inside a loop says which round it means.
    /// </summary>
    public const string PassedOverFormat = "(from round {0} of {1}; passed over since)";

    /// <summary>The loop's name in the mark when its first step has no id.</summary>
    public const string UnnamedLoop = "the loop";

    /// <summary>The first line of a passed-over step's value from a run outside any loop.</summary>
    public const string PassedOverOutsideARound = "(from an earlier run; passed over since)";

    private static readonly System.Text.CompositeFormat PassedOverComposite = System.Text.CompositeFormat.Parse(PassedOverFormat);

    /// <summary>The line that marks a passed-over step's value as from <paramref name="round"/> of <paramref name="loop"/>.</summary>
    public static string PassedOverMark(int? round, string loop) => round is int number
        ? string.Format(CultureInfo.InvariantCulture, PassedOverComposite, number, loop)
        : PassedOverOutsideARound;

    /// <summary>The name of the innermost loop around <paramref name="step"/>: its first step's id, or <see cref="UnnamedLoop"/>.</summary>
    public static string LoopOf(WorkflowDefinition definition, string step)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return InnermostLoop(definition.Steps, step, around: null) is { Steps: [{ Id: string first }, ..] } ? first : UnnamedLoop;
    }

    private static LoopBlock? InnermostLoop(IReadOnlyList<WorkflowBlock> blocks, string step, LoopBlock? around)
    {
        foreach (WorkflowBlock block in blocks)
        {
            if (string.Equals(block.Id, step, StringComparison.Ordinal))
            {
                return around;
            }

            LoopBlock? found = block switch
            {
                LoopBlock loop => InnermostLoop(loop.Steps, step, loop),
                IfBlock branch => InnermostLoop(branch.Steps, step, around) ?? InnermostLoop(branch.Else, step, around),
                _ => null,
            };
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// The value <paramref name="reference"/> (a step's field) gives an agent step: from <paramref name="output"/>, the step's
    /// latest completed output, or null when it has none. <paramref name="passedOver"/>: the step's latest execution is a skip;
    /// <paramref name="round"/>: the round its output is from.
    /// </summary>
    public static JsonElement? ForAgent(WorkflowDefinition definition, Reference reference, JsonElement? output, bool passedOver, int? round)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(reference);
        if (output is not JsonElement whole || StepMessage.Field(whole, reference.Fields) is not JsonElement value)
        {
            return null;
        }

        JsonElement given = value.ValueKind == JsonValueKind.String
            && reference.Fields is [RunStepOutput.OutputField]
            && definition.AllBlocks().OfType<RunBlock>().Any(run => run.Id == reference.Name)
            ? JsonSerializer.SerializeToElement(RunStepOutput.ForAgent(value.GetString() ?? string.Empty), EventJson.Default.String)
            : value;
        return passedOver
            ? JsonSerializer.SerializeToElement(PassedOverMark(round, LoopOf(definition, reference.Name)) + "\n" + StepMessage.Shown(given), EventJson.Default.String)
            : given;
    }
}
