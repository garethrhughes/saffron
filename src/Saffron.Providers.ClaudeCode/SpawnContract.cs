using System.Text;
using System.Text.Json;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Providers.ClaudeCode.Tools;

namespace Saffron.Providers.ClaudeCode;

/// <summary>The absolute paths the policy names (feature 0003, section 3.3, O-6; feature 0004, section 5.5). Built per spawn.</summary>
/// <param name="DataDirectory">Saffron's data folder: hidden from commands.</param>
/// <param name="ClaudeHome">The user's own CLI folder (<c>~/.claude</c>): hidden from commands (R-014's login file).</param>
/// <param name="WorkingDirectory">The thread's folder: readable again inside the hidden data folder.</param>
/// <param name="Kind">Which protected set the deny rules name (feature 0004, section 5.1).</param>
/// <param name="WriteProtected">The git dir, the common dir and a tree hooks folder: commands may not write them (<c>denyWrite</c>, section 5.3).</param>
public sealed record PolicyPaths(string DataDirectory, string ClaudeHome, string WorkingDirectory, FolderKind Kind = FolderKind.Scratchpad, IReadOnlyList<string>? WriteProtected = null);

/// <summary>What a turn with tools needs to reach the hub (feature 0003, sections 2.4 and 3.1). The capability is secret: never logged or written.</summary>
public sealed record BridgeLaunch(string ExecutablePath, string Endpoint, string Capability, PolicyPaths Paths);

/// <summary>
/// What the child process is started with, and nothing else (ADR 0006 as amended; feature brief 0001, sections
/// 4.1 and 4.2; feature 0002, section 3.1; feature 0003, section 3). The environment is built from nothing: the
/// variables the adapter sets, and the variables on <see cref="PassThroughNames"/> that the head captured at
/// start-up. A variable is added to that list by name when the CLI is shown to need it; the adapter never falls
/// back to inheriting. The program started is always the pinned target, never a name looked up on PATH.
/// </summary>
public static class SpawnContract
{
    /// <summary>
    /// Raised by any change to the arguments, the environment or the init check. A preflight that passed under
    /// another value counts as not run (feature 0002, section 2.1). 2: slice 2a's file tools and policy. 3: the
    /// placeholder deny rules (infosec F1, V-15). 4: the version-manager files' deny rules (infosec C2 of the
    /// second round). 5: slice 2b's bridge, prompt tool, Bash, ask rules and sandbox keys (feature 0003, section 3). 6:
    /// slice 2c's git environment, the git deny rules, the project policy and <c>denyWrite</c> (feature 0004, section 5.5),
    /// and the isolation canary in the preflight (section 7).
    /// </summary>
    public const int Version = 8;

    public const string ExecutableName = "claude";
    public const string ConfigDirectoryVariable = "CLAUDE_CONFIG_DIR";
    public const string TokenVariable = "CLAUDE_CODE_OAUTH_TOKEN";
    public const string PathVariable = "PATH";
    public const string TempDirectoryVariable = "TMPDIR";
    public const string HomeVariable = "HOME";

    /// <summary>The hub's socket path, for the bridge (section 3.1). Not secret.</summary>
    public const string BridgeEndpointVariable = "SAFFRON_BRIDGE_ENDPOINT";

    /// <summary>The run's capability, for the bridge (section 3.1). Secret until the bridge claims the run.</summary>
    public const string BridgeCapabilityVariable = "SAFFRON_BRIDGE_CAPABILITY";

    /// <summary>The one MCP server the CLI is given (section 3.2).</summary>
    public const string BridgeServerName = "saffron-bridge";

    /// <summary>The bridge's one tool, as the CLI names it: the permission prompt tool (section 3.2).</summary>
    public const string PromptTool = "mcp__saffron-bridge__approve";

    /// <summary>How often the bridge tells the CLI a call is still waiting (section 5.4).</summary>
    public const int ProgressSeconds = 60;

