using System.Text;
using System.Text.Json;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Providers.ClaudeCode.Tools;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// What the child process is started with, and nothing else (ADR 0006 as amended; feature brief 0001, sections
/// 4.1 and 4.2; feature 0002, section 3.1 with departure X-1). The environment is built from nothing: the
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
    /// second round).
    /// </summary>
    public const int Version = 4;

    public const string ExecutableName = "claude";
    public const string ConfigDirectoryVariable = "CLAUDE_CONFIG_DIR";
    public const string TokenVariable = "CLAUDE_CODE_OAUTH_TOKEN";
    public const string PathVariable = "PATH";
    public const string TempDirectoryVariable = "TMPDIR";

    /// <summary>Set to the same value on every spawn.</summary>
    public static IReadOnlyDictionary<string, string> FixedEnvironment { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // A command the agent runs cannot read the CLI's environment or reach the session bus (S3 part e, S5).
        // Kept in 2a although it forces the permission mode to default (V-2, departure X-1): risk R-014.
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
    };

    /// <summary>Passed through by name when the app's own environment has them, and nothing else.</summary>
    public static IReadOnlyList<string> PassThroughNames { get; } =
    [
        PathVariable, "HOME", "USER", "LOGNAME", "LANG", "LC_ALL", "LC_CTYPE", "TZ", TempDirectoryVariable,
        "SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS",
        "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "NO_PROXY",
        "https_proxy", "http_proxy", "all_proxy", "no_proxy",
    ];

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

    /// <summary>The whole environment of a turn's process.</summary>
    public static Dictionary<string, string> Environment(IReadOnlyDictionary<string, string> passThrough, string configDirectory, string? token)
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

        return environment;
    }

    /// <summary>The five built-in tools a Scratchpad thread may use in slice 2a (O-1 b: no Bash), in the order they are passed.</summary>
    public static IReadOnlyList<string> FileTools { get; } = ["Read", "Grep", "Glob", "Edit", "Write"];

    /// <summary>The built-in tools the policy denies by name, which removes them from the model's context (section 3.1).</summary>
    public static IReadOnlyList<string> DeniedTools { get; } = ["Bash", "WebFetch", "WebSearch", "NotebookEdit", "Agent", "Task", "Skill"];

    /// <summary>The tool names the adapter knows; it and Core (through <c>IProvider.KnownToolNames</c>) log them as they are, any other as <c>other</c> (infosec F6).</summary>
    public static IReadOnlyList<string> KnownTools { get; } = [.. FileTools, .. DeniedTools];

    /// <summary>
    /// The fixed policy passed inline with <c>--settings</c> (feature 0002, section 3.1): Edit and Write
    /// pre-approved inside the working directory, every other tool denied by name, every write to a placeholder
    /// the CLI keeps in the working directory denied (infosec F1; V-15 saw <c>Edit(./name)</c> refuse Write too),
    /// reads and writes outside the working directories blocked, hooks off. Written once with Utf8JsonWriter; compared byte for byte by the
    /// arguments test.
    /// </summary>
    public static string PolicySettings { get; } = WritePolicySettings();

    /// <summary>The granted set is the empty set (a text-only turn) or exactly <see cref="FileTools"/>, in any order.</summary>
    public static bool IsSupportedToolSet(IReadOnlyCollection<string> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        return tools.Count == 0 || (tools.Count == FileTools.Count && tools.Distinct(StringComparer.Ordinal).Count() == FileTools.Count && tools.All(FileTools.Contains));
    }

    /// <summary>
    /// The argument list of a turn: S3's run <c>a-session</c>, the 2a tools and policy, and the session flag.
    /// Departure X-1: no <c>--permission-mode</c> (the CLI forces any other mode back to <c>default</c> while the
    /// environment scrub is on, V-2); <c>--permission-prompts none</c> denies whatever would have prompted.
    /// A text-only turn has the same contract with an empty tool list.
    /// </summary>
    public static List<string> Arguments(string modelAlias, SessionRef session, IReadOnlyCollection<string> tools)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(tools);
        if (!IsSupportedToolSet(tools))
        {
            throw new NotSupportedException("This adapter runs with no tools or with the five file tools in this slice.");
        }

        List<string> arguments =
        [
            "-p", "--verbose",
            "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages",
            "--setting-sources", string.Empty,
            "--strict-mcp-config",
            "--disable-slash-commands",
            "--tools", tools.Count == 0 ? string.Empty : string.Join(',', FileTools),
            "--permission-prompts", "none",
            "--settings", PolicySettings,
            "--model", modelAlias,
        ];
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

    /// <summary>A turn: the pinned target, the turn's tools, the thread's folders and the token.</summary>
    public static ProcessStart Turn(RuntimePin pin, TurnRequest request, IReadOnlyDictionary<string, string> passThrough, string token)
    {
        ArgumentNullException.ThrowIfNull(pin);
        ArgumentNullException.ThrowIfNull(request);
        return new ProcessStart(
            pin.ResolvedPath, Arguments(request.ModelAlias, request.Session, request.GrantedTools), Environment(passThrough, request.ProviderStateDirectory, token), request.WorkingDirectory);
    }

    /// <summary>The preflight (feature 0002, section 2.5): the turn contract with the five tools, fresh folders, and no token variable at all.</summary>
    public static ProcessStart Preflight(RuntimePin pin, NewSession session, string modelAlias, string configDirectory, string workDirectory, IReadOnlyDictionary<string, string> passThrough)
    {
        ArgumentNullException.ThrowIfNull(pin);
        return new ProcessStart(pin.ResolvedPath, Arguments(modelAlias, session, FileTools), Environment(passThrough, configDirectory, token: null), workDirectory);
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

    private static string WritePolicySettings()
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
            foreach (string tool in DeniedTools)
            {
                writer.WriteStringValue(tool);
            }

            foreach (string file in FolderPlaceholders.Files.Concat(FolderPlaceholders.AbsentFiles))
            {
                writer.WriteStringValue("Edit(./" + file + ")");
            }

            foreach (string folder in FolderPlaceholders.KeptFolders)
            {
                writer.WriteStringValue("Edit(./" + folder + "/**)");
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
}
