using System.Text.Json;
using Saffron.Core.Providers;

namespace Saffron.Providers.ClaudeCode;

/// <summary>One line of the CLI's output, reduced to what the adapter reads. A closed set.</summary>
public abstract record StreamLine;

/// <summary>
/// The <c>system/init</c> line, emitted at the start of every turn. Counts are null when the field is missing
/// or is not a list: a missing field is not an empty one. <paramref name="Plugins"/> is null unless the field
/// is a list in which every entry is an object with a string <c>name</c>: a list that cannot be read in full
/// is not a list known to be without some plugin. <paramref name="Tools"/> is null unless the field is a list of
/// strings (feature 0002, section 3.3).
/// </summary>
/// <param name="McpServers">Each server by name and status; null unless every entry is an object with string <c>name</c> and <c>status</c> (feature 0003, section 3.4).</param>
public sealed record InitLine(
    string? Cwd, string? SessionId, string? Version,
    IReadOnlyList<McpServer>? McpServers, IReadOnlyList<string>? Tools, int? Skills, int? SlashCommands, bool HasMemoryPaths,
    IReadOnlyList<PluginEntry>? Plugins, bool? SandboxEnabled, bool? AnalyticsDisabled, string? PermissionMode = null, IReadOnlyList<string>? Agents = null) : StreamLine;

/// <summary>
/// One entry of <c>init.plugins</c> (issue #38). <paramref name="Path"/> is where it was loaded from and <paramref name="Source"/>
/// its <c>name@origin</c>; each is null when the field is missing or is not a string.
/// </summary>
public sealed record PluginEntry(string Name, string? Path, string? Source);

/// <summary>One entry of <c>init.mcp_servers</c>.</summary>
public sealed record McpServer(string Name, string Status);

/// <summary>
/// The CLI asks the host something on its own standard output (feature 0003, section 3.2). The adapter answers none:
/// a CLI that chose the host over the prompt tool fails the turn. <paramref name="Subtype"/> is logged only when known.
/// </summary>
public sealed record ControlRequestLine(string? Subtype) : StreamLine;

/// <summary>A message from the model has begun.</summary>
public sealed record MessageStartLine : StreamLine;

public sealed record TextDeltaLine(string Text) : StreamLine;

/// <summary>A message from the model has ended.</summary>
public sealed record MessageStopLine : StreamLine;

/// <summary>
/// The provider's own safety declined the reply (feature 0046): the message's <c>stop_reason</c> is <c>refusal</c>, or the CLI says that it goes over to another
/// model because of one, or has none to go to. After the first refusal 2.1.355 asks the same model again, and after the next another one.
/// </summary>
public sealed record DeclinedLine : StreamLine;

/// <summary>
/// A whole content block as the CLI records it. <paramref name="Error"/> is the line's <c>error</c> field, which the
/// CLI sets on a line it wrote itself to describe a failure; <paramref name="IsSynthetic"/> says the CLI wrote the
/// line (<c>model: "&lt;synthetic&gt;"</c> or <c>is_api_error_message</c>). The text of such a line is the CLI's
/// prose, never the model's, and is never shown. <paramref name="ToolUses"/> are the line's whole
/// <c>tool_use</c> blocks (feature 0002, section 4.1).
/// </summary>
public sealed record AssistantLine(string Text, string? Error, IReadOnlyList<ToolUseBlock> ToolUses, bool IsSynthetic = false) : StreamLine
{
    /// <summary>The CLI wrote this line itself to describe a failure.</summary>
    public bool IsFromCli => Error is not null || IsSynthetic;
}

/// <param name="Id">The runtime's id for the call; opaque.</param>
/// <param name="InputJson">The call's whole <c>input</c> object as raw JSON.</param>
public sealed record ToolUseBlock(string Id, string Name, string InputJson);

/// <summary>A <c>user</c> line carrying the results of tool calls (feature 0002, section 4.1).</summary>
public sealed record ToolResultLine(IReadOnlyList<ToolResultBlock> Results) : StreamLine;

