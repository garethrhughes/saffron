using System.Text.Json;
using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode;

/// <summary>One line of the CLI's output, reduced to what the adapter reads. A closed set.</summary>
public abstract record StreamLine;

/// <summary>
/// The <c>system/init</c> line, emitted at the start of every turn. Counts are null when the field is missing
/// or is not a list: a missing field is not an empty one. <paramref name="Plugins"/> is null unless the field
/// is a list in which every entry is an object with a string <c>name</c>: a list that cannot be read in full
/// is not a list known to be without some plugin.
/// </summary>
public sealed record InitLine(
    string? Cwd, string? SessionId, string? Version,
    int? McpServers, int? Tools, int? Skills, int? SlashCommands, bool HasMemoryPaths,
    IReadOnlyList<string>? Plugins, bool? SandboxEnabled, bool? AnalyticsDisabled) : StreamLine;

/// <summary>A message from the model has begun.</summary>
public sealed record MessageStartLine : StreamLine;

public sealed record TextDeltaLine(string Text) : StreamLine;

/// <summary>A message from the model has ended.</summary>
public sealed record MessageStopLine : StreamLine;

/// <summary>
/// A whole content block as the CLI records it. <paramref name="Error"/> is set on a line the CLI wrote itself
/// to describe a failure: that text is the CLI's prose, never the model's, and is never shown.
/// </summary>
public sealed record AssistantLine(string Text, string? Error) : StreamLine;

public sealed record RateLimitLine(LimitState State, DateTimeOffset? ResetsAt) : StreamLine;

/// <param name="Text">The <c>result</c> text. Read only to recognise "Not logged in"; never shown or logged.</param>
public sealed record ResultLine(bool IsError, int? ApiErrorStatus, string? Text, TurnUsage Usage) : StreamLine;

/// <summary>A line the adapter has no use for: an unknown type, a status, a control response.</summary>
public sealed record OtherLine : StreamLine;

/// <summary>A line that is not a JSON object, or a known kind without what it must carry.</summary>
public sealed record UnparseableLine : StreamLine;

/// <summary>
/// Reads a line of the CLI's stream-json output by key (feature brief 0001, section 4.2): key order is not
/// fixed, and unknown keys and unknown line types are ignored. <c>subtype</c> on a result is never read
/// (S3: failures arrive as "success").
/// </summary>
public static class StreamLineParser
{
    private const string NotLoggedIn = "Not logged in";

