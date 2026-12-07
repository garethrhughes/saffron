namespace Saffron.Core.Workflows;

/// <summary>
/// Which blocks this build runs (feature 0013, AC-3; ADR 0051). A valid file that uses another block is listed and cannot
/// be chosen, with the part or slice it runs from.
/// </summary>
public static class WorkflowSupport
{
    /// <summary>The first block, in file order, that this build does not run; null when it runs them all.</summary>
    public static WorkflowBlock? FirstNotRun(WorkflowDefinition workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return workflow.AllBlocks().FirstOrDefault(block => block is not AgentBlock);
    }

    /// <summary>The line the menu shows for <paramref name="block"/>.</summary>
    public static string Reason(WorkflowBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string when = block switch
        {
            PublishBlock => "slice 5",
            CallBlock => "a later slice",
            _ => "slice 4b",
        };
        return $"Uses a {block.Kind} block, which Saffron runs from {when}.";
    }
}
