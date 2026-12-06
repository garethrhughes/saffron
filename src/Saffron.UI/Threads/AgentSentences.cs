namespace Saffron.UI.Threads;

/// <summary>
/// The words of the agent chip and its list (feature 0007, section 5). There is no frame for them yet: each is a
/// PLACEHOLDER following the project list's (DQ-8).
/// </summary>
public static class AgentSentences
{
    /// <summary>The list's accessible name.</summary>
    public const string List = "Agents";

    /// <summary>The section over the project's own agents.</summary>
    public const string ThisProject = "This project";

    /// <summary>The section over the agents in the home <c>.saffron/</c>.</summary>
    public const string EveryProject = "Every project";

    /// <summary>The line under the chips when the chosen agent's file could not be loaded as the thread started (AC-7).</summary>
    public static string Refused(string reason) => $"The agent could not be started: {reason}";
}
