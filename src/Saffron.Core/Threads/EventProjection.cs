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
                        ? new UserMessageItem(stored.Seq, message.Text)
                        : new AgentMessageItem(stored.Seq, BlockParser.ParseMessage(message.Text), IsStreaming: false, WasInterrupted: message.Interrupted == true);
                case EventKinds.Error:
                    ErrorPayload error = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.ErrorPayload)!;
                    return new RunErrorItem(
                        stored.Seq, RunErrorNames.Parse(error.Kind), error.Retryable,
                        error.RetryAfter is long at ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null);
                default:
                    return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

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

                    break;
                case EventKinds.StepStarted:
                    StepStartedPayload started = JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StepStartedPayload)!;
                    fields.Add(new EventLogField("agent", started.Agent));
                    fields.Add(new EventLogField("model", started.Model));
                    fields.Add(new EventLogField("run_id", started.RunId));
                    break;
                case EventKinds.StepFinished:
                    fields.Add(new EventLogField("outcome", JsonSerializer.Deserialize(stored.PayloadJson, EventJson.Default.StepFinishedPayload)!.Outcome));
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
}