/// <param name="IsError">The block's <c>is_error</c>; absent means false (V-3: a success has no key).</param>
/// <param name="Text">The text of the result: the string, or the text blocks of the list joined by line ends.</param>
/// <param name="OmittedBlocks">Blocks of the list that are not text (an image, for a Read of a picture), counted and not kept (D-8).</param>
/// <param name="Decision">The line's <c>tool_result_meta</c> entry for this call: its <c>permission_decision.decision</c>, if any.</param>
public sealed record ToolResultBlock(string ToolUseId, bool IsError, string Text, int OmittedBlocks, string? Decision);

public sealed record RateLimitLine(LimitState State, DateTimeOffset? ResetsAt) : StreamLine;

/// <param name="Text">The <c>result</c> text. Read only to recognise "Not logged in"; never shown or logged.</param>
/// <param name="StructuredOutput">The <c>structured_output</c> object's raw JSON, on a turn given <c>--json-schema</c> (V3b-1); never logged.</param>
public sealed record ResultLine(bool IsError, int? ApiErrorStatus, string? Text, TurnUsage Usage, string? StructuredOutput = null) : StreamLine
{
    /// <summary>The models <c>modelUsage</c> names, joined (feature 0046, AC-21); null when it names none.</summary>
    public string? Models { get; init; }

