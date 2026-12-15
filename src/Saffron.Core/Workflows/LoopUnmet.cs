namespace Saffron.Core.Workflows;

/// <summary>
/// Feature 0028, round 2 (infosec I-1): the step of a loop's condition that is not met, as the values hold it, so the rounds
/// card can say whether a check failed, an agent did not approve, or a sign-off was not given.
/// </summary>
public static class LoopUnmet
{
    /// <summary>
    /// The step the first part of <paramref name="condition"/> that is not met names: in an <c>all</c>, its first part not met;
    /// in an <c>any</c> (none met), its first part that names a step. Null when the condition is met or names no step.
    /// </summary>
    public static string? StepOf(Condition condition, IWorkflowValues values)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(values);
        return ConditionEvaluator.Evaluate(condition, values) ? null : Unmet(condition, values);
    }

    private static string? Unmet(Condition condition, IWorkflowValues values) => condition switch
    {
        CompareCondition compare when compare.Reference.Kind == ReferenceKind.Step => compare.Reference.Name,
        InCondition among when among.Reference.Kind == ReferenceKind.Step => among.Reference.Name,
        SkippedCondition skipped => skipped.StepId,
        AllCondition all => all.Conditions.Where(part => !ConditionEvaluator.Evaluate(part, values)).Select(part => Unmet(part, values)).FirstOrDefault(step => step is not null),
        AnyCondition any => any.Conditions.Select(part => Unmet(part, values)).FirstOrDefault(step => step is not null),
        _ => null,
    };
}
