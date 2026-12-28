using System.Diagnostics.CodeAnalysis;

namespace Saffron.Core.Providers;

/// <summary>What the runtime asked for, besides the call itself (feature 0003, section 4.1).</summary>
[Flags]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "The name feature 0003, section 4.1 gives it, which three workstreams build against.")]
public enum PermissionFlags
{
    None = 0,

    /// <summary>The call asked to run outside the sandbox (<c>dangerouslyDisableSandbox</c>); refused by a fixed rule.</summary>
    UnsandboxedRequested = 1,

    /// <summary>The call asked to run in the background (<c>run_in_background</c>); refused by a fixed rule (O-5).</summary>
    Background = 2,

    /// <summary>Feature 0024, AC-1: the call asked for the network (<c>network: true</c>); it always asks the user (AC-2).</summary>
    Network = 4,
}

/// <summary>One call the runtime asks about before it runs it (feature 0003, section 4.1).</summary>
/// <param name="CallId">The runtime's own id for the call, as on its <see cref="ToolCallStarted"/>.</param>
/// <param name="Verdict">The adapter's own check of the call against the folder policy (feature 0002, section 3.4).</param>
/// <param name="Command">For a tool whose effect is Runs: the command text exactly as the runtime gave it; else null.</param>
/// <param name="Reason">The agent's own explanation (for a command, its description), shown on the card; may be null.</param>
public sealed record PermissionRequest(
    string CallId, string Tool, ToolEffect Effect, string Target, string InputJson, ToolVerdict Verdict,
    string? Command, string? Reason, PermissionFlags Flags)
{
    /// <inheritdoc cref="ToolCallStarted.Filter"/>
    public SearchFilter? Filter { get; init; }
}

/// <summary>Core's answer to a <see cref="PermissionRequest"/>. A closed set: allowed or denied.</summary>
public abstract record PermissionDecision;

public sealed record PermissionAllowed : PermissionDecision
{
    /// <summary>
    /// Feature 0046, AC-6a: the checker let a command run that asks for the network: it runs in the ordinary sandbox, and its own proxy reaches these beside the user's
    /// registries. Null for any other allow.
    /// </summary>
    public IReadOnlyList<string>? NamedHosts { get; init; }

    /// <summary>Feature 0024, AC-3: the user allowed this one run with the network ("Allow with network").</summary>
    public bool Network { get; init; }
}

/// <param name="Message">What the agent is told. Plain English from Core; the adapter wraps it.</param>
public sealed record PermissionDenied(string Message) : PermissionDecision;