    /// <summary>The provider's own safety declined the last reply (<see cref="DeclinedLine"/>), as its <c>stop_reason</c> says.</summary>
    public bool WasDeclined { get; init; }
}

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

    /// <summary>
    /// A key given twice makes the line unreadable: which of the two counts is a reader's choice, so neither is trusted (issue #38,
    /// where the last of two plugin paths would have been believed). No recorded line of any tested CLI holds one.
    /// </summary>
    private static readonly JsonDocumentOptions LineOptions = new() { AllowDuplicateProperties = false };

    public static StreamLine Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        try
        {
            using JsonDocument document = JsonDocument.Parse(line, LineOptions);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new UnparseableLine();
            }

            return Text(root, "type") switch
            {
                "system" when Text(root, "subtype") == "init" => Init(root),
                "system" when Text(root, "subtype") is "model_refusal_fallback" or "model_refusal_no_fallback" => new DeclinedLine(),
                "stream_event" => StreamEvent(root),
                "assistant" => Assistant(root),
                "user" => User(root),
                "rate_limit_event" => RateLimit(root),
                "result" => Result(root),
                "control_request" => new ControlRequestLine(root.TryGetProperty("request", out JsonElement request) && request.ValueKind == JsonValueKind.Object ? Text(request, "subtype") : null),
                _ => new OtherLine(),
            };
        }
        catch (Exception failure) when (IsUnreadable(failure))
        {
            return new UnparseableLine();
        }
    }

    /// <summary>
    /// Not JSON, JSON with a key given twice, or JSON holding half a surrogate pair, which the reader accepts and then throws
    /// <see cref="InvalidOperationException"/> for when its text is asked for (issue #38).
    /// </summary>
    private static bool IsUnreadable(Exception failure) => failure is JsonException or InvalidOperationException;

    /// <summary>The line's <c>type</c>, or null when it is not a JSON object with one.</summary>
    public static string? TypeOf(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        try
        {
            using JsonDocument document = JsonDocument.Parse(line, LineOptions);
            return document.RootElement.ValueKind == JsonValueKind.Object ? Text(document.RootElement, "type") : null;
        }
        catch (Exception failure) when (IsUnreadable(failure))
        {
            return null;
        }
    }

    /// <summary>The one place a string from the CLI decides anything (section 4.4): it was not logged in, so the token was not accepted.</summary>
    public static bool SaysNotLoggedIn(string? resultText) => resultText is not null && resultText.StartsWith(NotLoggedIn, StringComparison.Ordinal);

    private static InitLine Init(JsonElement root)
    {
        List<PluginEntry>? plugins = null;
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

                plugins.Add(new PluginEntry(name, Text(plugin, "path"), Text(plugin, "source")));
            }
        }

        return new InitLine(
            Text(root, "cwd"), Text(root, "session_id"), Text(root, "claude_code_version"),
            Servers(root), Strings(root, "tools"), Count(root, "skills"), Count(root, "slash_commands"),
            HasContent(root, "memory_paths"), plugins, Flag(root, "sandbox_enabled"), Flag(root, "analytics_disabled"), Text(root, "permissionMode"), Strings(root, "agents"));
    }

    /// <summary><c>mcp_servers</c> as name and status; null when it is missing, not a list, or holds an entry of another shape.</summary>
    private static List<McpServer>? Servers(JsonElement root)
    {
        if (!root.TryGetProperty("mcp_servers", out JsonElement listed) || listed.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<McpServer> servers = [];
        foreach (JsonElement server in listed.EnumerateArray())
        {
            if (server.ValueKind != JsonValueKind.Object || Text(server, "name") is not string name || Text(server, "status") is not string status)
            {
                return null;
            }

            servers.Add(new McpServer(name, status));
        }

        return servers;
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
            case "message_delta" when inner.TryGetProperty("delta", out JsonElement ending) && ending.ValueKind == JsonValueKind.Object && Text(ending, "stop_reason") == "refusal":
                return new DeclinedLine();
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
        List<ToolUseBlock> toolUses = [];
        if (message.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                switch (Text(block, "type"))
                {
                    case "text" when Text(block, "text") is string part:
                        text.Append(part);
                        break;
                    case "tool_use":
                        // A call the adapter cannot read whole cannot be checked against the policy: the line is
                        // unparseable and the turn ends (fail closed).
                        if (Text(block, "id") is not { Length: > 0 } id || Text(block, "name") is not { Length: > 0 } name
                            || !block.TryGetProperty("input", out JsonElement input) || input.ValueKind != JsonValueKind.Object)
                        {
                            return new UnparseableLine();
                        }

                        // Where the model wrote half a surrogate pair the CLI acts on U+FFFD but writes the half itself here (seen
                        // on every tested version and 2.1.355, issue #59). The call is judged by the text the CLI acts on.
                        toolUses.Add(new ToolUseBlock(id, name, WithoutHalfPairs(input.GetRawText())));
                        break;
                    default:
                        break;
                }
            }
        }

        bool synthetic = (root.TryGetProperty("is_api_error_message", out JsonElement flagged) && flagged.ValueKind == JsonValueKind.True)
            || Text(message, "model") == "<synthetic>";
        return new AssistantLine(text.ToString(), Text(root, "error"), toolUses, synthetic);
    }

    /// <summary>A <c>user</c> line: its <c>tool_result</c> blocks, or Other when it has none.</summary>
    private static StreamLine User(JsonElement root)
    {
        if (!root.TryGetProperty("message", out JsonElement message) || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out JsonElement content) || content.ValueKind != JsonValueKind.Array)
        {
            return new OtherLine();
        }

        List<ToolResultBlock> results = [];
        foreach (JsonElement block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object || Text(block, "type") != "tool_result")
            {
                continue;
            }

            if (Text(block, "tool_use_id") is not { Length: > 0 } id)
            {
                return new UnparseableLine();
            }

            bool isError = false;
            if (block.TryGetProperty("is_error", out JsonElement flag))
            {
                if (flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return new UnparseableLine();
                }

                isError = flag.GetBoolean();
            }

            (string text, int omitted) = ResultContent(block);
            results.Add(new ToolResultBlock(id, isError, text, omitted, Decision(root, id)));
        }

        return results.Count == 0 ? new OtherLine() : new ToolResultLine(results);
    }

    /// <summary>
    /// <c>content</c> as a string, or as a list whose text blocks are joined and whose other blocks are counted. Text that holds
    /// half a surrogate pair is still read (<see cref="ResultText"/>), so the tripwire sees the result it came in.
    /// </summary>
    private static (string Text, int Omitted) ResultContent(JsonElement block)
    {
        if (!block.TryGetProperty("content", out JsonElement content))
        {
            return (string.Empty, 0);
        }

        if (content.ValueKind == JsonValueKind.String)
        {
            return (ResultText(content), 0);
        }

        if (content.ValueKind != JsonValueKind.Array)
        {
            return (string.Empty, 0);
        }

        List<string> parts = [];
        int omitted = 0;
        foreach (JsonElement part in content.EnumerateArray())
        {
            if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String && ResultText(type) == "text"
                && part.TryGetProperty("text", out JsonElement text) && text.ValueKind == JsonValueKind.String)
            {
                parts.Add(ResultText(text));
            }
            else
            {
                omitted++;
            }
        }

        return (string.Join('\n', parts), omitted);
    }

    /// <summary>
    /// A JSON string's text, with each half of a surrogate pair that has lost its other half drawn as U+FFFD. The rest is kept as it
    /// is: a listing is checked for paths outside the folder, so none of it may be dropped.
    /// </summary>
    private static string ResultText(JsonElement value)
    {
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            using JsonDocument whole = JsonDocument.Parse(WithoutHalfPairs(value.GetRawText()));
            return whole.RootElement.GetString()!;
        }
    }

    /// <summary>The raw JSON with every unpaired surrogate escape made <c>\uFFFD</c>. An escaped backslash before a <c>u</c> is not one.</summary>
    private static string WithoutHalfPairs(string raw)
    {
        const int EscapeLength = 6;
        if (!raw.Contains("\\u", StringComparison.Ordinal))
        {
            return raw;
        }

        System.Text.StringBuilder readable = new(raw.Length);
        int at = 0;
        while (at < raw.Length)
        {
            int length = raw[at] != '\\' ? 1 : raw[at + 1] == 'u' ? EscapeLength : 2;
            if (length == EscapeLength && char.IsSurrogate(Unit(at)))
            {
                bool paired = char.IsHighSurrogate(Unit(at)) && raw.AsSpan(at + EscapeLength).StartsWith("\\u", StringComparison.Ordinal) && char.IsLowSurrogate(Unit(at + EscapeLength));
                if (!paired)
                {
                    readable.Append("\\uFFFD");
                    at += EscapeLength;
                    continue;
                }

                length = 2 * EscapeLength;
            }

            readable.Append(raw, at, length);
            at += length;
        }

        return readable.ToString();

        char Unit(int escape) => (char)ushort.Parse(raw.AsSpan(escape + 2, 4), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The <c>permission_decision.decision</c> of the line's <c>tool_result_meta</c> entry for the call, if there is one.</summary>
    private static string? Decision(JsonElement root, string id)
    {
        if (!root.TryGetProperty("tool_result_meta", out JsonElement meta) || meta.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement entry in meta.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Object && Text(entry, "id") == id
                && entry.TryGetProperty("permission_decision", out JsonElement decision) && decision.ValueKind == JsonValueKind.Object)
            {
                return Text(decision, "decision");
            }
        }

        return null;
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
        string? structured = root.TryGetProperty("structured_output", out JsonElement returned) && returned.ValueKind != JsonValueKind.Null ? returned.GetRawText() : null;
        string models = root.TryGetProperty("modelUsage", out JsonElement used) && used.ValueKind == JsonValueKind.Object
            ? string.Join(CheckReply.BetweenModels, used.EnumerateObject().Select(model => model.Name))
            : string.Empty;
        return new ResultLine(isError.GetBoolean(), (int?)Number(root, "api_error_status"), Text(root, "result"), counts, structured) { Models = models.Length > 0 ? models : null, WasDeclined = Text(root, "stop_reason") == "refusal" };
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) ? number : null;

    /// <summary>The field as a list of strings; null when it is missing, not a list, or holds anything but strings.</summary>
    private static List<string>? Strings(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<string> strings = [];
        foreach (JsonElement entry in value.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            strings.Add(entry.GetString()!);
        }

        return strings;
    }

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
