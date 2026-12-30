using System.Text.Json;
using Saffron.Bridge.Protocol.Mcp;

namespace Saffron.Bridge;

/// <summary>The hub's answer to one forwarded call: the tool result's text, or a short error code. Exactly one is set. <paramref name="IsError"/> marks a failed tool result.</summary>
public readonly record struct HubAnswer(string? Text, string? Error, bool IsError = false);

/// <summary>Where the bridge sends each <c>tools/call</c> (feature 0003, section 2.3): the in-app hub, or nothing when it is gone.</summary>
public interface IHubLink
{
    /// <summary>The run's connection tools, whole before the runtime is answered at all (feature 0039). None when the hub was not reached.</summary>
    IReadOnlyList<ToolDefinition> Tools => [];

    /// <summary>The run's agent has a file tool that writes, as the hub said beside <see cref="Tools"/> (feature 0054, AC-3).</summary>
    bool ChangesFiles => false;

    /// <summary>
    /// Forwards a call's arguments as the runtime sent them and waits for the hub's answer, however long that takes.
    /// Throws <see cref="HubUnavailableException"/> when the hub is gone or was never reached; cancelling
    /// <paramref name="cancellationToken"/> tells the hub the runtime cancelled the call.
    /// </summary>
    Task<HubAnswer> CallAsync(JsonElement arguments, CancellationToken cancellationToken);

    /// <summary>
    /// The same for a named tool of the bridge's (slice 2e), with the request's <c>_meta</c> as sent (its progress token
    /// left out). A link that predates the second tool forwards the arguments alone.
    /// </summary>
    Task<HubAnswer> CallAsync(string tool, JsonElement arguments, JsonElement? meta, CancellationToken cancellationToken) => CallAsync(arguments, cancellationToken);
}

/// <summary>The hub cannot answer. <see cref="Code"/> is one of <see cref="BridgeCodes"/>, never content.</summary>
public sealed class HubUnavailableException : Exception
{
    public HubUnavailableException()
        : this(BridgeCodes.HubLost)
    {
    }

    public HubUnavailableException(string code)
        : base("The Saffron hub cannot answer: " + code)
    {
        Code = code;
    }

    public HubUnavailableException(string code, Exception innerException)
        : base("The Saffron hub cannot answer: " + code, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>A hub that was never reached, or refused the bridge: every call fails with the same code.</summary>
public sealed class DeadHubLink(string code) : IHubLink
{
    public string Code { get; } = code;

    public Task<HubAnswer> CallAsync(JsonElement arguments, CancellationToken cancellationToken) =>
        Task.FromException<HubAnswer>(new HubUnavailableException(Code));

    public Task<HubAnswer> CallAsync(string tool, JsonElement arguments, JsonElement? meta, CancellationToken cancellationToken) =>
        Task.FromException<HubAnswer>(new HubUnavailableException(Code));
}

/// <summary>
/// The short codes the bridge writes to standard error, at most one per failure (section 2.3). The runtime may copy a
/// server's standard error into its own debug log, so nothing else is ever written there: no capability, path, tool
/// name or input.
/// </summary>
public static class BridgeCodes
{
    public const string HubUnreachable = "hub_unreachable";
    public const string HubRefused = "hub_refused";
    public const string HubLost = "hub_lost";

    /// <summary>The watch after a lost hub could not kill the session's group; said on standard error, never the cause.</summary>
    public const string WatchdogFailed = "watchdog_failed";
    public const string FrameTooLarge = "frame_too_large";
    public const string Usage = "usage";
}
