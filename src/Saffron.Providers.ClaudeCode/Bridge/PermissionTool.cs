using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Bridge.Protocol;
using Saffron.Core.Bridge;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Tools;

namespace Saffron.Providers.ClaudeCode.Bridge;

/// <summary>
/// The CLI's permission prompt tool, behind the bridge (feature 0003, sections 2.1 and 4.1). The bridge forwards the
/// <c>tools/call</c> arguments as they are: <c>{tool_name, input, tool_use_id}</c>, the shape S3 and V2b-1 recorded. This
/// is where they are read, checked against the folder policy (the same verdict the tripwire uses), handed to Core,
/// and answered <c>{"behavior":"allow"}</c>, with the changed input for a call Saffron narrows (<see cref="FolderToolPolicy.Narrowed"/>), or <c>{"behavior":"deny","message":…}</c>. It remembers what it allowed
/// and denied, for the tripwire (section 4.5). Never logs an input, a command or a message.
///
/// Slice 2e (feature 0006, section 3.6): it also serves the bridge's <c>run</c>, Saffron's command tool. The CLI calls
/// it with the command's own fields and its tool-use id in <c>_meta</c>; Core decides it and runs it in Saffron's sandbox
/// (<see cref="ITurnHost.RunCommandAsync"/>), and what it allowed is remembered for the tripwire as for any call. Feature 0038's
/// <c>check_saffron_file</c> is served the same way (<see cref="ITurnHost.CheckFileAsync"/>), and so is a connection's tool
/// (feature 0039, <see cref="ITurnHost.CallConnectionToolAsync"/>).
/// </summary>
public sealed partial class PermissionTool(ITurnHost host, TurnRequest request, TurnClock clock, ILogger logger, CancellationToken turn) : IBridgeHandler
{
    public bool ChangesFiles { get; } = ScratchpadPolicy.ChangesFiles(request.GrantedTools);

    /// <summary>What the agent is told when the arguments cannot be read: nothing is asked, and nothing runs.</summary>
    public const string UnreadableMessage = "Saffron could not read this permission request.";

    /// <summary>The reply when Core could not decide (it stopped, or could not write): the CLI treats an error as not allowed (V2b-6).</summary>
    public const string UndecidedCode = "undecided";

    /// <summary>What the agent is told when a command call cannot be read: nothing ran.</summary>
    public const string UnreadableCommandMessage = "Saffron could not read this command request, so nothing ran.";

    /// <summary>What the agent is told when a file check cannot be read: nothing was checked (feature 0038).</summary>
    public const string UnreadableCheckMessage = "Saffron could not read this request. It takes one path, as text. Nothing was checked.";

    /// <summary>What the agent is told when a call of a connection's tool cannot be read: Core is not asked (feature 0039; DQ-293, provisional).</summary>
    public const string UnreadableConnectionMessage = "Saffron could not read this request. Nothing was sent.";

    /// <summary>Feature 0024 (review round 1, suggestion): a <c>run</c> call whose <c>network</c> is there but not a JSON boolean.</summary>
    public const string NetworkNotBooleanMessage = "network must be true or false. Nothing ran.";

    /// <summary>
    /// Feature 0024, round 3 (from feature 0026's review): an input with a key twice, at any depth, is refused before any
    /// decision, so no two readers (first wins, last wins) can disagree about it, above all about <c>network</c>.
    /// </summary>
    public const string RepeatedKeyMessage = "The input has a repeated key. Nothing ran.";

    /// <summary>The key under the request's <c>_meta</c> where the CLI puts the call's tool-use id (C-3, CLI 2.1.334).</summary>
    public const string ToolUseIdKey = "claudecode/toolUseId";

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