    /// <summary>The largest per-call timeout the server entry takes (V2b-4): the CLI's ceiling for a waiting request.</summary>
    public const int ServerTimeoutMilliseconds = int.MaxValue;

    /// <summary>Set to the same value on every spawn.</summary>
    public static IReadOnlyDictionary<string, string> FixedEnvironment { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // A command the agent runs cannot read the CLI's environment or reach the session bus (S3 part e, S5); on
        // Linux it also makes every command run sandboxed (feature 0003, section 3.1). It forces the permission mode
        // to default (V-2, departure X-1), the mode in which prompts reach the prompt tool: risk R-014.
        ["CLAUDE_CODE_SUBPROCESS_ENV_SCRUB"] = "1",

        // No memory carried between runs (S3 part d).
        ["CLAUDE_CODE_DISABLE_AUTO_MEMORY"] = "1",

        // A second lock on instruction files; the empty settings sources already stop them (S3 part d).
        ["CLAUDE_CODE_DISABLE_CLAUDE_MDS"] = "1",

        // No telemetry (AGENTS.md, Posture; risk R-015). The CLI's documentation (data-usage, env-vars) says the
        // first stops "auto-updates, telemetry, error reporting" and other nonessential traffic; the second opts
        // out of metrics and is what stops the built-in telemetry plugin sending; the third opts out of error
        // reports. The second and third are named as well as the first so that a narrowing of the first in a
        // later CLI does not silently turn them back on.
        ["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1",
        ["DISABLE_TELEMETRY"] = "1",
        ["DISABLE_ERROR_REPORTING"] = "1",

        // Feature 0004, section 5.5 (O-13): no commit and pull-request workflow instructions, which contradict ADR 0012, and
        // no git status snapshot, which would send branch names and commit subjects to the provider unasked (V2c-6).
        ["CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS"] = "1",

        // A fence against the repository, not the agent (a command can unset them): its own config cannot make git run a
        // program through the CLI's git calls or the agent's (V2c-5, V2c-7). Command scope overrides every file.
        ["GIT_CONFIG_COUNT"] = "7",
        ["GIT_CONFIG_KEY_0"] = "core.hooksPath",
        ["GIT_CONFIG_VALUE_0"] = "/dev/null",
        ["GIT_CONFIG_KEY_1"] = "core.fsmonitor",
        ["GIT_CONFIG_VALUE_1"] = "false",
        ["GIT_CONFIG_KEY_2"] = "submodule.recurse",
        ["GIT_CONFIG_VALUE_2"] = "false",
        ["GIT_CONFIG_KEY_3"] = "gc.auto",
        ["GIT_CONFIG_VALUE_3"] = "0",
        ["GIT_CONFIG_KEY_4"] = "maintenance.auto",
        ["GIT_CONFIG_VALUE_4"] = "false",
        ["GIT_CONFIG_KEY_5"] = "protocol.allow",
        ["GIT_CONFIG_VALUE_5"] = "never",
        ["GIT_CONFIG_KEY_6"] = "credential.helper",
        ["GIT_CONFIG_VALUE_6"] = "",

        // Reading commands do not write the index (the git folders are read-only, section 5.3); no credential prompt waits.
        ["GIT_OPTIONAL_LOCKS"] = "0",
        ["GIT_TERMINAL_PROMPT"] = "0",
    };

    /// <summary>
    /// The CLI-side second lock on commits, pushes and pull requests, for every thread (feature 0004, section 6.4). S3's
    /// measured syntax; V2c-10 found them applied to compound commands but not to <c>git -C x push</c>, which the hub's
    /// guard refuses.
    /// </summary>
    public static IReadOnlyList<string> GitDenyRules { get; } = ["Bash(git commit:*)", "Bash(git push:*)", "Bash(gh pr:*)"];

    /// <summary>What an agent may not edit in a worktree or checkout, before a tree hooks folder (feature 0004, section 5.5).</summary>
    private static readonly string[] ProjectDenyRules = ["Edit(./.git)", "Edit(./.git/**)", "Edit(./.mcp.json)", "Edit(./.vscode/**)", "Edit(./.idea/**)"];

    /// <summary>Passed through by name when the app's own environment has them, and nothing else.</summary>
    public static IReadOnlyList<string> PassThroughNames { get; } =
    [
        PathVariable, HomeVariable, "USER", "LOGNAME", "LANG", "LC_ALL", "LC_CTYPE", "TZ", TempDirectoryVariable,
        "SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS",
        "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "NO_PROXY",
        "https_proxy", "http_proxy", "all_proxy", "no_proxy",
    ];

    /// <summary>
    /// The CLI's own login folder under <paramref name="home"/>. The head passes it to Core, which refuses it and anything
    /// under it as a project (feature 0004, section 2.2, <c>TooBroad</c>), so the name stays in the adapter.
    /// </summary>
    public static string LoginDirectory(string home) => Path.Combine(home, ".claude");

    /// <summary>The pass-through variables that are set, read once through <paramref name="read"/>. The head calls this at start-up with the process environment.</summary>
    public static IReadOnlyDictionary<string, string> CapturePassThrough(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        Dictionary<string, string> captured = new(StringComparer.Ordinal);
        foreach (string name in PassThroughNames)
        {
            if (read(name) is { Length: > 0 } value)
            {
                captured[name] = value;
            }
        }

        return captured;
    }

    /// <summary>The whole environment of a turn's process; with <paramref name="bridge"/>, the hub's endpoint and the run's capability too.</summary>
    public static Dictionary<string, string> Environment(IReadOnlyDictionary<string, string> passThrough, string configDirectory, string? token, BridgeLaunch? bridge = null, GitPin? git = null)
    {
        ArgumentNullException.ThrowIfNull(passThrough);
        Dictionary<string, string> environment = new(StringComparer.Ordinal);
        foreach (string name in PassThroughNames)
        {
            if (passThrough.TryGetValue(name, out string? value) && value.Length > 0)
            {
                environment[name] = value;
            }
        }

        foreach ((string name, string value) in FixedEnvironment)
        {
            environment[name] = value;
        }

        environment[ConfigDirectoryVariable] = configDirectory;
        if (token is not null)
        {
            environment[TokenVariable] = token;
        }

        if (bridge is not null)
        {
            environment[BridgeEndpointVariable] = bridge.Endpoint;
            environment[BridgeCapabilityVariable] = bridge.Capability;
        }

        if (git is not null)
        {
            // Review round 3 (contract 7): the agent's git, and the CLI's own, use the thread's repository whatever folder
            // a command runs in; discovery never climbs above the work tree's folder.
            environment["GIT_DIR"] = git.GitDirectory;
            environment["GIT_WORK_TREE"] = git.WorkTree;
            environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(git.WorkTree)) ?? git.WorkTree;
        }

        return environment;
    }

