using System.Text;
using System.Text.Json;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// What the child process is started with, and nothing else (ADR 0006 as amended; feature brief 0001, sections
/// 4.1 and 4.2). The environment is built from nothing: five variables the adapter sets, and the variables on
/// <see cref="PassThroughNames"/> that the head captured at start-up. A variable is added to that list by
/// name when the CLI is shown to need it; the adapter never falls back to inheriting.
/// </summary>
public static class SpawnContract
{
    public const string ExecutableName = "claude";
    public const string ConfigDirectoryVariable = "CLAUDE_CONFIG_DIR";
    public const string TokenVariable = "CLAUDE_CODE_OAUTH_TOKEN";
    public const string PathVariable = "PATH";
    public const string TempDirectoryVariable = "TMPDIR";

    /// <summary>Set to the same value on every spawn.</summary>
    public static IReadOnlyDictionary<string, string> FixedEnvironment { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // A command the agent runs cannot read the CLI's environment or reach the session bus (S3 part e, S5).
        // No effect while tools are off; set now so the contract does not change when slice 2 turns them on.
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

    /// <summary>The argument list of a turn, as S3's run <c>a-session</c> had it, plus the session flag.</summary>
    public static List<string> Arguments(string modelAlias, SessionRef session)
    {
        ArgumentNullException.ThrowIfNull(session);
        List<string> arguments =
        [
            "-p", "--verbose",
            "--input-format", "stream-json", "--output-format", "stream-json", "--include-partial-messages",
            "--setting-sources", string.Empty,
            "--strict-mcp-config",
            "--disable-slash-commands",
            "--tools", string.Empty,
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

    public static ProcessStart Turn(string executable, TurnRequest request, IReadOnlyDictionary<string, string> passThrough, string token)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new ProcessStart(executable, Arguments(request.ModelAlias, request.Session), Environment(passThrough, request.ProviderStateDirectory, token), request.WorkingDirectory);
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
}
