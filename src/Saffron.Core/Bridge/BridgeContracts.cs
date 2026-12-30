using System.Text.Json;
using Saffron.Core.Providers;

namespace Saffron.Core.Bridge;

/// <summary>Where the head put <c>saffron-bridge</c> and the digest the build recorded for it (feature 0003, section 2.2).</summary>
/// <param name="ExecutablePath">An absolute path computed from the app's own folder; never looked up on PATH.</param>
/// <param name="Sha256">Lower-case hex SHA-256 of the published executable, a build-time constant.</param>
public sealed record BridgeOptions(string ExecutablePath, string Sha256);

/// <summary>The hub's answer to one forwarded call: the tool result's text, or a short error code. Exactly one is set. <paramref name="IsError"/> marks the text as a failed tool result.</summary>
public readonly record struct BridgeReply(string? Text, string? ErrorCode, bool IsError = false)
{
    public static BridgeReply Answer(string text) => new(text, null);

    /// <summary>A tool result that says the call failed (MCP's <c>isError</c>): a command that exited non-zero, timed out or was refused.</summary>
    public static BridgeReply Failure(string text) => new(text, null, IsError: true);

    public static BridgeReply Error(string code) => new(null, code);
}

/// <summary>
/// Answers the calls one run's bridge forwards (section 2.1). The adapter implements it: the bridge knows MCP, not
/// the runtime, so the arguments arrive exactly as the runtime sent them and the reply's text goes back as given.
/// </summary>
public interface IBridgeHandler
{
    /// <summary>The run's agent has a file tool that writes: the bridge's text for its command tool goes by it (feature 0055, AC-3).</summary>
    bool ChangesFiles => false;

    /// <param name="arguments">The <c>tools/call</c> arguments, unparsed.</param>
    /// <param name="cancellationToken">Cancelled when the runtime cancels the call (<c>notifications/cancelled</c>) or the run is revoked.</param>
    ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken);

    /// <summary>
    /// A call of one of the bridge's tools by name (<c>approve</c>, <c>run</c> or, from feature 0038, <c>check_saffron_file</c>), with the request's <c>_meta</c>.
    /// A handler that knows only the permission tool answers the arguments alone, and refuses any other tool.
    /// </summary>
    ValueTask<BridgeReply> HandleAsync(BridgeCall forwarded, CancellationToken cancellationToken) =>
        string.Equals(forwarded.Tool, Saffron.Bridge.Protocol.Mcp.McpResults.ApproveTool, StringComparison.Ordinal)
            ? HandleAsync(forwarded.Arguments, cancellationToken)
            : ValueTask.FromResult(BridgeReply.Error(BridgeHub.UnknownToolCode));
}

/// <summary>One forwarded <c>tools/call</c>: the tool's name, its arguments and the request's <c>_meta</c> (null when it had none), each as the runtime sent it.</summary>
public sealed record BridgeCall(string Tool, JsonElement Arguments, JsonElement? Meta);

/// <summary>
/// The in-app hub (ADR 0008; feature 0003, section 2.4). One per app instance. A run is opened before each spawn and
/// disposed at the turn's end; nothing is decided for a connection that is not a verified claim of an open run.
/// </summary>
public interface IBridgeHub
{
    /// <summary>
    /// A fresh run for <paramref name="run"/>, with a new capability, answered by <paramref name="handler"/>. Its bridge lists
    /// <paramref name="tools"/>, the turn's connection tools, beside its own, and a call of any other name does not reach the handler
    /// (feature 0039, AC-3). None by default.
    /// </summary>
    BridgeRun Open(RunId run, IBridgeHandler handler, IReadOnlyList<OfferedTool>? tools = null);
}