    /// <summary>The six built-in tools a Scratchpad thread may use from slice 2b (feature 0003, section 3.7), in the order they are passed.</summary>
    public static IReadOnlyList<string> Tools { get; } = ["Read", "Grep", "Glob", "Edit", "Write", "Bash"];

    /// <summary>The built-in tools the 2b policy denies by name, which removes them from the model's context (section 3.3).</summary>
    public static IReadOnlyList<string> DeniedTools { get; } = ["WebFetch", "WebSearch", "NotebookEdit", "Agent", "Task", "Skill"];

    /// <summary>The tools a text-only turn's policy denies: slice 2a's list, Bash included (departure X2b-B1).</summary>
    public static IReadOnlyList<string> TextOnlyDeniedTools { get; } = ["Bash", .. DeniedTools];

    /// <summary>The tool names the adapter knows; it and Core (through <c>IProvider.KnownToolNames</c>) log them as they are, any other as <c>other</c> (infosec F6).</summary>
    public static IReadOnlyList<string> KnownTools { get; } = [.. Tools, .. DeniedTools];

    /// <summary>
    /// The policy of a text-only turn, passed inline with <c>--settings</c>: slice 2a's, unchanged (feature 0002,
    /// section 3.1; departure X2b-B1). No tool is offered, so nothing in it is ever reached; it is kept so that the
    /// text-only contract is 2a's exactly. Written once with Utf8JsonWriter; compared byte for byte by the arguments test.
    /// </summary>
    public static string PolicySettings { get; } = WriteTextOnlyPolicy();

