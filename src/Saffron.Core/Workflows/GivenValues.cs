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
    /// The first line of a passed-over step's value from a loop inside no other; {0} is the round it is from, {1} the loop's
    /// name (feature 0026, round 3: the id of the loop's first step, or <see cref="UnnamedLoop"/>). A loop inside a loop
    /// says every round (<see cref="PassedOverNestedFormat"/>).
    /// </summary>
    public const string PassedOverFormat = "(from round {0} of {1}; passed over since)";

    /// <summary>The loop's name in the mark when its first step has no id.</summary>
    public const string UnnamedLoop = "the loop";

    /// <summary>
    /// Provisional (DQ-241; feature 0034, AC-11): the first line of a passed-over step's value from a loop inside another. {0}
    /// and {1} are as in <see cref="PassedOverFormat"/> for the innermost loop; {2} is every loop around it, innermost first,
    /// each as <see cref="EnclosingRoundFormat"/> and joined by <see cref="EnclosingRoundSeparator"/>. Every enclosing round
    /// is given, not only the next one out: a round of a middle loop is as ambiguous without its own outer round as the
    /// innermost round is without its.
    /// </summary>
    public const string PassedOverNestedFormat = "(from round {0} of {1}, {2}; passed over since)";

    /// <summary>Provisional (DQ-241): one loop around the innermost in <see cref="PassedOverNestedFormat"/>; {0} its round, {1} its name.</summary>
    public const string EnclosingRoundFormat = "in round {0} of {1}";

    /// <summary>Between the enclosing rounds of <see cref="PassedOverNestedFormat"/>.</summary>
    public const string EnclosingRoundSeparator = ", ";

    /// <summary>The first line of a passed-over step's value from a run outside any loop.</summary>
    public const string PassedOverOutsideARound = "(from an earlier run; passed over since)";

    private static readonly System.Text.CompositeFormat PassedOverComposite = System.Text.CompositeFormat.Parse(PassedOverFormat);

    private static readonly System.Text.CompositeFormat PassedOverNestedComposite = System.Text.CompositeFormat.Parse(PassedOverNestedFormat);

    private static readonly System.Text.CompositeFormat EnclosingRoundComposite = System.Text.CompositeFormat.Parse(EnclosingRoundFormat);

    /// <summary>The line that marks a passed-over step's value as from <paramref name="round"/> of <paramref name="loop"/>.</summary>
    public static string PassedOverMark(int? round, string loop) =>
        PassedOverMark(round is int number ? [number] : [], [loop]);

    /// <summary>
    /// The line that marks a passed-over step's value with the round of every loop it ran in (feature 0034, AC-11):
    /// <paramref name="rounds"/> and <paramref name="loops"/> innermost first. A loop whose name is not known is
    /// <see cref="UnnamedLoop"/>; no round is <see cref="PassedOverOutsideARound"/>; one round reads as before.
    /// </summary>
    public static string PassedOverMark(IReadOnlyList<int> rounds, IReadOnlyList<string> loops)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        ArgumentNullException.ThrowIfNull(loops);
        string LoopAt(int depth) => depth < loops.Count ? loops[depth] : UnnamedLoop;
        if (rounds.Count == 0)
        {
            return PassedOverOutsideARound;
        }

        if (rounds.Count == 1)
        {
            return string.Format(CultureInfo.InvariantCulture, PassedOverComposite, rounds[0], LoopAt(0));
        }

        string enclosing = string.Join(
            EnclosingRoundSeparator,
            rounds.Skip(1).Select((round, at) => string.Format(CultureInfo.InvariantCulture, EnclosingRoundComposite, round, LoopAt(at + 1))));
        return string.Format(CultureInfo.InvariantCulture, PassedOverNestedComposite, rounds[0], LoopAt(0), enclosing);
    }

    /// <summary>
    /// The rounds a step's execution ran in, innermost first, from its <c>step_started</c> (feature 0034, AC-11): each
    /// loop's round on the cursor it began at, or on events written without one, its innermost round alone.
    /// </summary>
    public static IReadOnlyList<int> RoundsOf(StepStartedPayload started)
    {
        ArgumentNullException.ThrowIfNull(started);
        if (started.Frames is { Count: > 0 } frames)
        {
            return [.. frames.Take(frames.Count - 1).Reverse().Where(frame => frame.Round is not null).Select(frame => frame.Round!.Value)];
        }

        return started.Round is int round ? [round] : [];
    }

    /// <summary>The name of the innermost loop around <paramref name="step"/>: its first step's id, or <see cref="UnnamedLoop"/>.</summary>
    public static string LoopOf(WorkflowDefinition definition, string step) =>
        LoopsOf(definition, step) is [string innermost, ..] ? innermost : UnnamedLoop;

    /// <summary>The names of every loop around <paramref name="step"/>, innermost first: each its first step's id, or <see cref="UnnamedLoop"/>.</summary>
    public static IReadOnlyList<string> LoopsOf(WorkflowDefinition definition, string step)
    {
        ArgumentNullException.ThrowIfNull(definition);
        List<string> names = [];
        return Around(definition.Steps, step, names) ? [.. Enumerable.Reverse(names)] : [];
    }

    /// <summary>Whether <paramref name="step"/> is in <paramref name="blocks"/>; on the way, the names of the loops around it, outermost first.</summary>
    private static bool Around(IReadOnlyList<WorkflowBlock> blocks, string step, List<string> names)
    {
        foreach (WorkflowBlock block in blocks)
        {
            if (string.Equals(block.Id, step, StringComparison.Ordinal))
            {
                return true;
            }

            switch (block)
            {
                case LoopBlock loop:
                    names.Add(loop.Steps is [{ Id: string first }, ..] ? first : UnnamedLoop);
                    if (Around(loop.Steps, step, names))
                    {
                        return true;
                    }

                    names.RemoveAt(names.Count - 1);
                    break;
                case IfBlock branch when Around(branch.Steps, step, names) || Around(branch.Else, step, names):
                    return true;
                default:
                    break;
            }
        }

        return false;
    }

    /// <summary>
    /// The value <paramref name="reference"/> (a step's field) gives an agent step: from <paramref name="output"/>, the step's
    /// latest completed output, or null when it has none. <paramref name="passedOver"/>: the step's latest execution is a skip;
    /// <paramref name="rounds"/>: the rounds its output is from, innermost first (<see cref="RoundsOf"/>).
    /// </summary>
    public static JsonElement? ForAgent(WorkflowDefinition definition, Reference reference, JsonElement? output, bool passedOver, IReadOnlyList<int> rounds)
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
            ? JsonSerializer.SerializeToElement(PassedOverMark(rounds, LoopsOf(definition, reference.Name)) + "\n" + StepMessage.Shown(given), EventJson.Default.String)
            : given;
    }
}
