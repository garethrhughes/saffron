using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Bridge.Protocol.Mcp;

namespace Saffron.Bridge.Protocol;

/// <summary>
/// One message between <c>saffron-bridge</c> and the in-app hub (feature 0003, section 2.4). A closed set of seven;
/// anything else on the wire is a protocol error.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(HelloFrame), "hello")]
[JsonDerivedType(typeof(WelcomeFrame), "welcome")]
[JsonDerivedType(typeof(ToolsFrame), "tools")]
[JsonDerivedType(typeof(CallFrame), "call")]
[JsonDerivedType(typeof(CancelFrame), "cancel")]
[JsonDerivedType(typeof(AnswerFrame), "answer")]
public abstract record Frame;

/// <summary>The bridge's first frame: the protocol version and the run's capability, base64url (section 2.4, checks 2 to 4).</summary>
/// <param name="Capability">Secret until the run is claimed. Never printed: <see cref="ToString"/> leaves it out.</param>
public sealed record HelloFrame([property: JsonPropertyName("v")] int V, [property: JsonPropertyName("capability")] string Capability) : Frame
{
    protected override bool PrintMembers(StringBuilder builder)
    {
        builder.Append("V = ").Append(V).Append(", Capability = (hidden)");
        return true;
    }
}

/// <summary>The hub's answer to a hello that passed every check: the run is claimed.</summary>
public sealed record WelcomeFrame([property: JsonPropertyName("v")] int V) : Frame;

/// <summary>
/// The tools of the user's connections this run offers (version 3, feature 0039, AC-3), sent once, right after the welcome and also when
/// there are none: the bridge has its whole list before the runtime first asks for it, and never says that it changed. Their
/// descriptions and schemas are a connection's server's text: to the runtime as tool definitions, and nowhere else.
/// </summary>
public sealed record ToolsFrame([property: JsonPropertyName("tools")] IReadOnlyList<ToolDefinition> Tools) : Frame
{
    /// <summary>The run's agent has a file tool that writes, so the bridge's own command tool sends it there to change files (feature 0055, AC-3).</summary>
    [JsonPropertyName("changes_files"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChangesFiles { get; init; }

    protected override bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Tools = ").Append(Tools.Count);
        return true;
    }
}

/// <summary>
/// A <c>tools/call</c> the bridge forwards. <paramref name="Id"/> is the bridge's own number for it; <paramref name="Arguments"/>
/// is the call's arguments as the runtime sent them; <paramref name="Tool"/> which tool was called (version
/// 2, feature 0006: one of the bridge's own, or of the run's <see cref="ToolsFrame"/>); <paramref name="Meta"/> the request's <c>_meta</c> as sent, without its
/// progress token, for the adapter to read its runtime's own keys from (the bridge knows MCP, not the runtime).
/// </summary>
public sealed record CallFrame(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("arguments")] JsonElement Arguments,
    [property: JsonPropertyName("tool")] string Tool,
    [property: JsonPropertyName("meta"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Meta = null) : Frame;

/// <summary>The runtime cancelled call <paramref name="Id"/> (<c>notifications/cancelled</c>).</summary>
public sealed record CancelFrame([property: JsonPropertyName("id")] long Id) : Frame;

/// <summary>
/// The hub's answer to call <paramref name="Id"/>: the tool result's text, or a short error code. Exactly one is set.
/// <paramref name="IsError"/>: the text is a failed tool result (MCP's <c>isError</c>), such as a command that exited non-zero.
/// </summary>
public sealed record AnswerFrame(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("text"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text,
    [property: JsonPropertyName("error"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error,
    [property: JsonPropertyName("is_error"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsError = false) : Frame;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(Frame))]
public sealed partial class FrameJsonContext : JsonSerializerContext;