    /// <summary>The granted set is the empty set (a text-only turn) or exactly <see cref="Tools"/>, in any order.</summary>
    public static bool IsSupportedToolSet(IReadOnlyCollection<string> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        return tools.Count == 0 || (tools.Count == Tools.Count && tools.Distinct(StringComparer.Ordinal).Count() == Tools.Count && tools.All(Tools.Contains));
    }

    /// <summary>
    /// The argument list of a turn (section 3.2). With tools: the bridge as the only MCP server, its tool as the permission
    /// prompt tool, the six tools and the 2b policy. Without (departure X2b-B1): slice 2a's text-only contract, with
    /// <c>--permission-prompts none</c> and no bridge. Departure X-1: never <c>--permission-mode</c>.
    /// </summary>
    public static List<string> Arguments(string modelAlias, SessionRef session, IReadOnlyCollection<string> tools, BridgeLaunch? bridge = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(tools);
        if (!IsSupportedToolSet(tools))
        {
            throw new NotSupportedException("This adapter runs with no tools or with the six Scratchpad tools in this slice.");
        }

        if (tools.Count > 0 && bridge is null)
        {
            throw new ArgumentException("A turn with tools needs the bridge.", nameof(bridge));
        }

        List<string> arguments =
        [
            "-p", "--verbose",
            "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages",
            "--setting-sources", string.Empty,
            "--strict-mcp-config",
        ];
        if (tools.Count == 0)
        {
            arguments.AddRange(["--disable-slash-commands", "--tools", string.Empty, "--permission-prompts", "none", "--settings", PolicySettings]);
        }
        else
        {
            arguments.AddRange(
            [
                "--mcp-config", McpConfig(bridge!.ExecutablePath),
                "--disable-slash-commands",
                "--tools", string.Join(',', Tools),
                "--permission-prompt-tool", PromptTool,
                "--settings", Policy(bridge.Paths),
            ]);
        }

        arguments.AddRange(["--model", modelAlias]);
        switch (session)
        {
            case NewSession fresh:
                arguments.Add("--session-id");
                arguments.Add(SessionId(fresh));
                break;
            case ResumeSession resumed:
                arguments.Add("--resume");
                arguments.Add(resumed.Handle);
                break;
            default:
                throw new NotSupportedException("Unknown kind of session.");
        }

        return arguments;
    }

    /// <summary>The id the CLI is asked to use for a new session, and reports back on <c>init</c>.</summary>
    public static string SessionId(NewSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.Id.ToString("D");
    }

    /// <summary>
    /// A turn: the pinned target, the turn's tools, the thread's folders and the token; with tools, the bridge. Started
    /// as a session leader that the operating system ends with the app (section 7.1).
    /// </summary>
    /// <param name="dataDirectory">Saffron's data folder: a turn with no repository of its own is pinned to <see cref="NoRepository"/> in it. Required (the adapter refuses a turn without one).</param>
    public static ProcessStart Turn(RuntimePin pin, TurnRequest request, IReadOnlyDictionary<string, string> passThrough, string token, BridgeLaunch? bridge, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(dataDirectory);
        ArgumentNullException.ThrowIfNull(pin);
        ArgumentNullException.ThrowIfNull(request);
        bool bridged = request.GrantedTools.Count > 0;
        return new ProcessStart(
            pin.ResolvedPath, Arguments(request.ModelAlias, request.Session, request.GrantedTools, bridge),
            Environment(passThrough, request.ProviderStateDirectory, token, bridged ? bridge : null, request is { GitDirectory: string gitDirectory, GitWorkTree: string workTree } ? new GitPin(gitDirectory, workTree)
                : NoRepository(dataDirectory, request.WorkingDirectory)),
            request.WorkingDirectory, OwnSession: bridged, KillOnParentExit: bridged);
    }