    /// <summary>A call of one of the bridge's tools: <c>approve</c> as in slice 2b, <c>run</c> from 2e, <c>check_saffron_file</c> from feature 0038, the turn's connection tools from 0039; any other is refused.</summary>
    public ValueTask<BridgeReply> HandleAsync(BridgeCall forwarded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(forwarded);
        return forwarded.Tool switch
        {
            Saffron.Bridge.Protocol.Mcp.McpResults.ApproveTool => HandleAsync(forwarded.Arguments, cancellationToken),
            Saffron.Bridge.Protocol.Mcp.McpResults.RunTool => RunAsync(forwarded, cancellationToken),
            Saffron.Bridge.Protocol.Mcp.McpResults.CheckTool => CheckAsync(forwarded, cancellationToken),
            _ when request.ConnectionTools.Any(offered => string.Equals(offered.Name, forwarded.Tool, StringComparison.Ordinal)) => CallConnectionAsync(forwarded, cancellationToken),
            _ => ValueTask.FromResult(BridgeReply.Error(BridgeHub.UnknownToolCode)),
        };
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
            Remember(asked.CallId, allowed);

            return BridgeReply.Answer(decision is PermissionDenied denied ? DenyText(denied.Message) : AllowText(asked, arguments));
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

    private async ValueTask<BridgeReply> RunAsync(BridgeCall forwarded, CancellationToken cancellationToken)
    {
        // An input whose text cannot be read (issue #59) has keys that cannot even be compared: ParseCommand refuses it, below.
        bool readable = JsonText.IsReadable(forwarded.Arguments);
        if (readable && HasRepeatedKey(forwarded.Arguments))
        {
            PermissionToolCall(logger, "unreadable", ToolEffect.Runs, ToolVerdict.NotGranted, PermissionFlags.None);
            return BridgeReply.Failure(RepeatedKeyMessage);
        }

        if (readable && HasNonBooleanNetwork(forwarded.Arguments))
        {
            PermissionToolCall(logger, "unreadable", ToolEffect.Runs, ToolVerdict.NotGranted, PermissionFlags.None);
            return BridgeReply.Failure(NetworkNotBooleanMessage);
        }

        if (ParseCommand(forwarded, FolderPolicy.For(request), request.GrantedTools) is not { } parsed)
        {
            PermissionToolCall(logger, "unreadable", ToolEffect.Runs, ToolVerdict.NotGranted, PermissionFlags.None);
            return BridgeReply.Failure(UnreadableCommandMessage);
        }

        (PermissionRequest asked, double? timeout) = parsed;
        return await ServedAsync(asked, token => host.RunCommandAsync(asked, timeout, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Feature 0038: the arguments are read or refused as a command's are; Core decides, checks the path and words the answer.</summary>
    private async ValueTask<BridgeReply> CheckAsync(BridgeCall forwarded, CancellationToken cancellationToken)
    {
        if (ParseCheck(forwarded, FolderPolicy.For(request), request.GrantedTools) is not { } parsed)
        {
            PermissionToolCall(logger, "unreadable", ToolEffect.Reads, ToolVerdict.NotGranted, PermissionFlags.None);
            return BridgeReply.Failure(UnreadableCheckMessage);
        }

        return await ServedAsync(parsed.Request, token => host.CheckFileAsync(parsed.Request, parsed.Path, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Feature 0039: a connection's tool, by the name it was offered under, with the input to the byte as it came: what Core decides on and
    /// shows is what it would send. One that two readers could read differently, or that cannot be tied to its call, is refused here.
    /// </summary>
    private async ValueTask<BridgeReply> CallConnectionAsync(BridgeCall forwarded, CancellationToken cancellationToken)
    {
        JsonElement input = forwarded.Arguments;
        if (input.ValueKind != JsonValueKind.Object || !JsonText.IsReadable(input) || HasRepeatedKey(input) || CallIdOf(forwarded) is not string callId)
        {
            PermissionToolCall(logger, "unreadable", ToolEffect.Other, ToolVerdict.NotGranted, PermissionFlags.None);
            return BridgeReply.Failure(UnreadableConnectionMessage);
        }

        PermissionRequest asked = new(callId, forwarded.Tool, ToolEffect.Other, Target: string.Empty, input.GetRawText(), ToolVerdict.Allowed, Command: null, Reason: null, PermissionFlags.None);
        return await ServedAsync(asked, token => host.CallConnectionToolAsync(asked, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A call Core decides and carries out inside the bridge's own call, its answer remembered for the tripwire.</summary>
    private async ValueTask<BridgeReply> ServedAsync(PermissionRequest asked, Func<CancellationToken, ValueTask<CommandReply>> serve, CancellationToken cancellationToken)
    {
        string loggedName = ToolNames.ForLog(asked.Tool, SpawnContract.KnownTools);
        PermissionToolCall(logger, loggedName, asked.Effect, asked.Verdict, asked.Flags);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, turn);
        clock.RequestStarted();
        bool allowed = false;
        try
        {
            CommandReply reply = await serve(either.Token).ConfigureAwait(false);
            allowed = reply.Allowed;
            Remember(asked.CallId, allowed);
            return reply.IsError ? BridgeReply.Failure(reply.Text) : BridgeReply.Answer(reply.Text);
        }
        catch (OperationCanceledException)
        {
            return BridgeReply.Error(UndecidedCode);
        }
        catch (Exception failure) when (failure is Core.Storage.StoreWriteException or InvalidOperationException)
        {
            // Core could not make the call durable, or failed after it: the agent is told nothing was decided. A command
            // may have run before the failure; no success is remembered for it, so the tripwire reads any as a breach.
            return BridgeReply.Error(UndecidedCode);
        }
        finally
        {
            clock.RequestEnded(asked.CallId, allowed);
        }
    }

    /// <summary>
    /// A <c>run</c> call as a permission request for Core's command tool, with the agent's timeout; null when its arguments
    /// are not an object with a non-empty string <c>command</c>, or its <c>_meta</c> has no tool-use id to tie it to the
    /// call the tripwire sees, or either holds half a surrogate pair anywhere (issue #59). The verdict is the folder policy's for a command; the flags are set as for Bash, should the
    /// model send Bash's fields, so the fixed rules refuse them.
    /// </summary>
    public static (PermissionRequest Request, double? Timeout)? ParseCommand(BridgeCall forwarded, FolderPolicy folder, IReadOnlyCollection<string> granted)
    {
        ArgumentNullException.ThrowIfNull(forwarded);
        ArgumentNullException.ThrowIfNull(folder);
        JsonElement input = forwarded.Arguments;
        if (!JsonText.IsReadable(input) || CallIdOf(forwarded) is not string callId
            || input.ValueKind != JsonValueKind.Object || StringField(input, "command") is not { Length: > 0 } command)
        {
            return null;
        }

        double? timeout = input.TryGetProperty("timeout", out JsonElement asked) && asked.ValueKind == JsonValueKind.Number && asked.TryGetDouble(out double value) ? value : null;
        PermissionFlags flags = PermissionFlags.None;
        if (IsSet(input, "dangerouslyDisableSandbox"))
        {
            flags |= PermissionFlags.UnsandboxedRequested;
        }

        if (IsSet(input, "run_in_background"))
        {
            flags |= PermissionFlags.Background;
        }

        // Feature 0024, AC-1: a JSON true asks for the network; false or no field is a command without it; anything else is
        // not read as either (RunAsync tells the agent so).
        if (HasNonBooleanNetwork(input) || HasRepeatedKey(input))
        {
            return null;
        }

        if (input.TryGetProperty("network", out JsonElement network) && network.ValueKind == JsonValueKind.True)
        {
            flags |= PermissionFlags.Network;
        }

        string inputJson = input.GetRawText();
        string tool = SpawnContract.CoreCommandTool;
        PermissionRequest parsed = new(
            callId, tool, ToolEffect.Runs, FolderToolPolicy.Target(inputJson, folder.WorkingDirectory), inputJson, FolderToolPolicy.Verdict(tool, inputJson, folder, granted),
            command, StringField(input, "description"), flags);
        return (parsed, timeout);
    }

    /// <summary>
    /// A <c>check_saffron_file</c> call as a read for Core, and the path it names; null when its arguments are not an object with a
    /// non-empty string <c>path</c>, hold a key twice or half a surrogate pair, or its <c>_meta</c> has no tool-use id.
    /// </summary>
    public static (PermissionRequest Request, string Path)? ParseCheck(BridgeCall forwarded, FolderPolicy folder, IReadOnlyCollection<string> granted)
    {
        ArgumentNullException.ThrowIfNull(forwarded);
        ArgumentNullException.ThrowIfNull(folder);
        JsonElement input = forwarded.Arguments;
        if (!JsonText.IsReadable(input) || HasRepeatedKey(input) || CallIdOf(forwarded) is not string callId
            || input.ValueKind != JsonValueKind.Object || StringField(input, "path") is not { Length: > 0 } path)
        {
            return null;
        }

        string inputJson = input.GetRawText();
        const string Tool = SpawnContract.CoreCheckTool;
        return (new PermissionRequest(
            callId, Tool, ToolEffect.Reads, FolderToolPolicy.Target(inputJson, folder.WorkingDirectory), inputJson, FolderToolPolicy.Verdict(Tool, inputJson, folder, granted),
            Command: null, Reason: null, PermissionFlags.None), path);
    }

    /// <summary>The tool-use id in a forwarded call's <c>_meta</c>; null when there is none that can be read.</summary>
    private static string? CallIdOf(BridgeCall forwarded) =>
        forwarded.Meta is JsonElement meta && meta.ValueKind == JsonValueKind.Object && JsonText.IsReadable(meta)
        && meta.TryGetProperty(ToolUseIdKey, out JsonElement id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } callId
            ? callId
            : null;

    /// <summary>The arguments have a <c>network</c> field that is neither JSON <c>true</c> nor <c>false</c>.</summary>
    /// <summary>Whether an object anywhere in <paramref name="value"/> holds a key twice (see <see cref="RepeatedKeyMessage"/>).</summary>
    private static bool HasRepeatedKey(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                HashSet<string> names = new(StringComparer.Ordinal);
                foreach (JsonProperty property in value.EnumerateObject())
                {
                    if (!names.Add(property.Name) || HasRepeatedKey(property.Value))
                    {
                        return true;
                    }
                }

                return false;
            case JsonValueKind.Array:
                return value.EnumerateArray().Any(HasRepeatedKey);
            default:
                return false;
        }
    }

    private static bool HasNonBooleanNetwork(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty("network", out JsonElement network)
        && network.ValueKind is not (JsonValueKind.True or JsonValueKind.False);

    private void Remember(string callId, bool allowed)
    {
        lock (_gate)
        {
            if (!_answers.TryGetValue(callId, out Queue<bool>? answers))
            {
                _answers[callId] = answers = new Queue<bool>();
            }

            answers.Enqueue(allowed);
        }
    }

    /// <summary>
    /// The request in the arguments, or null when they are not an object with a string <c>tool_name</c>, an object
    /// <c>input</c> and a string <c>tool_use_id</c>, or hold half a surrogate pair anywhere, a Write's content included
    /// (issue #59). The verdict is the folder policy's (section 4.1); for a command, the
    /// command text exactly as given and the agent's description; the flags from <c>dangerouslyDisableSandbox</c> and
    /// <c>run_in_background</c>, each set when the field is there and is anything but <c>false</c>.
    /// </summary>
    public static PermissionRequest? Parse(JsonElement arguments, FolderPolicy folder, IReadOnlyCollection<string> granted)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (arguments.ValueKind != JsonValueKind.Object || !JsonText.IsReadable(arguments)
            || !arguments.TryGetProperty("tool_name", out JsonElement name) || name.ValueKind != JsonValueKind.String || name.GetString() is not { Length: > 0 } tool
            || !arguments.TryGetProperty("input", out JsonElement input) || input.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("tool_use_id", out JsonElement id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 } callId)
        {
            return null;
        }

        // Feature 0006, section 3.6: the CLI's own Bash is never granted, so an ask for it is refused; the bridge's run is
        // Core's command tool (the CLI does not ask for it: the policy allows it, and the hub decides inside the call).
        tool = SpawnContract.CoreName(tool);
        string inputJson = FolderToolPolicy.Narrowed(tool, input.GetRawText());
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

        string target = FolderToolPolicy.Target(inputJson, folder.WorkingDirectory);
        return new PermissionRequest(callId, tool, effect, target, inputJson, FolderToolPolicy.VerdictWhenAsked(tool, inputJson, folder, granted), command, reason, flags)
        {
            Filter = FolderToolPolicy.FilterIn(tool, input.GetRawText(), inputJson, target),
        };
    }

    /// <summary>The allow answer the CLI reads: with the input Core decided, when Saffron changed it, which the CLI then runs instead of its own.</summary>
    private static string AllowText(PermissionRequest asked, JsonElement arguments) =>
        asked.InputJson == arguments.GetProperty("input").GetRawText() ? Allow : $"{{\"behavior\":\"allow\",\"updatedInput\":{asked.InputJson}}}";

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
