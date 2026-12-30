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

    /// <summary>Saffron's own read-only root, shipped with the app and listed after home (feature 0016, section 9).</summary>
    Saffron,
}

/// <summary>What a row of the agent chip's menu starts (feature 0013, section 5).</summary>
public enum AgentChoiceKind
{
    Agent,

    /// <summary>A workflow file: listed after the agents, under its own heading.</summary>
    Workflow,
}

/// <summary>
/// One row of the agent chip's menu. <see cref="Unavailable"/> is null when it can be chosen; otherwise the one line
/// shown in place of the description: the file's problem, or that the project's file of the same name hides it.
/// <see cref="Model"/> is the agent's own model, which the model chip shows once it is chosen; null for the default
/// and for a workflow (each step has its agent's model).
/// </summary>
/// <param name="Name">An agent's name; a workflow's file name without <c>.yml</c>.</param>
public sealed record AgentChoice(string Name, string? Description, AgentOrigin Origin, string? Unavailable, string? Model = null)
{
    public bool CanChoose => Unavailable is null;

    /// <summary>An agent (the built-in included) or a workflow (feature 0013, section 5).</summary>
    public AgentChoiceKind Kind { get; init; } = AgentChoiceKind.Agent;

    /// <summary>
    /// What <c>StartAsync</c>'s <c>agent</c> takes for this row, with <see cref="Origin"/>: an agent's name, or a workflow's
    /// key. The UI passes it as it is and never builds one.
    /// </summary>
    public string Key { get; init; } = Name;

    /// <summary>What the row shows: an agent's name; a workflow's <c>name:</c>, or its file name when the file did not parse (AC-1).</summary>
    public string Title { get; init; } = Name;

    /// <summary>
    /// A workflow that can run: each step's agent in order, a repeated agent each time; the row's second line and its
    /// "N steps" (DQ-124, WorkflowRows). Null for an agent and for a workflow that can't run.
    /// </summary>
    public IReadOnlyList<string>? StepAgents { get; init; }

    /// <summary>
    /// A workflow that can run without a command it marks optional, which the project lacks (ADR 0064): the line its row
    /// shows in place of its steps' agents, such as "No check will run, so no tests will.". Null for none.
    /// </summary>
    public string? Note { get; init; }

    /// <summary>A workflow's steps, when it was read but can't be chosen, as it can never start (DQ-284); null otherwise.</summary>
    public int? StepCount { get; init; }
}

/// <summary>The chosen agent could not be loaded when the thread was to start (AC-7). Nothing was created; the draft is kept.</summary>
public sealed record AgentRefused(string Reason) : StartThreadResult;