    /// <summary>The preflight (feature 0002, section 2.5; feature 0003, section 3.6): the turn contract with the six tools and the bridge, fresh folders, and no token variable at all.</summary>
    public static ProcessStart Preflight(RuntimePin pin, NewSession session, string modelAlias, string configDirectory, string workDirectory, IReadOnlyDictionary<string, string> passThrough, BridgeLaunch bridge, GitPin? git = null)
    {
        ArgumentNullException.ThrowIfNull(pin);
        return new ProcessStart(
            pin.ResolvedPath, Arguments(modelAlias, session, Tools, bridge), Environment(passThrough, configDirectory, token: null, bridge, git), workDirectory, OwnSession: true, KillOnParentExit: true);
    }

    /// <summary>The name, in Saffron's data folder, of a git folder that never exists (review round 4).</summary>
    public const string NoRepositoryFolder = "no-git-repository";

    /// <summary>
    /// Review round 4 (contract 8): a turn with no repository of its own (the Scratchpad, My checkout of a folder that is not
    /// one) has its git pointed at a folder in Saffron's data folder that is never made. The agent cannot make it: the
    /// sandbox hides the data folder from commands and file tools are held to the working folder. So a <c>.git</c> an agent
    /// writes in its folder is never read: git says there is no repository.
    /// </summary>
    public static GitPin NoRepository(string dataDirectory, string workingDirectory) => new(Path.Combine(dataDirectory, NoRepositoryFolder), workingDirectory);

