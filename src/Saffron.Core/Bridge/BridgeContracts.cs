using System.Text.Json;
using Saffron.Core.Providers;

namespace Saffron.Core.Bridge;

/// <summary>Where the head put <c>saffron-bridge</c> and the digest the build recorded for it (feature 0003, section 2.2).</summary>
/// <param name="ExecutablePath">An absolute path computed from the app's own folder; never looked up on PATH.</param>
/// <param name="Sha256">Lower-case hex SHA-256 of the published executable, a build-time constant.</param>
public sealed record BridgeOptions(string ExecutablePath, string Sha256);

/// <summary>The hub's answer to one forwarded call: the tool result's text, or a short error code. Exactly one is set.</summary>
public readonly record struct BridgeReply(string? Text, string? ErrorCode)
{
    public static BridgeReply Answer(string text) => new(text, null);

    public static BridgeReply Error(string code) => new(null, code);
}

/// <summary>
/// Answers the calls one run's bridge forwards (section 2.1). The adapter implements it: the bridge knows MCP, not
/// the runtime, so the arguments arrive exactly as the runtime sent them and the reply's text goes back as given.
/// </summary>
public interface IBridgeHandler
{
    /// <param name="arguments">The <c>tools/call</c> arguments, unparsed.</param>
    /// <param name="cancellationToken">Cancelled when the runtime cancels the call (<c>notifications/cancelled</c>) or the run is revoked.</param>
    ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken);
}

/// <summary>
/// The in-app hub (ADR 0008; feature 0003, section 2.4). One per app instance. A run is opened before each spawn and
/// disposed at the turn's end; nothing is decided for a connection that is not a verified claim of an open run.
/// </summary>
public interface IBridgeHub
{
    /// <summary>A fresh run for <paramref name="run"/>, with a new capability, answered by <paramref name="handler"/>.</summary>
    BridgeRun Open(RunId run, IBridgeHandler handler);
}
