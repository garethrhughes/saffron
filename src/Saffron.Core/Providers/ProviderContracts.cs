using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Secrets;

namespace Saffron.Core.Providers;

/// <summary>What an adapter can and cannot produce. Core reads these; it never asks which adapter it has.</summary>
/// <param name="StreamsToolOutput">False for an adapter whose runtime gives a command's output only with its result (spike S3, part g).</param>
/// <param name="ReportsExitCodes">False for an adapter whose runtime reports a failed command as text and an error flag (spike S3).</param>
/// <param name="StreamsThinkingText">False for an adapter whose thinking deltas carry a token estimate and no text (spike S3).</param>
public sealed record ProviderCapabilities(bool ExecutesTools, bool StructuredOutput, bool Resume, bool StreamsToolOutput, bool ReportsExitCodes, bool StreamsThinkingText);

public sealed record ModelInfo(string Alias, bool IsDefault);

/// <param name="Id">Opaque to Core and the UI, for example the id the Providers card passes back.</param>
public sealed record CredentialKind(string Id, string Label, string EntryHint, SecretKey Key);

public enum CredentialShape { Ok, Empty, Malformed }

/// <summary>How a provider signs in: what the Providers card draws.</summary>
public interface ICredentialScheme
{
    IReadOnlyList<CredentialKind> Kinds { get; }

    /// <summary>A local check of shape only. It makes no network call.</summary>
    CredentialShape Check(CredentialKind kind, SecretText value);
}

public sealed record RuntimeProbe(string Name, RuntimeState State, string? Version, bool IsTestedVersion);

public readonly record struct RunId(string Value);

public abstract record SessionRef;

/// <summary>The adapter must start a session with exactly this id, so Core knows it before the first event.</summary>
public sealed record NewSession(Guid Id) : SessionRef;

public sealed record ResumeSession(string Handle) : SessionRef;

/// <param name="Connect">From spawn to a verified session.</param>
/// <param name="Idle">Longest silence allowed while a turn is open. Slice 2 suspends it while a tool call or an approval is pending (S3: the stream is silent then).</param>
public sealed record TurnTimeouts(TimeSpan Connect, TimeSpan Idle)
{
    public static TurnTimeouts Default { get; } = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(180));
}

public sealed record TurnRequest
{
    public required RunId RunId { get; init; }

    public required SessionRef Session { get; init; }

    public required string UserMessage { get; init; }

    public required string ModelAlias { get; init; }

    /// <summary>The thread's own folder. The same folder on every turn: the runtime finds a session by it (S3 part f).</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>A folder Saffron owns where the adapter's runtime keeps its files for this thread.</summary>
    public required string ProviderStateDirectory { get; init; }

    public required CredentialKind Credential { get; init; }

    /// <summary>Empty in slice 1. An adapter that is given a tool it does not support for this slice throws NotSupportedException before starting anything.</summary>
    public IReadOnlyList<string> GrantedTools { get; init; } = [];

    public TurnTimeouts Timeouts { get; init; } = TurnTimeouts.Default;

    // Slice 2 and later, each an optional init property: InstructionsFile, ExtraReadableDirectories,
    // McpEndpoint, PermissionMode, PermissionRules, OutputSchema, Limits.
}

/// <summary>What Core does for a running turn. Slice 2 adds RequestPermissionAsync and ExecuteToolAsync.</summary>
public interface ITurnHost
{
    /// <summary>The credential, read from the keychain now and not cached. Never prompts.</summary>
    ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken);
}

public enum LimitState { Allowed, Warning, Rejected }

/// <summary>Counts the provider reported for one turn. No cost figure: on a subscription it is notional (S3).</summary>
public sealed record TurnUsage(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens, TimeSpan Duration, TimeSpan ProviderDuration);

/// <summary>A closed set. Exactly one TurnCompleted or TurnFailed ends every stream that is not cancelled.</summary>
public abstract record ProviderEvent;

/// <summary>The session exists and passed the adapter's start-up checks. Nothing before this is shown to the user.</summary>
public sealed record SessionStarted(string SessionHandle, string RuntimeVersion) : ProviderEvent;

/// <summary>
/// The session the turn was asked to resume is not there any more (its files are gone). The turn then fails;
/// Core forgets the handle, so the next message starts a new session instead of failing the same way for ever.
/// </summary>
public sealed record SessionLost : ProviderEvent;

public sealed record MessageStarted : ProviderEvent;

public sealed record TextDelta(string Text) : ProviderEvent;

/// <summary>The whole text of the message that just ended. It is the durable text; if it differs from the deltas, it wins.</summary>
public sealed record MessageCompleted(string Text) : ProviderEvent;

public sealed record LimitStatus(LimitState State, DateTimeOffset? ResetsAt) : ProviderEvent;

public sealed record UsageReported(TurnUsage Usage) : ProviderEvent;

public sealed record TurnCompleted : ProviderEvent;

/// <param name="Code">A short machine code for the log and the event row, for example "api_status_429" or "init_mcp_servers". Never provider prose.</param>
public sealed record TurnFailed(RunErrorKind Kind, bool Retryable, DateTimeOffset? RetryAfter, string Code) : ProviderEvent;

// Slice 2 adds: ToolCallStarted(id, name, input), ToolResult(id, isError, text, int? ExitCode),
// StructuredResult(json), ThinkingProgress(estimatedTokens). There is deliberately no tool-output-chunk
// event and no non-nullable exit code: an adapter that has them says so in ProviderCapabilities.

public sealed record SessionDataRef(string? SessionHandle, string WorkingDirectory, string ProviderStateDirectory, string ThreadKey);

public interface IProvider
{
    ProviderId Id { get; }

    /// <summary>The provider's name as the user sees it. The only place it is written is the adapter.</summary>
    string DisplayName { get; }

    ProviderCapabilities Capabilities { get; }

    ICredentialScheme Credentials { get; }

    Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken);

    /// <summary>Whether the program the adapter drives is installed, and its version.</summary>
    Task<RuntimeProbe> ProbeRuntimeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs one turn. A provider failure is a TurnFailed event, never an exception. Cancelling stops the turn:
    /// every process the adapter started is dead before the enumerator completes with OperationCanceledException.
    /// </summary>
    IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken);

    /// <summary>Removes every file the adapter's runtime wrote for a thread, inside and outside the state directory.</summary>
    Task DeleteSessionDataAsync(SessionDataRef data, CancellationToken cancellationToken);

    // Slice 5 adds CompleteAsync (a call with no tools, for the commit message draft).
}
