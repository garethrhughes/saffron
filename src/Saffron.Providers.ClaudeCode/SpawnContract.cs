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
/// <param name="WriteProtected">The git dir, the common dir and a tree hooks folder: file tools may not write them (section 5.3). From slice 2e commands are kept off them by Saffron's sandbox, not by <c>denyWrite</c>.</param>
/// <param name="ReadOnly">The thread's skills folder (feature 0007, V3a-3): readable, and every edit in it denied.</param>
public sealed record PolicyPaths(string DataDirectory, string ClaudeHome, string WorkingDirectory, FolderKind Kind = FolderKind.Scratchpad, IReadOnlyList<string>? WriteProtected = null, IReadOnlyList<string>? ReadOnly = null);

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
    /// and the isolation canary in the preflight (section 7). 7 and 8: review rounds 3 and 4 of slice 2c (the git pin). 9:
    /// slice 2e (feature 0006, section 3.6; proposal 0002, section 6): Bash removed, the bridge's <c>run</c> allowed, the
    /// <c>sandbox</c> keys and the three Bash deny rules gone, <c>init</c> no longer checks <c>sandbox_enabled</c>.
    /// 10: slice 3a (feature 0007, section 4): any subset of the tools, those not granted denied by name; the agent's
    /// instructions with <c>--append-system-prompt-file</c>; its skills with <c>--add-dir</c>, every edit in them denied.
    /// 11: slice 3b (feature 0008, section 4): with a schema, <c>--json-schema</c> on every turn, the CLI's own
    /// <see cref="StructuredOutputTool"/> allowed by name and expected in <c>init</c>.
    /// 12: issue #38 (ADR 0078): <c>init</c> may list only the CLI's own plugins, and the isolation canary plants two.
    /// 13: feature 0038 (ADR 0082): the bridge's <see cref="CheckTool"/>, allowed by name for a turn granted it and denied by name
    /// for any other.
    /// 14: feature 0039 (ADR 0083): a turn may be offered tools of the user's connections, listed by the bridge beside its own and
    /// allowed by name (<see cref="CliNamesOf"/>), never in <c>--tools</c>; <c>init</c> must hold all of Saffron's own tools and nothing that was
    /// not offered, and a connection's tool it lacks is dropped from the turn. An agent with no tools of its own is bridged for them. The
    /// preflight offers none: it proves what holds for every turn, and a connection's tool a CLI does not take stops no turn.
    /// </summary>
    public const int Version = 14;

    /// <summary>
    /// The tool the CLI adds of its own when given <c>--json-schema</c>, also under <c>--tools ""</c> (V3b-1). The model
    /// returns the object as its input. Allowed by name, so it never reaches the prompt tool; never a tool call to Core.
    /// </summary>
    public const string StructuredOutputTool = "StructuredOutput";

    public const string ExecutableName = "claude";

    /// <summary>The flag that keeps a print-mode session off the disk (feature 0029): it cannot be resumed, and no transcript is written.</summary>
    public const string NoSessionPersistence = "--no-session-persistence";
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

    /// <summary>The bridge's permission tool, as the CLI names it: the permission prompt tool (section 3.2).</summary>
    public const string PromptTool = "mcp__saffron-bridge__approve";

    /// <summary>
    /// The bridge's command tool, as the CLI names it (slice 2e, feature 0006, section 3.6): every command runs in Saffron's
    /// sandbox through it. The policy allows it, so the CLI asks no permission tool for it: the hub decides inside the call.
    /// </summary>
    public const string RunTool = "mcp__saffron-bridge__run";

    /// <summary>Core's name for the command tool (<c>ScratchpadPolicy.CommandTool</c>), which the adapter maps <see cref="RunTool"/> to and from.</summary>
    public const string CoreCommandTool = "Bash";

    /// <summary>
    /// The bridge's check of one of Saffron's own files, as the CLI names it (feature 0038). As <see cref="RunTool"/>, the policy
    /// allows it and the hub decides inside the call.
    /// </summary>
    public const string CheckTool = "mcp__saffron-bridge__check_saffron_file";

    /// <summary>Core's name for the check (<c>ScratchpadPolicy.CheckTool</c>), which the adapter maps <see cref="CheckTool"/> to and from.</summary>
    public const string CoreCheckTool = ScratchpadPolicy.CheckTool;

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

    /// <summary>
    /// The CLI's login folders the head denies to commands and refuses as projects: under <paramref name="home"/> and, when the
    /// app was started with another <c>HOME</c>, under the account's own home folder from the password file (infosec F-7).
    /// </summary>
    public static IReadOnlyList<string> LoginDirectories(string home, string? accountHome) =>
        accountHome is null || string.Equals(Path.TrimEndingDirectorySeparator(accountHome), Path.TrimEndingDirectorySeparator(home), StringComparison.Ordinal)
            ? [LoginDirectory(home)]
            : [LoginDirectory(home), LoginDirectory(accountHome)];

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

    /// <summary>
    /// The tools Core may grant a thread: the five file tools and the command tool (<c>ScratchpadPolicy.Tools</c>), which the CLI
    /// reaches as <see cref="RunTool"/>, and the file check, as <see cref="CheckTool"/>. A turn given any other is refused.
    /// </summary>
    public static IReadOnlyList<string> GrantedTools { get; } = ["Read", "Grep", "Glob", "Edit", "Write", CoreCommandTool, CoreCheckTool];

    /// <summary>The CLI's built-in tools from slice 2e, in the order <c>--tools</c> passes them: the five file tools. Bash is not one (feature 0006, section 3.6).</summary>
    public static IReadOnlyList<string> Tools { get; } = ["Read", "Grep", "Glob", "Edit", "Write"];

    /// <summary>What the CLI's <c>init</c> must list with tools, and what its calls are checked against: the file tools and the bridge's <see cref="RunTool"/> and <see cref="CheckTool"/>.</summary>
    public static IReadOnlyList<string> CliTools { get; } = [.. Tools, RunTool, CheckTool];

    /// <summary>The bridge's tools a turn may be granted, in the order the CLI lists them: the hub decides each inside its call.</summary>
    private static readonly string[] BridgeTools = [RunTool, CheckTool];

    /// <summary>The built-in tools the 2b policy denies by name, which removes them from the model's context (section 3.3).</summary>
    public static IReadOnlyList<string> DeniedTools { get; } = ["WebFetch", "WebSearch", "NotebookEdit", "Agent", "Task", "Skill"];

    /// <summary>The tools a text-only turn's policy denies: slice 2a's list, Bash included (departure X2b-B1).</summary>
    public static IReadOnlyList<string> TextOnlyDeniedTools { get; } = ["Bash", .. DeniedTools];

    /// <summary>The tool names the adapter knows; it and Core (through <c>IProvider.KnownToolNames</c>) log them as they are, any other as <c>other</c> (infosec F6).</summary>
    public static IReadOnlyList<string> KnownTools { get; } = [.. GrantedTools, RunTool, CheckTool, CliBash, CliCheck, .. DeniedTools];

    /// <summary>
    /// What the CLI's own Bash is called on Core's side, should it ever be used: a name Core never grants, so the call is
    /// not granted and a success is a breach (feature 0006, section 3.6). The policy denies Bash and <c>--tools</c> leaves it out.
    /// </summary>
    public const string CliBash = "Bash (CLI)";

    /// <summary>As <see cref="CliBash"/>, for a tool of the CLI's own that has the name Core gives the check of Saffron's files.</summary>
    public const string CliCheck = "Check (CLI)";

    /// <summary>What the CLI puts before the name of a tool of the bridge's (V6: 21 characters, of the 128 a whole name may have).</summary>
    public const string BridgeToolPrefix = "mcp__" + BridgeServerName + "__";

    /// <summary>
    /// The CLI's names for the connection tools a turn offers (feature 0039), in their order. A name that is a tool's of the bridge's own,
    /// or holds anything an allow rule could read as more than a name, has none: its tool is then not allowed, and an <c>init</c> that lists it fails.
    /// </summary>
    public static IReadOnlyList<string> CliNamesOf(IReadOnlyList<OfferedTool> connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        return
        [
            .. connections.Select(tool => tool.Name).Where(name => name.Length > 0 && name.All(static character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-'))
                .Select(name => BridgeToolPrefix + name).Where(name => name is not (PromptTool or RunTool or CheckTool)),
        ];
    }

    /// <summary>The name Core knows a CLI tool by: <see cref="RunTool"/> is Core's command tool, <see cref="CheckTool"/> its file check, the CLI's own Bash is <see cref="CliBash"/>; every other name is the CLI's own.</summary>
    public static string CoreName(string cliName) => cliName switch
    {
        RunTool => CoreCommandTool,
        CheckTool => CoreCheckTool,
        CoreCommandTool => CliBash,
        CoreCheckTool => CliCheck,
        _ => cliName,
    };

    /// <summary>
    /// The policy of a text-only turn, passed inline with <c>--settings</c>: slice 2a's, unchanged (feature 0002,
    /// section 3.1; departure X2b-B1). No tool is offered, so nothing in it is ever reached; it is kept so that the
    /// text-only contract is 2a's exactly. Written once with Utf8JsonWriter; compared byte for byte by the arguments test.
    /// </summary>
    public static string PolicySettings { get; } = WriteTextOnlyPolicy(structuredOutput: false);

    /// <summary>The text-only policy of a turn with a schema: <see cref="PolicySettings"/> with <see cref="StructuredOutputTool"/> allowed by name.</summary>
    public static string StructuredPolicySettings { get; } = WriteTextOnlyPolicy(structuredOutput: true);

    /// <summary>The granted set is any subset of <see cref="GrantedTools"/>, each once, in any order (contract 10: an agent's <c>tools:</c>).</summary>
    public static bool IsSupportedToolSet(IReadOnlyCollection<string> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        return tools.Distinct(StringComparer.Ordinal).Count() == tools.Count && tools.All(GrantedTools.Contains);
    }

    /// <summary>The granted file tools, in <see cref="Tools"/>'s order: what <c>--tools</c> passes.</summary>
    public static IReadOnlyList<string> FileToolsFor(IReadOnlyCollection<string> granted)
    {
        ArgumentNullException.ThrowIfNull(granted);
        return [.. Tools.Where(granted.Contains)];
    }

    /// <summary>
    /// What the CLI's <c>init</c> must list for Core's granted set: none for a text-only turn, else the granted file tools
    /// and, each when it is granted, the bridge's <see cref="RunTool"/> and <see cref="CheckTool"/>. A tool the policy denies by name is not
    /// listed (checked on 2.1.337, feature 0007, section 9).
    /// </summary>
    /// <param name="structuredOutput">The turn has a schema: the CLI's <see cref="StructuredOutputTool"/> is listed too (V3b-1).</param>
    public static IReadOnlyList<string> CliToolsFor(IReadOnlyCollection<string> granted, bool structuredOutput = false)
    {
        ArgumentNullException.ThrowIfNull(granted);
        IReadOnlyList<string> tools = granted.Count == 0 ? [] : [.. FileToolsFor(granted), .. BridgeTools.Where(tool => granted.Contains(CoreName(tool)))];
        return structuredOutput ? [.. tools, StructuredOutputTool] : tools;
    }

    /// <summary>
    /// The argument list of a turn (section 3.2). With tools: the bridge as the only MCP server, its <c>approve</c> as the
    /// permission prompt tool, the five file tools and the policy (from slice 2e the command tool is the bridge's <c>run</c>,
    /// so no Bash). Without (departure X2b-B1): slice 2a's text-only contract, with <c>--permission-prompts none</c> and no
    /// bridge. Departure X-1: never <c>--permission-mode</c>.
    /// </summary>
    /// <param name="instructionsFile">The agent's instructions, added to the CLI's own system prompt (V3a-1); null for none.</param>
    /// <param name="skillsDirectory">The agent's skills, readable through <c>--add-dir</c> (V3a-3); null for none.</param>
    /// <param name="outputSchema">The JSON Schema the reply returns, with <c>--json-schema</c> on every turn, a resumed one too (V3b-1); null for none.</param>
    /// <param name="persistSession">
    /// False for a call whose session is never resumed (feature 0029: a thread's title): <c>--no-session-persistence</c>, so the CLI
    /// writes no transcript. The turn contract (<see cref="Version"/>) is unchanged: a turn always keeps its session.
    /// </param>
    /// <param name="systemPrompt">
    /// Feature 0046 (the checker's call): Saffron's own words in place of the CLI's system prompt, which is written for an agent at work. In
    /// the argument itself, so only fixed words of Saffron's; null, as for every turn and title call, keeps the CLI's. No turn uses it, so
    /// the turn contract is unchanged.
    /// </param>
    /// <param name="connections">The CLI's names for the connection tools offered (feature 0039): allowed in the policy and in no other argument, <c>--tools</c> being for the CLI's own. With one, the turn has the bridge whatever <paramref name="tools"/> is.</param>
    public static List<string> Arguments(
        string modelAlias, SessionRef session, IReadOnlyCollection<string> tools, BridgeLaunch? bridge = null, string? instructionsFile = null, string? skillsDirectory = null,
        string? outputSchema = null, bool persistSession = true, IReadOnlyList<string>? connections = null, string? systemPrompt = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(tools);
        bool bridged = tools.Count > 0 || connections is { Count: > 0 };
        if (!IsSupportedToolSet(tools))
        {
            throw new NotSupportedException("This adapter runs with a subset of the five file tools, the command tool and the file check.");
        }

        if (bridged && bridge is null)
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
        if (!bridged)
        {
            arguments.AddRange(["--disable-slash-commands", "--tools", string.Empty, "--permission-prompts", "none", "--settings", outputSchema is null ? PolicySettings : StructuredPolicySettings]);
        }
        else
        {
            arguments.AddRange(
            [
                "--mcp-config", McpConfig(bridge!.ExecutablePath),
                "--disable-slash-commands",
                "--tools", string.Join(',', FileToolsFor(tools)),
                "--permission-prompt-tool", PromptTool,
                "--settings", Policy(bridge.Paths, tools, structuredOutput: outputSchema is not null, connections),
            ]);
            if (skillsDirectory is not null)
            {
                arguments.AddRange(["--add-dir", skillsDirectory]);
            }
        }

        if (instructionsFile is not null)
        {
            arguments.AddRange(["--append-system-prompt-file", instructionsFile]);
        }

        if (systemPrompt is not null)
        {
            arguments.AddRange(["--system-prompt", systemPrompt]);
        }

        if (outputSchema is not null)
        {
            arguments.AddRange(["--json-schema", outputSchema]);
        }

        if (!persistSession)
        {
            arguments.Add(NoSessionPersistence);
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
    /// <param name="persistSession">False for a call whose session is never resumed (feature 0029); see <see cref="Arguments"/>.</param>
    /// <param name="systemPrompt">For the checker's call (feature 0046); see <see cref="Arguments"/>.</param>
    public static ProcessStart Turn(RuntimePin pin, TurnRequest request, IReadOnlyDictionary<string, string> passThrough, string token, BridgeLaunch? bridge, string dataDirectory, bool persistSession = true,
        string? systemPrompt = null)
    {
        ArgumentNullException.ThrowIfNull(dataDirectory);
        ArgumentNullException.ThrowIfNull(pin);
        ArgumentNullException.ThrowIfNull(request);
        IReadOnlyList<string> connections = CliNamesOf(request.ConnectionTools);
        bool bridged = request.GrantedTools.Count > 0 || connections.Count > 0;
        return new ProcessStart(
            pin.ResolvedPath,
            Arguments(
                request.ModelAlias, request.Session, request.GrantedTools, bridge, request.InstructionsFile, request.GrantedTools.Count > 0 ? request.SkillsDirectory : null, request.OutputSchema,
                persistSession, connections, systemPrompt),
            Environment(passThrough, request.ProviderStateDirectory, token, bridged ? bridge : null, request is { GitDirectory: string gitDirectory, GitWorkTree: string workTree } ? new GitPin(gitDirectory, workTree)
                : NoRepository(dataDirectory, request.WorkingDirectory)),
            request.WorkingDirectory, OwnSession: bridged, KillOnParentExit: bridged);
    }

    /// <summary>The preflight (feature 0002, section 2.5; feature 0003, section 3.6): the turn contract with tools and the bridge, fresh folders, and no token variable at all.</summary>
    public static ProcessStart Preflight(RuntimePin pin, NewSession session, string modelAlias, string configDirectory, string workDirectory, IReadOnlyDictionary<string, string> passThrough, BridgeLaunch bridge, GitPin? git = null)
    {
        ArgumentNullException.ThrowIfNull(pin);
        return new ProcessStart(
            pin.ResolvedPath, Arguments(modelAlias, session, GrantedTools, bridge), Environment(passThrough, configDirectory, token: null, bridge, git), workDirectory, OwnSession: true, KillOnParentExit: true);
    }

    /// <summary>The name, in Saffron's data folder, of a git folder that never exists (review round 4).</summary>
    public const string NoRepositoryFolder = "no-git-repository";

    /// <summary>
    /// Review round 4 (contract 8): a turn with no repository of its own (the Scratchpad, My checkout of a folder that is not
    /// one) has its git pointed at a folder in Saffron's data folder that is never made. The agent cannot make it: Saffron's
    /// command sandbox hides the data folder from commands and file tools are held to the working folder. So a <c>.git</c>
    /// an agent writes in its folder is never read: git says there is no repository. Core pins a command's git the same way.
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
    /// The policy (feature 0003, section 3.3, as slice 2e changes it, feature 0006, section 3.6): every file tool asks (so
    /// every call reaches the prompt tool first, O-1 b); the bridge's <c>run</c> allowed, so the hub decides it inside the
    /// call; the other tools, Bash and the bridge's own permission tool denied; 2a's placeholder rules or the project's;
    /// reads and writes outside the working folder blocked; hooks off. No <c>sandbox</c> keys: with no Bash the CLI's sandbox
    /// guards nothing, and Saffron's own sandbox runs every command. The git deny rules went with Bash: the hub's git guard
    /// and the read-only git folders hold that lock.
    /// </summary>
    /// <param name="granted">Core's granted tools (default every one): a file tool or the command tool not granted is denied by name, which removes it from the model's context.</param>
    /// <param name="structuredOutput">The turn has a schema: <see cref="StructuredOutputTool"/> is allowed by name (feature 0008, section 4).</param>
    /// <param name="connections">The CLI's names for the connection tools offered: allowed by name, so the CLI asks no permission tool for them and the hub decides inside the call, as for <c>run</c>.</param>
    public static string Policy(PolicyPaths paths, IReadOnlyCollection<string>? granted = null, bool structuredOutput = false, IReadOnlyList<string>? connections = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        granted ??= GrantedTools;
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("permissions");
            writer.WriteStartArray("ask");
            foreach (string tool in FileToolsFor(granted))
            {
                writer.WriteStringValue(tool);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("allow");
            foreach (string tool in BridgeTools.Where(tool => granted.Contains(CoreName(tool))))
            {
                writer.WriteStringValue(tool);
            }

            foreach (string tool in connections ?? [])
            {
                writer.WriteStringValue(tool);
            }

            if (structuredOutput)
            {
                writer.WriteStringValue(StructuredOutputTool);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("deny");
            foreach (string tool in DeniedTools)
            {
                writer.WriteStringValue(tool);
            }

            foreach (string tool in Tools.Where(tool => !granted.Contains(tool)))
            {
                writer.WriteStringValue(tool);
            }

            foreach (string tool in BridgeTools.Where(tool => !granted.Contains(CoreName(tool))))
            {
                writer.WriteStringValue(tool);
            }

            // Feature 0007 (V3a-3): the skills are read, never written. An absolute path is written with a leading "//".
            foreach (string readOnly in paths.ReadOnly ?? [])
            {
                writer.WriteStringValue("Edit(/" + readOnly + "/**)");
            }

            writer.WriteStringValue(CoreCommandTool);
            writer.WriteStringValue(PromptTool);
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

    private static string WriteTextOnlyPolicy(bool structuredOutput)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("permissions");
            writer.WriteStartArray("allow");
            writer.WriteStringValue("Edit(*)");
            writer.WriteStringValue("Write(*)");
            if (structuredOutput)
            {
                writer.WriteStringValue(StructuredOutputTool);
            }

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