    /// <summary>The inline <c>--mcp-config</c> (section 3.2): the bridge, by its absolute path, with the progress interval and the largest timeout.</summary>
    public static string McpConfig(string bridgeExecutable)
    {
        ArgumentException.ThrowIfNullOrEmpty(bridgeExecutable);
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("mcpServers");
            writer.WriteStartObject(BridgeServerName);
            writer.WriteString("type", "stdio");
            writer.WriteString("command", bridgeExecutable);
            writer.WriteStartArray("args");
            writer.WriteStringValue("serve");
            writer.WriteStringValue("--progress-seconds");
            writer.WriteStringValue(ProgressSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteEndArray();
            writer.WriteNumber("timeout", ServerTimeoutMilliseconds);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// The 2b policy (section 3.3): every granted tool asks (so every call reaches the prompt tool first, O-1 b), the
    /// other tools and the bridge's own tool denied, 2a's placeholder rules, reads and writes outside the working folder
    /// blocked, the sandbox on and required, with no unsandboxed commands, no auto-allow, the data folder and
    /// <c>~/.claude</c> hidden from reads and the thread's folder readable again (O-6), hooks off.
    /// </summary>
    public static string Policy(PolicyPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("permissions");
            writer.WriteStartArray("ask");
            foreach (string tool in Tools)
            {
                writer.WriteStringValue(tool);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("deny");
            foreach (string tool in DeniedTools)
            {
                writer.WriteStringValue(tool);
            }

            writer.WriteStringValue(PromptTool);
            foreach (string rule in GitDenyRules)
            {
                writer.WriteStringValue(rule);
            }

            if (paths.Kind == FolderKind.Scratchpad)
            {
                WritePlaceholderRules(writer);
            }
            else
            {
                WriteProjectRules(writer, paths);
            }

            writer.WriteEndArray();
            writer.WriteBoolean("blockReadsOutsideWorkingDirectories", true);
            writer.WriteBoolean("blockWritesOutsideWorkingDirectories", true);
            writer.WriteEndObject();
            writer.WriteStartObject("sandbox");
            writer.WriteBoolean("enabled", true);
            writer.WriteBoolean("failIfUnavailable", true);
            writer.WriteBoolean("allowUnsandboxedCommands", false);
            writer.WriteBoolean("autoAllowBashIfSandboxed", false);
            writer.WriteStartObject("filesystem");
            writer.WriteStartArray("denyRead");
            writer.WriteStringValue(paths.DataDirectory);
            writer.WriteStringValue(paths.ClaudeHome);
            writer.WriteEndArray();
            writer.WriteStartArray("allowRead");
            writer.WriteStringValue(paths.WorkingDirectory);
            writer.WriteEndArray();

            // Section 5.3 (O-1 a): commands get read-only git. Absent when there is nothing to protect: the CLI ignores an
            // entry for a path that does not exist, and the before-spawn check makes sure each one does.
            if (paths.WriteProtected is { Count: > 0 } writeProtected)
            {
                writer.WriteStartArray("denyWrite");
                foreach (string folder in writeProtected)
                {
                    writer.WriteStringValue(folder);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteBoolean("disableAllHooks", true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The one line written to standard input: the user's message.</summary>
    public static string UserLine(string text)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "user");
            writer.WriteStartObject("message");
            writer.WriteString("role", "user");
            writer.WriteStartArray("content");
            writer.WriteStartObject();
            writer.WriteString("type", "text");
            writer.WriteString("text", text);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The interrupt request S3 measured. It is what the SDKs send, and is not documented.</summary>
    public static string InterruptLine(string requestId)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "control_request");
            writer.WriteString("request_id", requestId);
            writer.WriteStartObject("request");
            writer.WriteString("subtype", "interrupt");
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Every write to a placeholder the CLI keeps in the working folder denied (infosec F1, C2; V-15).</summary>
    private static void WritePlaceholderRules(Utf8JsonWriter writer)
    {
        foreach (string file in FolderPlaceholders.Files.Concat(FolderPlaceholders.AbsentFiles))
        {
            writer.WriteStringValue("Edit(./" + file + ")");
        }

        foreach (string folder in FolderPlaceholders.KeptFolders)
        {
            writer.WriteStringValue("Edit(./" + folder + "/**)");
        }
    }

    /// <summary>
    /// A worktree's or checkout's deny rules (section 5.5): the git folder, the user's Claude Code and editor configuration,
    /// a hooks folder inside the tree (section 5.4), and the CLI's own folders. The project's other files are its own (D-18).
    /// </summary>
    private static void WriteProjectRules(Utf8JsonWriter writer, PolicyPaths paths)
    {
        foreach (string rule in ProjectDenyRules)
        {
            writer.WriteStringValue(rule);
        }

        foreach (string hooks in new FolderPolicy(paths.WorkingDirectory, paths.Kind, paths.WriteProtected ?? []).HooksFolders())
        {
            writer.WriteStringValue("Edit(./" + hooks + "/**)");
        }

        foreach (string folder in FolderPlaceholders.KeptFolders)
        {
            writer.WriteStringValue("Edit(./" + folder + "/**)");
        }
    }

    private static string WriteTextOnlyPolicy()
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("permissions");
            writer.WriteStartArray("allow");
            writer.WriteStringValue("Edit(*)");
            writer.WriteStringValue("Write(*)");
            writer.WriteEndArray();
            writer.WriteStartArray("deny");
            foreach (string tool in TextOnlyDeniedTools)
            {
                writer.WriteStringValue(tool);
            }

            WritePlaceholderRules(writer);
            writer.WriteEndArray();
            writer.WriteBoolean("blockReadsOutsideWorkingDirectories", true);
            writer.WriteBoolean("blockWritesOutsideWorkingDirectories", true);
            writer.WriteEndObject();
            writer.WriteBoolean("disableAllHooks", true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}

/// <summary>A turn's git, pinned (review rounds 3 and 4): its git folder and its work tree's root, both absolute.</summary>
public sealed record GitPin(string GitDirectory, string WorkTree);
