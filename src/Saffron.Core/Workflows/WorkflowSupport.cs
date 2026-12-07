namespace Saffron.Core.Workflows;

/// <summary>
/// Which blocks this build runs (feature 0013, AC-3; ADR 0051). A valid file that uses another block is listed and cannot
/// be chosen, with the part or slice it runs from. An agent step given <c>thread.diff</c> is not run yet either: the diff
/// is 4b's, and a step must not be sent "(none)" in its place.
/// </summary>
public static class WorkflowSupport
{
    /// <summary>The first block, in file order, that this build does not run; null when it runs them all.</summary>
    public static WorkflowBlock? FirstNotRun(WorkflowDefinition workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return workflow.AllBlocks().FirstOrDefault(block => block is not AgentBlock || GivesDiff(block));
    }

    /// <summary>The line the menu shows for <paramref name="block"/>.</summary>
    public static string Reason(WorkflowBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block is AgentBlock)
        {
            // Placeholder, designer question DQ-146.
            return "Gives a step thread.diff, which Saffron gives from slice 4b.";
        }

        string when = block switch
        {
            PublishBlock => "slice 5",
            CallBlock => "a later slice",
            _ => "slice 4b",
        };
        return $"Uses a {block.Kind} block, which Saffron runs from {when}.";
    }

    private static bool GivesDiff(WorkflowBlock block) => block is AgentBlock step && step.With.Any(given => GivesDiff(given.Value));

    private static bool GivesDiff(WithValue value) => value switch
    {
        WithReference { Reference: { Kind: ReferenceKind.Thread, Name: References.Diff } } => true,
        WithList list => list.Items.Any(GivesDiff),
        _ => false,
    };
}
