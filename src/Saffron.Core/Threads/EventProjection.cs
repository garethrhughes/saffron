using System.Globalization;
using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Threads;

/// <summary>
/// The thread view and the event log panel are both read from the events (feature brief 0001, section 3.2).
/// The log's rows carry sizes and names, never message text (section 6.4).
/// </summary>
public static class EventProjection
{
    /// <summary>How much of a snapshot's commit id the event log shows (feature 0005, section 7.2).</summary>
    private const int ShownCommitLength = 12;

    /// <summary>The most items of one returned list the thread draws.</summary>
    public const int MaxShownLines = 50;

    /// <summary>The row the thread view draws for an event, or null for a kind it does not draw.</summary>
    public static ThreadItem? ToItem(StoredEvent stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        try
        {
            switch (stored.Kind)
            {
                case EventKinds.Message:
                    MessagePayload message = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.MessagePayload)!;
                    return message.Role == MessageRoles.User
                        ? UserItem(stored, message)
                        : new AgentMessageItem(stored.Seq, BlockParser.ParseMessage(message.Text), IsStreaming: false, WasInterrupted: message.Interrupted == true, message.Model);
                case EventKinds.Error:
                    ErrorPayload error = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ErrorPayload)!;
                    return new RunErrorItem(
                        stored.Seq, RunErrorNames.Parse(error.Kind), error.Retryable,
                        error.RetryAfter is long at ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null);
                case EventKinds.ToolCall:
                    ToolCallPayload call = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ToolCallPayload)!;
                    return new ToolCallItem(stored.Seq, call.Tool, KindOf(call.Effect), call.Target, ToolCallStatus.Running, Tail: null);
                case EventKinds.StepFinished:
                    return ReturnedOf(stored.Seq, JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StepFinishedPayload)!);
                default:
                    return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A typed message, or a Retry's divider with its time and the user's note alone (DQ-33). A Retry written before the
    /// note was kept on its own sent the fixed text when there was no note.
    /// </summary>
    private static ThreadItem UserItem(StoredEvent stored, MessagePayload message)
    {
        if (message.Origin == MessageOrigins.AskedAgain)
        {
            return new AskedAgainItem(stored.Seq);
        }

        if (message.Origin != MessageOrigins.Retry)
        {
            return new UserMessageItem(stored.Seq, message.Text);
        }

        string note = message.Note ?? (message.Text == ThreadEngine.RetryText ? string.Empty : message.Text);
        return new UserMessageItem(stored.Seq, note, IsRetry: true, stored.At);
    }

    /// <summary>
    /// The returned block of a completed agent step (feature 0008, section 6), or null for a step that returned nothing:
    /// the assistant's, a failed or stopped one. Each field in the order the step kept them, drawn as its declared type.
    /// </summary>
    public static ReturnedItem? ReturnedOf(long seq, StepFinishedPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Output is not { ValueKind: JsonValueKind.Object } output)
        {
            return null;
        }

        List<ReturnedField> fields = [];
        foreach (JsonProperty property in output.EnumerateObject())
        {
            string? type = payload.Types is { } types && types.TryGetValue(property.Name, out string? named) ? named : null;
            fields.Add(FieldOf(property.Name, type, property.Value));
        }

        return new ReturnedItem(seq, fields);
    }

    private static ReturnedField FieldOf(string name, string? type, JsonElement value)
    {
        ReturnedValueKind kind = type switch
        {
            "number" or "boolean" => ReturnedValueKind.Value,
            "one_of" => ReturnedValueKind.Status,
            "path" or "paths" => ReturnedValueKind.Paths,
            "list" => ReturnedValueKind.List,
            "objects" => ReturnedValueKind.Objects,
            _ => ReturnedValueKind.Text,
        };
        if (value.ValueKind != JsonValueKind.Array)
        {
            return new ReturnedField(name, kind, [Scalar(value)]);
        }

        // Infosec review of 3b, L-3: a list is drawn up to a point, so a long reply cannot hold up the window.
        int count = value.GetArrayLength();
        List<string> lines = [.. value.EnumerateArray().Take(MaxShownLines).Select(item => item.ValueKind == JsonValueKind.Object ? ObjectLine(item) : Scalar(item))];
        if (count > MaxShownLines)
        {
            lines.Add($"And {count - MaxShownLines} more.");
        }

        return new ReturnedField(name, kind, lines);
    }

    private static string ObjectLine(JsonElement item) =>
        string.Join(" · ", item.EnumerateObject().Select(property => $"{property.Name}: {Scalar(property.Value)}"));

    private static string Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(Scalar)),
        _ => value.GetRawText(),
    };

    /// <summary>
    /// The rows for a page of item events, each tool call with the status its result gives it.
    /// <paramref name="results"/> are the <c>tool_result</c> events whose <c>ref_seq</c> falls in the page,
    /// read separately so that a result past the page's end still counts (section 4.5).
    /// </summary>
    public static List<ThreadItem> ToItems(IEnumerable<StoredEvent> page, IReadOnlyList<StoredEvent> results)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(results);
        Dictionary<long, StoredEvent> byCall = [];
        foreach (StoredEvent result in results)
        {
            if (result.RefSeq is long call)
            {
                byCall[call] = result;
            }
        }

        List<ThreadItem> items = [];
        foreach (StoredEvent stored in page)
        {
            ThreadItem? item = ToItem(stored);
            if (item is ToolCallItem call && byCall.TryGetValue(call.Seq, out StoredEvent? result))
            {
                item = WithResult(call, result);
            }

            if (item is not null)
            {
                items.Add(item);
            }
        }

        return items;
    }

    /// <summary>The call as its result leaves it. A result that cannot be read leaves the call as it was.</summary>
    public static ToolCallItem WithResult(ToolCallItem call, StoredEvent result)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(result);
        try
        {
            ToolResultPayload payload = JsonSerializer.Deserialize(result.PayloadJson, EventJson.Default.ToolResultPayload)!;
            return call with { Status = StatusOf(payload.Outcome), Tail = payload.Tail, Decision = ToolDecisions.Parse(payload.Decision) };
        }
        catch (JsonException)
        {
            return call;
        }
    }

    /// <summary>D-15: the row's colour comes from what the tool does, never from its name.</summary>
    public static ToolKind KindOf(string effect) => effect switch
    {
        "reads" or "writes" => ToolKind.File,
        "runs" => ToolKind.Command,
        _ => ToolKind.Other,
    };

    public static ToolCallStatus StatusOf(string outcome) => outcome switch
    {
        ToolOutcomes.Succeeded => ToolCallStatus.Succeeded,
        ToolOutcomes.Denied => ToolCallStatus.Denied,
        ToolOutcomes.Interrupted => ToolCallStatus.Interrupted,
        ToolOutcomes.Refused => ToolCallStatus.Refused,
        _ => ToolCallStatus.Failed,
    };

    public static EventLogRow ToRow(StoredEvent stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return new EventLogRow(stored.Seq, stored.At, stored.Kind, stored.StepExecutionId, Fields(stored));
    }

    private static List<EventLogField> Fields(StoredEvent stored)
    {
        List<EventLogField> fields = [];
        try
        {
            switch (stored.Kind)
            {
                case EventKinds.Message:
                    MessagePayload message = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.MessagePayload)!;
                    fields.Add(new EventLogField("role", message.Role));
                    fields.Add(Number("chars", message.Text.Length));
                    if (message.Interrupted == true)
                    {
                        fields.Add(new EventLogField("interrupted", "true"));
                    }

                    if (message.Origin is string origin)
                    {
                        fields.Add(new EventLogField("origin", origin));
                    }

                    break;
                case EventKinds.ToolCall:
                    // Never the target, the input or a path (section 4.5).
                    ToolCallPayload call = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ToolCallPayload)!;
                    fields.Add(new EventLogField("tool", call.Tool));
                    fields.Add(new EventLogField("effect", call.Effect));
                    fields.Add(new EventLogField("verdict", call.Verdict));
                    fields.Add(Number("input_chars", call.InputChars));
                    fields.Add(Flag("in_blob", stored.BlobRef is not null));
                    break;
                case EventKinds.ToolResult:
                    ToolResultPayload result = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ToolResultPayload)!;
                    fields.Add(Number("call_seq", stored.RefSeq ?? 0));
                    fields.Add(new EventLogField("outcome", result.Outcome));
                    fields.Add(Number("output_chars", result.OutputChars));
                    fields.Add(Flag("in_blob", stored.BlobRef is not null));
                    break;
                case EventKinds.Request:
                    // Never the command, the offer's words or the reason (feature 0003, section 5.2).
                    RequestPayload request = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.RequestPayload)!;
                    fields.Add(new EventLogField("tool", request.Tool));
                    fields.Add(new EventLogField("rule", request.Rule));
                    fields.Add(new EventLogField("offer", request.Offer));
                    break;
                case EventKinds.Decision:
                    // Never the note or a rule's words.
                    DecisionPayload decision = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.DecisionPayload)!;
                    fields.Add(new EventLogField("outcome", decision.Outcome));
                    fields.Add(new EventLogField("by", decision.By));
                    if (decision.Scope is string scope)
                    {
                        fields.Add(new EventLogField("scope", scope));
                    }

                    fields.Add(Number("note_chars", decision.NoteChars));
                    break;
                case EventKinds.StepStarted:
                    StepStartedPayload started = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StepStartedPayload)!;
                    fields.Add(new EventLogField("agent", started.Agent));
                    fields.Add(new EventLogField("model", started.Model));
                    fields.Add(new EventLogField("run_id", started.RunId));
                    if (started.Attempt is int attempt)
                    {
                        fields.Add(Number("attempt", attempt));
                    }

                    break;
                case EventKinds.StepFinished:
                    // Feature 0008, AC-7: counts and a size, never a returned value or a reason's words.
                    StepFinishedPayload finished = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StepFinishedPayload)!;
                    fields.Add(new EventLogField("outcome", finished.Outcome));
                    if (finished.Output is { ValueKind: JsonValueKind.Object } output)
                    {
                        fields.Add(Number("fields", output.EnumerateObject().Count()));
                        fields.Add(Number("output_chars", output.GetRawText().Length));
                    }

                    if (finished.Problems is { Count: > 0 } problems)
                    {
                        fields.Add(Number("problems", problems.Count));
                    }

                    break;
                case EventKinds.Usage:
                    UsagePayload usage = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.UsagePayload)!;
                    fields.Add(Number("input_tokens", usage.InputTokens));
                    fields.Add(Number("output_tokens", usage.OutputTokens));
                    fields.Add(Number("cache_read_tokens", usage.CacheReadTokens));
                    fields.Add(Number("cache_write_tokens", usage.CacheWriteTokens));
                    fields.Add(Number("duration_ms", usage.DurationMs));
                    fields.Add(Number("provider_duration_ms", usage.ProviderDurationMs));
                    break;
                case EventKinds.StateChanged:
                    StateChangedPayload changed = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StateChangedPayload)!;
                    fields.Add(new EventLogField("from", changed.From));
                    fields.Add(new EventLogField("to", changed.To));
                    if (changed.Reason is not null)
                    {
                        fields.Add(new EventLogField("reason", changed.Reason));
                    }

                    break;
                case EventKinds.Error:
                    ErrorPayload error = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ErrorPayload)!;
                    fields.Add(new EventLogField("kind", error.Kind));
                    fields.Add(new EventLogField("code", error.Code));
                    fields.Add(new EventLogField("retryable", error.Retryable ? "true" : "false"));
                    break;
                case EventKinds.Snapshot:
                    // Feature 0005, section 7.2: never a path, a file name or a count of files.
                    SnapshotPayload snapshot = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.SnapshotPayload)!;
                    fields.Add(new EventLogField("kind", snapshot.Kind));
                    fields.Add(new EventLogField("outcome", snapshot.Outcome));
                    if (snapshot.N is int number)
                    {
                        fields.Add(Number("n", number));
                    }

                    if (snapshot.Commit is string commit)
                    {
                        fields.Add(new EventLogField("commit", commit.Length <= ShownCommitLength ? commit : commit[..ShownCommitLength]));
                    }

                    if (snapshot.Code is string code)
                    {
                        fields.Add(new EventLogField("code", code));
                    }

                    break;
                default:
                    break;
            }
        }
        catch (JsonException)
        {
            fields.Clear();
        }

        return fields;
    }

    private static EventLogField Number(string name, long value) => new(name, value.ToString(CultureInfo.InvariantCulture));

    private static EventLogField Flag(string name, bool value) => new(name, value ? "true" : "false");
}
