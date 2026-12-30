using System.Text.Json;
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

public sealed record SchemaProperty(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("description"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null);

public sealed record InputSchema(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("properties")] IReadOnlyDictionary<string, SchemaProperty> Properties,
    [property: JsonPropertyName("required")] IReadOnlyList<string> Required);

/// <param name="InputSchema">As it is written: a connection's tool has its server's own (feature 0039), so no shape of Saffron's could hold it.</param>
public sealed record ToolDefinition(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("inputSchema")] JsonElement InputSchema);

public sealed record ToolsListResult(
    [property: JsonPropertyName("tools")] IReadOnlyList<ToolDefinition> Tools,
    [property: JsonPropertyName("resultType")] string ResultType,
    [property: JsonPropertyName("_meta")] ResultMeta Meta);

public sealed record TextContent([property: JsonPropertyName("type")] string Type, [property: JsonPropertyName("text")] string Text);

public sealed record CallToolResult(
    [property: JsonPropertyName("content")] IReadOnlyList<TextContent> Content,
    [property: JsonPropertyName("resultType")] string ResultType,
    [property: JsonPropertyName("_meta")] ResultMeta Meta,
    [property: JsonPropertyName("isError"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsError = false);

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

    /// <summary>The permission tool (slice 2b): the runtime asks it before a file tool runs.</summary>
    public const string ApproveTool = "approve";

    /// <summary>
    /// Saffron's command tool (slice 2e, proposal 0002, section 2; ADR 0038): every agent command runs in Saffron's own
    /// sandbox through it. Bash's shape, without <c>run_in_background</c> or <c>dangerouslyDisableSandbox</c>.
    /// </summary>
    public const string RunTool = "run";

    /// <summary>
    /// What the model is told about <see cref="RunTool"/>: what the sandbox allows (S10's <c>run_server.py</c> wording, with
    /// which Haiku and Sonnet were as fluent as with Bash). The limits are the command runner's (feature 0006, section 3.4).
    /// </summary>
    /// <remarks>As an agent with no file tool that writes is told it; <see cref="RunDescriptionFor"/> gives each its own.</remarks>
    public const string RunDescription = RunUntilFiles + RunAfterFiles;

    /// <summary>For an agent that has a file tool that writes (feature 0055, AC-3); another is told nothing of it.</summary>
    private const string ChangeFilesWithTools =
        " Make and change files with your file tools, never with a command: no here-document, `sed -i` or script that writes them.";

    private const string RunUntilFiles =
        "Runs a shell command (bash) on the user's machine and returns its output.\n\n"
        + "The command runs in a sandbox:\n"
        + "- The working folder is the project folder, and it is the only place you can write, apart from /tmp.\n"
        + "- /tmp is kept from one call to the next and shared by this thread's agents. A log there may be another agent's, or old, so by itself it proves nothing. "
        + "A run with the network and a check don't see it: theirs is empty. Restarting Saffron empties it. "
        + "Programs a call started end with it, so a lock or pid file left in /tmp is old.\n"
        + "- There is no network unless you pass network: true, with the reason in description; the user approves each such run, and may run it without the network.\n"
        + "- The rest of the home folder is not visible.\n"
        + "- The repository's .git folder can be read but not written: git status, log and diff work; commit, add and checkout do not.\n"
        + "- Empty placeholder files and folders that appear in the working folder as a turn starts (such as an empty .env, package.json or node_modules) "
        + "belong to the agent runtime, not to the project: don't treat them as project files or report them. git status leaves them out, and in a project Saffron removes them after the turn.\n"
        + "- The working directory carries over from one call to the next (a `cd` stays in effect). Environment variables, shell functions and background processes do not.\n"
        + "- Every process the command started is ended when the call returns.\n"
        + "- Standard input is empty: a command that waits for input gets end of file.\n\n"
        + "Use it to run tests, builds, git, scripts and other programs. To read or search files, prefer the Read, Grep and Glob tools.";

    private const string RunAfterFiles =
        "\n\nQuote paths that contain spaces. Chain dependent commands with `&&`. Output over 30000 characters is cut in the middle. "
        + "The default timeout is 120000 ms (2 minutes); the most is 600000 ms (10 minutes).";

    /// <summary>What the model is told about <see cref="RunTool"/>, by whether its agent has a file tool that writes.</summary>
    public static string RunDescriptionFor(bool changesFiles) => changesFiles ? RunUntilFiles + ChangeFilesWithTools + RunAfterFiles : RunDescription;

    /// <summary>
    /// Whether Saffron would load one of its own files (feature 0038, ADR 0082 point 4): read-only. Which paths it takes is Core's
    /// to say, and its one refusal names them.
    /// </summary>
    public const string CheckTool = "check_saffron_file";

    /// <summary>What the model is told about <see cref="CheckTool"/>: short, since it is sent with every turn of a thread that has the tool.</summary>
    public const string CheckDescription =
        "Says whether Saffron would load one of its own files in the working folder, or the problem: the line and the reason. "
        + "Changes nothing, runs nothing and accepts nothing. Use it after writing or changing such a file.";

    private const string Complete = "complete";
    private const string TextType = "text";
    private const string ObjectType = "object";
    private const string StringType = "string";

    /// <summary>What the permission tool is told it receives: the runtime's own shape (S3, V2b-1).</summary>
    private static readonly JsonElement ApproveInput = Written(new(
        ObjectType,
        new Dictionary<string, SchemaProperty>(StringComparer.Ordinal)
        {
            ["tool_name"] = new(StringType),
            ["input"] = new(ObjectType),
            ["tool_use_id"] = new(StringType),
        },
        ["tool_name", "input"]));

    /// <summary>What <see cref="RunTool"/> takes: Bash's own fields, less the two the sandbox does not have, and Saffron's <c>network</c> (feature 0024).</summary>
    private static readonly JsonElement RunInput = Written(new(
        ObjectType,
        new Dictionary<string, SchemaProperty>(StringComparer.Ordinal)
        {
            ["command"] = new(StringType, "The command to run"),
            ["description"] = new(StringType, "What the command does, in 5 to 10 words"),
            ["timeout"] = new("number", "Timeout in milliseconds (up to 600000)"),

            // Feature 0024, AC-1: optional; the user approves each such run, and description says why.
            ["network"] = new("boolean", "Ask the user to run this one command with the network (for example, to install packages)"),
        },
        ["command"]));

    /// <summary>What <see cref="CheckTool"/> takes (feature 0038, AC-7).</summary>
    private static readonly JsonElement CheckInput = Written(new(
        ObjectType,
        new Dictionary<string, SchemaProperty>(StringComparer.Ordinal)
        {
            ["path"] = new(
                StringType, "Relative to the working folder: .saffron/agents/<name>.md, .saffron/workflows/<name>.yml, .saffron/skills/<name>/SKILL.md or .saffron/commands.yml"),
        },
        ["path"]));

    private static readonly ToolDefinition[] Own = OwnFor(changesFiles: false);

    private static readonly ToolDefinition[] OwnWhereFilesChange = OwnFor(changesFiles: true);

    private static readonly ServerCapabilities Tools = new(new ToolsCapability());

    public static DiscoverResult Discover(ServerInfo server) => new([ProtocolVersion], Tools, Complete, new ResultMeta(server));

    public static InitializeResult Initialize(ServerInfo server) => new(ProtocolVersion, Tools, server);

    /// <summary>The <c>initialize</c> answer: the client's <paramref name="requested"/> version when it is supported, else the newest.</summary>
    public static InitializeResult Initialize(ServerInfo server, string? requested) =>
        new(requested is not null && SupportedVersions.Contains(requested, StringComparer.Ordinal) ? requested : ProtocolVersion, Tools, server);

    /// <summary>The bridge's three tools: the permission tool, the command tool (slice 2e) and the file check (feature 0038). The runtime's policy decides which the model sees.</summary>
    public static ToolsListResult ToolsList(ServerInfo server) => ToolsList(server, []);

    /// <summary>The same, and after them the run's connection tools (feature 0039). With <paramref name="changesFiles"/>, the command tool sends the agent to its file tools. One that has the name of a tool of the bridge's own is left out.</summary>
    public static ToolsListResult ToolsList(ServerInfo server, IReadOnlyList<ToolDefinition> offered, bool changesFiles = false)
    {
        ArgumentNullException.ThrowIfNull(offered);
        return new([.. changesFiles ? OwnWhereFilesChange : Own, .. offered.Where(tool => !IsTool(tool.Name))], Complete, new ResultMeta(server));
    }

    /// <summary>The names of the bridge's own tools.</summary>
    public static bool IsTool(string name) => name is ApproveTool or RunTool or CheckTool;

    /// <summary>A tool result whose one text block is <paramref name="text"/>, the hub's answer as given; <paramref name="isError"/> marks a failed call.</summary>
    public static CallToolResult CallText(ServerInfo server, string text, bool isError = false) => new([new TextContent(TextType, text)], Complete, new ResultMeta(server), isError);

    private static ToolDefinition[] OwnFor(bool changesFiles) =>
    [
        new(ApproveTool, "Asks Saffron whether a tool call may run.", ApproveInput), new(RunTool, RunDescriptionFor(changesFiles), RunInput), new(CheckTool, CheckDescription, CheckInput),
    ];

    private static JsonElement Written(InputSchema schema) => JsonSerializer.SerializeToElement(schema, McpJsonContext.Default.InputSchema);
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(InputSchema))]
[JsonSerializable(typeof(DiscoverResult))]
[JsonSerializable(typeof(InitializeResult))]
[JsonSerializable(typeof(ToolsListResult))]
[JsonSerializable(typeof(CallToolResult))]
public sealed partial class McpJsonContext : JsonSerializerContext;
