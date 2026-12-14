using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Core.Definitions;
using Saffron.Core.Text;
using Saffron.Core.Workflows;

namespace Saffron.Core.Commits;

/// <summary>
/// A review rule's requirement read (feature 0020, AC-1): an agent's name and a condition in the 4b grammar that names the
/// agent's returned fields directly (<c>verdict in [...]</c>). The condition is read as a reference to one step,
/// <see cref="StepId"/>, whose value is what the reviewer returned; nothing is evaluated as code.
/// </summary>
internal static class ReviewRequirements
{
    /// <summary>The step the condition's fields are read from: the reviewer's returned JSON.</summary>
    public const string StepId = "review";

    private const string Prefix = StepId + ".";

    /// <summary>The requirement's condition, read; null with <paramref name="problem"/> set when it cannot be read.</summary>
    public static Condition? Parse(ReviewRequirement requirement, out string? problem)
    {
        Condition? condition = ParseCore(requirement, out problem);

        // What a problem echoes (a name, a condition) is drawn with each hidden character as U+FFFD (infosec over stream A, L-1).
        problem = problem is null ? null : HiddenCharacters.Replace(problem);
        return condition;
    }

    private static Condition? ParseCore(ReviewRequirement requirement, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        problem = null;
        if (HiddenCharacters.Replace(requirement.Condition) != requirement.Condition)
        {
            problem = "The condition has a character that draws as nothing.";
            return null;
        }

        if (!FrontMatter.NamePattern().IsMatch(requirement.Agent))
        {
            problem = $"{Shown(requirement.Agent)} is not an agent's name: lower-case letters, digits and hyphens.";
            return null;
        }

        string condition = requirement.Condition.Trim();
        if (condition.Length == 0)
        {
            problem = "Write what the reviewer must return, such as verdict == \"pass\".";
            return null;
        }

        if (!char.IsAsciiLetterLower(condition[0]))
        {
            problem = "A condition starts with one of the reviewer's fields, such as verdict.";
            return null;
        }

        string first = condition.Split([' ', '\t', '=', '!', '<', '>'], 2)[0];
        if (first.StartsWith(requirement.Agent + ".", StringComparison.Ordinal))
        {
            problem = $"Name the field alone: {first[(requirement.Agent.Length + 1)..]}, not {first}.";
            return null;
        }

        try
        {
            return ConditionParser.Parse(Prefix + condition);
        }
        catch (FormatException failure)
        {
            // The parser names the reference it was given; the user wrote it without the step.
            problem = failure.Message.Replace(Prefix, string.Empty, StringComparison.Ordinal);
            return null;
        }
    }

    /// <summary>Whether <paramref name="returned"/> meets <paramref name="condition"/>. JSON that is not an object meets nothing.</summary>
    public static bool Meets(Condition condition, JsonElement? returned) =>
        returned is { ValueKind: JsonValueKind.Object } output && ConditionEvaluator.Evaluate(condition, new Returned(output));

    /// <summary>A name as a problem shows it, cut so a long one cannot fill the line.</summary>
    private static string Shown(string name) => name.Length <= 64 ? name : name[..64] + "…";

    /// <summary>The reviewer's returned JSON as the one step a condition reads.</summary>
    private sealed class Returned(JsonElement output) : IWorkflowValues
    {
        public JsonElement? Resolve(Reference reference) =>
            reference.Kind == ReferenceKind.Step && reference.Name == StepId ? StepMessage.Field(output, reference.Fields) : null;

        public bool IsSkipped(string stepId) => false;
    }
}
