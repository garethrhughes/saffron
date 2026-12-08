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

    /// <summary>The line under the chips when the chosen agent's file could not be loaded as the thread started (AC-7; DQ-151).</summary>
    public static string Refused(string reason) => "The agent couldn't be started: " + RefusalReason.AfterColon(reason);
}

/// <summary>A refusal's reason put after "…couldn't be started:" (DQ-151): it starts lower case.</summary>
public static class RefusalReason
{
    /// <summary>The word that names the app: a name, so its capital stays.</summary>
    private const string AppName = "Saffron";

    /// <summary>
    /// <paramref name="reason"/> with its first letter lower case, unless it starts with a name or a literal: Saffron, or a
    /// word whose second letter is a capital too (SKILL.md). A reason that starts with a file name is lower case already.
    /// </summary>
    public static string AfterColon(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        bool keeps = reason.Length == 0
            || !char.IsUpper(reason[0])
            || (reason.Length > 1 && char.IsUpper(reason[1]))
            || reason.StartsWith(AppName, StringComparison.Ordinal);
        return keeps ? reason : string.Concat(char.ToLowerInvariant(reason[0]).ToString(), reason.AsSpan(1));
    }
}
