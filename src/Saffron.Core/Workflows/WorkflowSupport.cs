namespace Saffron.Core.Workflows;

/// <summary>
/// Which blocks this build runs (feature 0013, AC-3; ADR 0051): agent steps, since 4b's stream A <c>loop</c> and <c>if</c>, and since
/// stream B <c>gate</c> (feature 0016). A valid file that uses another block is listed and cannot
/// be chosen, with the block it uses; no slice of the build plan is named (DQ-146). An agent step given <c>thread.diff</c>
/// is not run yet either: the diff is 4b's, and a step must not be sent "(none)" in its place.
/// </summary>
public static class WorkflowSupport
{
    /// <summary>The first block, in file order, that this build does not run; null when it runs them all.</summary>
    public static WorkflowBlock? FirstNotRun(WorkflowDefinition workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return workflow.AllBlocks().FirstOrDefault(block => block is not (AgentBlock or LoopBlock or IfBlock or GateBlock) || GivesDiff(block));
    }

    /// <summary>The line the menu shows for <paramref name="block"/>.</summary>
    public static string Reason(WorkflowBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block is AgentBlock
            ? "A step uses thread.diff, which this version of Saffron can't give yet."
            : $"Uses a {block.Kind} block, which this version of Saffron can't run yet.";
    }

    private static bool GivesDiff(WorkflowBlock block) => block is AgentBlock step && step.With.Any(given => GivesDiff(given.Value));

    private static bool GivesDiff(WithValue value) => value switch
    {
        WithReference { Reference: { Kind: ReferenceKind.Thread, Name: References.Diff } } => true,
        WithList list => list.Items.Any(GivesDiff),
        _ => false,
    };
}