    public static StreamLine Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new UnparseableLine();
            }

            return Text(root, "type") switch
            {
                "system" when Text(root, "subtype") == "init" => Init(root),
                "stream_event" => StreamEvent(root),
                "assistant" => Assistant(root),
                "rate_limit_event" => RateLimit(root),
                "result" => Result(root),
                _ => new OtherLine(),
            };
        }
        catch (JsonException)
        {
            return new UnparseableLine();
        }
    }

    /// <summary>The one place a string from the CLI decides anything (section 4.4): it was not logged in, so the token was not accepted.</summary>
    public static bool SaysNotLoggedIn(string? resultText) => resultText is not null && resultText.StartsWith(NotLoggedIn, StringComparison.Ordinal);

    private static InitLine Init(JsonElement root)
    {
        List<string>? plugins = null;
        if (root.TryGetProperty("plugins", out JsonElement listed) && listed.ValueKind == JsonValueKind.Array)
        {
            plugins = [];
            foreach (JsonElement plugin in listed.EnumerateArray())
            {
                if (plugin.ValueKind != JsonValueKind.Object || Text(plugin, "name") is not string name)
                {
                    // An entry of a shape this adapter does not know: the list is not read, so it cannot pass.
                    plugins = null;
                    break;
                }

                plugins.Add(name);
            }
        }

        return new InitLine(
            Text(root, "cwd"), Text(root, "session_id"), Text(root, "claude_code_version"),
            Count(root, "mcp_servers"), Count(root, "tools"), Count(root, "skills"), Count(root, "slash_commands"),
            HasContent(root, "memory_paths"), plugins, Flag(root, "sandbox_enabled"), Flag(root, "analytics_disabled"));
    }

    private static bool? Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;

    private static StreamLine StreamEvent(JsonElement root)
    {
        if (!root.TryGetProperty("event", out JsonElement inner) || inner.ValueKind != JsonValueKind.Object)
        {
            return new UnparseableLine();
        }

        switch (Text(inner, "type"))
        {
            case "message_start":
                return new MessageStartLine();
            case "message_stop":
                return new MessageStopLine();
            case "content_block_delta":
                if (inner.TryGetProperty("delta", out JsonElement delta) && delta.ValueKind == JsonValueKind.Object && Text(delta, "type") == "text_delta")
                {
                    return Text(delta, "text") is string text ? new TextDeltaLine(text) : new UnparseableLine();
                }

                return new OtherLine();
            default:
                return new OtherLine();
        }
    }

    private static StreamLine Assistant(JsonElement root)
    {
        if (!root.TryGetProperty("message", out JsonElement message) || message.ValueKind != JsonValueKind.Object)
        {
            return new UnparseableLine();
        }

        System.Text.StringBuilder text = new();
        if (message.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement block in content.EnumerateArray())
            {
                if (block.ValueKind == JsonValueKind.Object && Text(block, "type") == "text" && Text(block, "text") is string part)
                {
                    text.Append(part);
                }
            }
        }

        bool written = root.TryGetProperty("is_api_error_message", out JsonElement flagged) && flagged.ValueKind == JsonValueKind.True;
        string? error = Text(root, "error") ?? (written || Text(message, "model") == "<synthetic>" ? "synthetic" : null);
        return new AssistantLine(text.ToString(), error);
    }

    private static StreamLine RateLimit(JsonElement root)
    {
        if (!root.TryGetProperty("rate_limit_info", out JsonElement info) || info.ValueKind != JsonValueKind.Object)
        {
            return new OtherLine();
        }

        LimitState state = Text(info, "status") switch
        {
            "rejected" => LimitState.Rejected,
            "allowed_warning" => LimitState.Warning,
            _ => LimitState.Allowed,
        };
        DateTimeOffset? resetsAt = Number(info, "resetsAt") is long seconds and > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        return new RateLimitLine(state, resetsAt);
    }

    private static StreamLine Result(JsonElement root)
    {
        if (!root.TryGetProperty("is_error", out JsonElement isError) || isError.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return new UnparseableLine();
        }

        long input = 0, output = 0, cacheRead = 0, cacheWrite = 0;
        if (root.TryGetProperty("usage", out JsonElement usage) && usage.ValueKind == JsonValueKind.Object)
        {
            input = Number(usage, "input_tokens") ?? 0;
            output = Number(usage, "output_tokens") ?? 0;
            cacheRead = Number(usage, "cache_read_input_tokens") ?? 0;
            cacheWrite = Number(usage, "cache_creation_input_tokens") ?? 0;
        }

        TurnUsage counts = new(
            input, output, cacheRead, cacheWrite,
            TimeSpan.FromMilliseconds(Number(root, "duration_ms") ?? 0), TimeSpan.FromMilliseconds(Number(root, "duration_api_ms") ?? 0));
        return new ResultLine(isError.GetBoolean(), (int?)Number(root, "api_error_status"), Text(root, "result"), counts);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) ? number : null;

    private static int? Count(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array ? value.GetArrayLength() : null;

    /// <summary>True when the field is there and holds something: a non-empty object, list or string.</summary>
    private static bool HasContent(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Object => value.EnumerateObject().Any(),
            JsonValueKind.Array => value.GetArrayLength() > 0,
            JsonValueKind.String => value.GetString()!.Length > 0,
            JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => false,
            _ => true,
        };
    }
}
