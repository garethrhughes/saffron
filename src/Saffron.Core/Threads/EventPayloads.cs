using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;

namespace Saffron.Core.Threads;

/// <summary>The event kinds slice 1 writes (ADR 0011; feature brief 0001, section 3.2).</summary>
public static class EventKinds
{
    public const string Message = "message";
    public const string StepStarted = "step_started";
    public const string StepFinished = "step_finished";
    public const string Usage = "usage";
    public const string StateChanged = "state_changed";
    public const string Error = "error";

    /// <summary>The kinds the thread view draws a row for.</summary>
    public static IReadOnlyList<string> Items { get; } = [Message, Error];
}

public static class MessageRoles
{
    public const string User = "user";
    public const string Agent = "agent";
}

public static class StepOutcomes
{
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Interrupted = "interrupted";
}

/// <param name="Interrupted">Only on an agent message that was cut off.</param>
public sealed record MessagePayload(string Role, string Text, bool? Interrupted = null);

public sealed record StepStartedPayload(string Agent, string Model, string RunId);

public sealed record StepFinishedPayload(string Outcome);

public sealed record UsagePayload(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens, long DurationMs, long ProviderDurationMs);

public sealed record StateChangedPayload(string From, string To, string? Reason = null);

/// <param name="RetryAfter">Unix milliseconds, when the provider said when to try again.</param>
public sealed record ErrorPayload(string Kind, bool Retryable, long? RetryAfter, string Code);

/// <summary>The value of the <c>workspace.selection</c> setting.</summary>
public sealed record SelectionSetting(string Kind, string? ThreadId = null, string? ProjectId = null);

/// <summary>
/// The value of a <c>deletion.pending.&lt;threadId&gt;</c> setting: a thread whose rows are deleted and whose
/// folders may not be yet. Written with the row delete and removed when the folders are gone.
/// </summary>
public sealed record PendingDeletion(string ProviderId, string? Session, long At);

/// <summary>The value of a <c>provider.&lt;id&gt;.auth</c> setting.</summary>
public sealed record AuthSetting(string Status, long At);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(MessagePayload))]
[JsonSerializable(typeof(StepStartedPayload))]
[JsonSerializable(typeof(StepFinishedPayload))]
[JsonSerializable(typeof(UsagePayload))]
[JsonSerializable(typeof(StateChangedPayload))]
[JsonSerializable(typeof(ErrorPayload))]
[JsonSerializable(typeof(SelectionSetting))]
[JsonSerializable(typeof(AuthSetting))]
[JsonSerializable(typeof(PendingDeletion))]
[JsonSerializable(typeof(RuntimeSetting))]
public sealed partial class EventJson : JsonSerializerContext;

/// <summary>The names error kinds have in an <c>error</c> event: the enum's name in snake case.</summary>
public static class RunErrorNames
{
    private static readonly Dictionary<RunErrorKind, string> Names = Enum.GetValues<RunErrorKind>()
        .ToDictionary(kind => kind, kind => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString()));

    public static string Of(RunErrorKind kind) => Names[kind];

    /// <summary>A name this build does not know reads as a provider error: the row is still an error row.</summary>
    public static RunErrorKind Parse(string name)
    {
        foreach ((RunErrorKind kind, string known) in Names)
        {
            if (string.Equals(known, name, StringComparison.Ordinal))
            {
                return kind;
            }
        }

        return RunErrorKind.ProviderError;
    }
}
