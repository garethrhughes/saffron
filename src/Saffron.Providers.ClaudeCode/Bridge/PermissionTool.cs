using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Core.Bridge;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Tools;

namespace Saffron.Providers.ClaudeCode.Bridge;

/// <summary>
/// The CLI's permission prompt tool, behind the bridge (feature 0003, sections 2.1 and 4.1). The bridge forwards the
/// <c>tools/call</c> arguments as they are: <c>{tool_name, input, tool_use_id}</c>, the shape S3 and V2b-1 recorded. This
/// is where they are read, checked against the folder policy (the same verdict the tripwire uses), handed to Core,
/// and answered <c>{"behavior":"allow"}</c> or <c>{"behavior":"deny","message":…}</c>. It remembers what it allowed
/// and denied, for the tripwire (section 4.5). Never logs an input, a command or a message.
/// </summary>
public sealed partial class PermissionTool(ITurnHost host, TurnRequest request, TurnClock clock, ILogger logger, CancellationToken turn) : IBridgeHandler
{
    /// <summary>What the agent is told when the arguments cannot be read: nothing is asked, and nothing runs.</summary>
    public const string UnreadableMessage = "Saffron could not read this permission request.";

    /// <summary>The reply when Core could not decide (it stopped, or could not write): the CLI treats an error as not allowed (V2b-6).</summary>
    public const string UndecidedCode = "undecided";

    private const string Allow = "{\"behavior\":\"allow\"}";

    private readonly Lock _gate = new();
    /// <summary>The hub's answers by call id, oldest first: an id the runtime used again is answered again, in order.</summary>
    private readonly Dictionary<string, Queue<bool>> _answers = new(StringComparer.Ordinal);

    /// <summary>
    /// The hub's answer for the call whose result has just been read, taken so a later call with the same id gets its
    /// own: true for <c>allow</c>, false for <c>deny</c>, null when the hub was never asked (section 4.5).
    /// </summary>
    public bool? TakeAnswer(string callId)
    {
        lock (_gate)
        {
            if (!_answers.TryGetValue(callId, out Queue<bool>? answers) || !answers.TryDequeue(out bool allowed))
            {
                return null;
            }

            if (answers.Count == 0)
            {
                _answers.Remove(callId);
            }

            return allowed;
        }
    }

    public async ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (Parse(arguments, FolderPolicy.For(request), request.GrantedTools) is not PermissionRequest asked)
        {
            PermissionToolCall(logger, "unreadable", ToolEffect.Other, ToolVerdict.NotGranted, PermissionFlags.None);
            return BridgeReply.Answer(DenyText(UnreadableMessage));
        }

        string loggedName = ToolNames.ForLog(asked.Tool, SpawnContract.KnownTools);
        PermissionToolCall(logger, loggedName, asked.Effect, asked.Verdict, asked.Flags);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, turn);
        clock.RequestStarted();
        bool allowed = false;
        try
        {
            PermissionDecision decision = await host.RequestPermissionAsync(asked, either.Token).ConfigureAwait(false);
            allowed = decision is PermissionAllowed;
            lock (_gate)
            {
                if (!_answers.TryGetValue(asked.CallId, out Queue<bool>? answers))
                {
                    _answers[asked.CallId] = answers = new Queue<bool>();
                }

                answers.Enqueue(allowed);
            }

            return BridgeReply.Answer(decision is PermissionDenied denied ? DenyText(denied.Message) : Allow);
        }
        catch (OperationCanceledException)
        {
            return BridgeReply.Error(UndecidedCode);
        }
        catch (Exception failure) when (failure is Core.Storage.StoreWriteException or InvalidOperationException)
        {
            // Core could not make the call durable: nothing may run on it.
            return BridgeReply.Error(UndecidedCode);
        }
        finally
        {
            clock.RequestEnded(asked.CallId, allowed);
        }
    }

    /// <summary>
    /// The request in the arguments, or null when they are not an object with a string <c>tool_name</c>, an object
    /// <c>input</c> and a string <c>tool_use_id</c>. The verdict is the folder policy's (section 4.1); for a command, the
    /// command text exactly as given and the agent's description; the flags from <c>dangerouslyDisableSandbox</c> and
    /// <c>run_in_background</c>, each set when the field is there and is anything but <c>false</c>.
    /// </summary>
    public static PermissionRequest? Parse(JsonElement arguments, FolderPolicy folder, IReadOnlyCollection<string> granted)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("tool_name", out JsonElement name) || name.ValueKind != JsonValueKind.String || name.GetString() is not { Length: > 0 } tool
            || !arguments.TryGetProperty("input", out JsonElement input) || input.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("tool_use_id", out JsonElement id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 } callId)
        {
            return null;
        }

        string inputJson = input.GetRawText();
        ToolEffect effect = FolderToolPolicy.Effect(tool);
        string? command = effect == ToolEffect.Runs ? StringField(input, "command") : null;
        string? reason = effect == ToolEffect.Runs ? StringField(input, "description") : null;
        PermissionFlags flags = PermissionFlags.None;
        if (IsSet(input, "dangerouslyDisableSandbox"))
        {
            flags |= PermissionFlags.UnsandboxedRequested;
        }

        if (IsSet(input, "run_in_background"))
        {
            flags |= PermissionFlags.Background;
        }

        return new PermissionRequest(
            callId, tool, effect, FolderToolPolicy.Target(inputJson, folder.WorkingDirectory), inputJson, FolderToolPolicy.Verdict(tool, inputJson, folder, granted),
            command, reason, flags);
    }

    /// <summary>The deny answer the CLI reads: the message is what the agent is told.</summary>
    public static string DenyText(string message)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("behavior", "deny");
            writer.WriteString("message", message);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string? StringField(JsonElement input, string field) =>
        input.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Present and anything but <c>false</c>: a string, a number, null, an object all count as asking for it (section 4.1).</summary>
    private static bool IsSet(JsonElement input, string field) =>
        input.TryGetProperty(field, out JsonElement value) && value.ValueKind != JsonValueKind.False;

    [LoggerMessage(EventId = 4020, Level = LogLevel.Information, Message = "Permission tool call: {Tool}, effect {Effect}, verdict {Verdict}, flags {Flags}")]
    private static partial void PermissionToolCall(ILogger logger, string tool, ToolEffect effect, ToolVerdict verdict, PermissionFlags flags);
}
