namespace Saffron.Core.Workflows;

/// <summary>
/// Which blocks this build runs (feature 0013, AC-3; ADR 0051): since 4b's stream C every block but <c>publish</c> and
/// <c>call</c> (feature 0016). A valid file that uses another block is listed and cannot be chosen, with the block it uses;
/// no slice of the build plan is named (DQ-146).
/// </summary>
public static class WorkflowSupport
{
    /// <summary>The first block, in file order, that this build does not run; null when it runs them all.</summary>
    public static WorkflowBlock? FirstNotRun(WorkflowDefinition workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return workflow.AllBlocks().FirstOrDefault(block => block is PublishBlock or CallBlock);
    }

    /// <summary>The line the menu shows for <paramref name="block"/>.</summary>
    public static string Reason(WorkflowBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return $"Uses a {block.Kind} block, which this version of Saffron can't run yet.";
    }

    /// <summary>Whether <paramref name="step"/> is given <c>thread.diff</c> (feature 0016, section 7): its message is composed once the step's snapshot is taken.</summary>
    public static bool GivesDiff(AgentBlock step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.With.Any(given => GivesDiff(given.Value));
    }

    private static bool GivesDiff(WithValue value) => value switch
    {
        WithReference { Reference: { Kind: ReferenceKind.Thread, Name: References.Diff } } => true,
        WithList list => list.Items.Any(GivesDiff),
        _ => false,
    };
}
