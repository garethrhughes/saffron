using System.Globalization;
using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Text;
using Saffron.Core.Threads;

namespace Saffron.Core.Workflows;

/// <summary>
/// The word an agent's step ended with, for its header (feature 0047, DQ-484; infosec H-S25 and H-S26). A pure function of the thread's own copy of its workflow and of what the
/// step returned, so it is the same after a restart. It is drawn, and nothing reads it: neither the review rule nor what Commit offers.
/// </summary>
internal static class StepWords
{
    /// <summary>The verdict of a review that did not approve, as the shipped format's examples write it: always against the change (DQ-207).</summary>
    public const string RequiresChanges = "requires_changes";

    /// <summary>DQ-537: how a step failed is Saffron's to say, so an agent's own word for it is said to be one.</summary>
    public const string SaysItFailed = "Says it failed";

    private const string OneOfType = "one_of";

    /// <summary>
    /// The word of a completed step, or null for "Handed off" and "Done": "Blocked" when the agent said that it is; else the value of the first declared <c>one_of</c> field
    /// that the workflow itself reads, in a loop's <c>until</c> around the step, then in any other condition, then in a report's headline. Another field is never drawn:
    /// an agent has some that say nothing of how the step went. When what the step returned goes against its loop and no such field says so, the word is empty (feature 0050, AC-7).
    /// </summary>
    /// <remarks>The one rule for the header, Stages and the strip (feature 0050).</remarks>
    public static StepWord? Of(WorkflowDefinition definition, string step, JsonElement? returned, IReadOnlyDictionary<string, string>? types)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (returned is not { ValueKind: JsonValueKind.Object } output)
        {
            return null;
        }

        string[] declared = [.. (types ?? new Dictionary<string, string>()).Where(field => field.Value == OneOfType).Select(field => field.Key)];
        if (BlockedField.Of(output) is not null || declared.Any(field => ValueOf(output, field) == BlockedField.Name))
        {
            return Word(BlockedField.Name, StepWordMeaning.Blocked);
        }

        List<Condition> around = LoopsAround(definition.Steps, step) ?? [];

        // The innermost loop that reads something the step returned decides.
        (Condition? until, bool? met) = around.Select(condition => (condition, IsMetBy(condition, step, output))).FirstOrDefault(judged => judged.Item2 is not null);
        IEnumerable<Condition> others = definition.AllBlocks().Select(block => block switch
        {
            LoopBlock loop => loop.Until,
            IfBlock branch => branch.When,
            _ => null,
        }).OfType<Condition>();
        IEnumerable<Reference> read = around.Concat(others).SelectMany(ReadBy)
            .Concat(definition.AllBlocks().OfType<ReportBlock>().Select(report => report.Headline?.Field).OfType<Reference>());
        foreach (Reference reference in read.Where(reference => reference.Kind == ReferenceKind.Step && reference.Name == step))
        {
            string field = string.Join(EventProjection.NestedSeparator, reference.Fields);
            if (declared.Contains(field, StringComparer.Ordinal) && ValueOf(output, field) is { } value)
            {
                return string.Equals(Shown(value), nameof(StepOutcome.Failed), StringComparison.OrdinalIgnoreCase) ? new StepWord(SaysItFailed, StepWordMeaning.SaysFailed)
                    : Word(value, MeaningOf(value, met, isItsLoops: until is not null && ReadBy(until).Contains(reference)));
            }
        }

        return met == false ? new StepWord(string.Empty, StepWordMeaning.Danger) : null;
    }

    private static StepWordMeaning MeaningOf(string value, bool? met, bool isItsLoops) =>
        met == false || value == RequiresChanges || EventProjection.MeaningOf(value) == ReturnedMeaning.Danger ? StepWordMeaning.Danger
        : met == true && isItsLoops ? StepWordMeaning.Met
        : StepWordMeaning.Plain;

    private static StepWord Word(string value, StepWordMeaning meaning)
    {
        string shown = Shown(value);
        return new StepWord(shown.Length == 0 ? shown : char.ToUpper(shown[0], CultureInfo.InvariantCulture) + shown[1..], meaning);
    }

    private static string Shown(string value) => HiddenCharacters.Replace(value.Replace('_', ' ')).Trim();

    private static string? ValueOf(JsonElement output, string field) =>
        StepMessage.Field(output, field.Split(EventProjection.NestedSeparator)) is { ValueKind: JsonValueKind.String } value && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    /// <summary>The conditions of the loops the step is in, the innermost first; null when it isn't in these blocks.</summary>
    private static List<Condition>? LoopsAround(IReadOnlyList<WorkflowBlock> blocks, string step)
    {
        foreach (WorkflowBlock block in blocks)
        {
            if (block.Id == step)
            {
                return [];
            }

            List<Condition>? found = block switch
            {
                LoopBlock loop => LoopsAround(loop.Steps, step) is { } inner ? [.. inner, loop.Until] : null,
                IfBlock branch => LoopsAround(branch.Steps, step) ?? LoopsAround(branch.Else, step),
                _ => null,
            };
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static bool HasValue(JsonElement output, Reference reference) => StepMessage.Field(output, reference.Fields) switch
    {
        null or { ValueKind: JsonValueKind.Null } => false,
        { ValueKind: JsonValueKind.String } text => !string.IsNullOrWhiteSpace(text.GetString()),
        _ => true,
    };

    private static IEnumerable<Reference> ReadBy(Condition condition) => condition switch
    {
        CompareCondition compare => [compare.Reference],
        InCondition among => [among.Reference],
        AllCondition all => all.Conditions.SelectMany(ReadBy),
        AnyCondition any => any.Conditions.SelectMany(ReadBy),
        _ => [],
    };

    /// <summary>
    /// Whether what this step returned met its share of the condition: what another step's value decides is left out, so a step's word doesn't wait for the rest of the round, nor
    /// change with it. Null when no part of the condition reads something that the step returned.
    /// </summary>
    private static bool? IsMetBy(Condition condition, string step, JsonElement output)
    {
        switch (condition)
        {
            case AllCondition all:
                bool[] each = [.. all.Conditions.Select(part => IsMetBy(part, step, output)).OfType<bool>()];
                return each.Length == 0 ? null : each.All(static met => met);
            case AnyCondition any:
                bool[] some = [.. any.Conditions.Select(part => IsMetBy(part, step, output)).OfType<bool>()];
                return some.Length == 0 ? null : some.Any(static met => met);
            default:
                return ReadBy(condition).Any(reference => reference.Kind == ReferenceKind.Step && reference.Name == step && HasValue(output, reference))
                    ? ConditionEvaluator.Evaluate(condition, new OneStepValues(step, output))
                    : null;
        }
    }
}

/// <summary>What a clause reads, from the one step's output it was given: any other step's value is unknown.</summary>
internal sealed class OneStepValues(string step, JsonElement output) : IWorkflowValues
{
    public JsonElement? Resolve(Reference reference) =>
        reference.Kind == ReferenceKind.Step && reference.Name == step ? StepMessage.Field(output, reference.Fields) : null;

    public bool IsSkipped(string stepId) => false;
}
