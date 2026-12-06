namespace Saffron.Contracts.Threads;

/// <summary>Saffron's own agent, which a thread runs when no agent is chosen.</summary>
public static class BuiltInAgent
{
    public const string Name = "assistant";
}

/// <summary>Where an agent in the chip's menu comes from (feature 0007, section 5).</summary>
public enum AgentOrigin
{
    /// <summary>Saffron's own "assistant": no instructions, every tool. Always first.</summary>
    BuiltIn,

    /// <summary>The project's <c>.saffron/agents/</c>.</summary>
    Project,

    /// <summary>The home <c>.saffron/agents/</c>, offered in every project and the Scratchpad.</summary>
    EveryProject,
}

/// <summary>
/// One row of the agent chip's menu. <see cref="Unavailable"/> is null when it can be chosen; otherwise the one line
/// shown in place of the description: the file's problem, or that the project's agent of the same name hides it.
/// <see cref="Model"/> is the agent's own model, which the model chip shows once it is chosen; null for the default.
/// </summary>
public sealed record AgentChoice(string Name, string? Description, AgentOrigin Origin, string? Unavailable, string? Model = null)
{
    public bool CanChoose => Unavailable is null;
}

/// <summary>The chosen agent could not be loaded when the thread was to start (AC-7). Nothing was created; the draft is kept.</summary>
public sealed record AgentRefused(string Reason) : StartThreadResult;
