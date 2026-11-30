using System.Text.Json.Serialization;

namespace Saffron.Bridge.Protocol.Mcp;

/// <summary>The server's name and version, as an MCP result's <c>_meta</c> and <c>initialize</c> carry it.</summary>
public sealed record ServerInfo([property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("version")] string Version);

/// <summary>The <c>_meta</c> of a result (Y-2: the recorded server put its info here on every result).</summary>
public sealed record ResultMeta([property: JsonPropertyName("io.modelcontextprotocol/serverInfo")] ServerInfo ServerInfo);

/// <summary>An empty object: the server offers tools and nothing about them changes.</summary>
public sealed record ToolsCapability;

public sealed record ServerCapabilities([property: JsonPropertyName("tools")] ToolsCapability Tools);

/// <summary>The answer to <c>server/discover</c> (feature 0003, section 2.3, departure Y-2).</summary>
public sealed record DiscoverResult(
    [property: JsonPropertyName("supportedVersions")] IReadOnlyList<string> SupportedVersions,
    [property: JsonPropertyName("capabilities")] ServerCapabilities Capabilities,
    [property: JsonPropertyName("resultType")] string ResultType,
    [property: JsonPropertyName("_meta")] ResultMeta Meta);

/// <summary>The answer to <c>initialize</c>, kept for a runtime that still sends it (Y-2).</summary>
public sealed record InitializeResult(
    [property: JsonPropertyName("protocolVersion")] string ProtocolVersion,
    [property: JsonPropertyName("capabilities")] ServerCapabilities Capabilities,
    [property: JsonPropertyName("serverInfo")] ServerInfo ServerInfo);

public sealed record SchemaProperty([property: JsonPropertyName("type")] string Type);

public sealed record InputSchema(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("properties")] IReadOnlyDictionary<string, SchemaProperty> Properties,
    [property: JsonPropertyName("required")] IReadOnlyList<string> Required);

public sealed record ToolDefinition(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("inputSchema")] InputSchema InputSchema);

public sealed record ToolsListResult(
    [property: JsonPropertyName("tools")] IReadOnlyList<ToolDefinition> Tools,
    [property: JsonPropertyName("resultType")] string ResultType,
    [property: JsonPropertyName("_meta")] ResultMeta Meta);

public sealed record TextContent([property: JsonPropertyName("type")] string Type, [property: JsonPropertyName("text")] string Text);

public sealed record CallToolResult(
    [property: JsonPropertyName("content")] IReadOnlyList<TextContent> Content,
    [property: JsonPropertyName("resultType")] string ResultType,
    [property: JsonPropertyName("_meta")] ResultMeta Meta);

/// <summary>The results the bridge sends (section 2.3). The bridge builds every answer here, so their shapes are tested in one place.</summary>
public static class McpResults
{
    /// <summary>The protocol version the recorded runtime spoke (V2b-1).</summary>
    public const string ProtocolVersion = "2026-07-28";

    /// <summary>
    /// The versions an <c>initialize</c> may name and get back as asked (section 2.3): the recorded one and the two MCP
    /// revisions before it. Anything else is answered with <see cref="ProtocolVersion"/>.
    /// </summary>
    public static readonly IReadOnlyList<string> SupportedVersions = [ProtocolVersion, "2025-11-25", "2025-06-18"];

    /// <summary>The one tool the bridge offers in slice 2b: the permission tool.</summary>
    public const string ApproveTool = "approve";

    private const string Complete = "complete";
    private const string TextType = "text";
    private const string ObjectType = "object";
    private const string StringType = "string";

    /// <summary>What the permission tool is told it receives: the runtime's own shape (S3, V2b-1).</summary>
    private static readonly InputSchema ApproveInput = new(
        ObjectType,
        new Dictionary<string, SchemaProperty>(StringComparer.Ordinal)
        {
            ["tool_name"] = new(StringType),
            ["input"] = new(ObjectType),
            ["tool_use_id"] = new(StringType),
        },
        ["tool_name", "input"]);

    private static readonly ServerCapabilities Tools = new(new ToolsCapability());

    public static DiscoverResult Discover(ServerInfo server) => new([ProtocolVersion], Tools, Complete, new ResultMeta(server));

    public static InitializeResult Initialize(ServerInfo server) => new(ProtocolVersion, Tools, server);

    /// <summary>The <c>initialize</c> answer: the client's <paramref name="requested"/> version when it is supported, else the newest.</summary>
    public static InitializeResult Initialize(ServerInfo server, string? requested) =>
        new(requested is not null && SupportedVersions.Contains(requested, StringComparer.Ordinal) ? requested : ProtocolVersion, Tools, server);

    public static ToolsListResult ToolsList(ServerInfo server) =>
        new([new ToolDefinition(ApproveTool, "Asks Saffron whether a tool call may run.", ApproveInput)], Complete, new ResultMeta(server));

    /// <summary>A tool result whose one text block is <paramref name="text"/>, the hub's answer as given.</summary>
    public static CallToolResult CallText(ServerInfo server, string text) => new([new TextContent(TextType, text)], Complete, new ResultMeta(server));
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(DiscoverResult))]
[JsonSerializable(typeof(InitializeResult))]
[JsonSerializable(typeof(ToolsListResult))]
[JsonSerializable(typeof(CallToolResult))]
public sealed partial class McpJsonContext : JsonSerializerContext;
