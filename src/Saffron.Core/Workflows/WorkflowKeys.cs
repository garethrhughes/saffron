namespace Saffron.Core.Workflows;

/// <summary>
/// How a workflow is named to <c>StartAsync</c> (feature 0013, section 5): <c>workflow:&lt;file&gt;</c> in its <c>agent</c>
/// argument. Built here, carried by <c>AgentChoice.Key</c>; the UI never builds one.
/// </summary>
public static class WorkflowKeys
{
    public const string Prefix = "workflow:";

    /// <summary>The workflow's file name when <paramref name="agent"/> is a workflow's key; null for an agent's name.</summary>
    public static string? FileOf(string agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return agent.StartsWith(Prefix, StringComparison.Ordinal) ? agent[Prefix.Length..] : null;
    }
}
