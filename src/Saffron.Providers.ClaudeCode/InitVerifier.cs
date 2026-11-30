namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// What every <c>init</c> must say before anything of the turn is shown (feature brief 0001, section 4.3). The
/// expected values are fixed from recorded runs (spikes/s3-cli/results/token-a-session.jsonl for <c>tools</c>
/// under an empty tools list); none is relaxed to "anything".
///
/// What this check is and is not. The CLI writes <c>init</c> only after it has read the user's message from
/// standard input, so by the time a broken contract is seen the first message of the turn has already been
/// handed to the CLI, and the CLI may already have acted on it. The check detects the break, stops that
/// process, shows nothing of the turn and fails it; it does not prevent that one turn's message from having
/// reached a CLI that was not as expected. Preventing it needs a check before any message is written (a
/// start with no message), which is a slice 2 entry condition.
/// </summary>
public static class InitVerifier
{
    public const string CodePrefix = "init_";
    public const string TelemetryPlugin = "cc-plugin-telemetry";

    /// <summary>The name of the first field that is not as it must be, or null when the session may start.</summary>
    public static string? FirstMismatch(InitLine init, string expectedWorkingDirectory, string expectedSessionId)
    {
        ArgumentNullException.ThrowIfNull(init);
        if (init.McpServers != 0)
        {
            return "mcp_servers";
        }

        if (init.Tools != 0)
        {
            return "tools";
        }

        if (init.Skills != 0)
        {
            return "skills";
        }

        if (init.SlashCommands != 0)
        {
            return "slash_commands";
        }

        if (init.HasMemoryPaths)
        {
            return "memory_paths";
        }

        // No telemetry (risk R-015). With the three variables of the spawn contract set, CLI 2.1.332 reports
        // analytics as disabled and no longer lists its built-in telemetry plugin (observed by the engine
        // workstream with no token; the plugin is listed and analytics are on without them). A CLI that stops
        // honouring the variables then fails this turn and every later one, instead of going on sending.
        // Both fail closed: a missing flag is not "disabled", and a plugin list that is missing or cannot be
        // read in full is not a list without the plugin.
        if (init.AnalyticsDisabled != true)
        {
            return "analytics_disabled";
        }

        if (init.Plugins is null || init.Plugins.Contains(TelemetryPlugin, StringComparer.Ordinal))
        {
            return "plugins";
        }

        if (init.Cwd is null || !SameDirectory(init.Cwd, expectedWorkingDirectory))
        {
            return "cwd";
        }

        if (!string.Equals(init.SessionId, expectedSessionId, StringComparison.OrdinalIgnoreCase))
        {
            return "session_id";
        }

        return null;
    }

    /// <summary>The same folder, allowing for a trailing separator and for a link on the way to it.</summary>
    private static bool SameDirectory(string reported, string expected)
    {
        string left = Path.TrimEndingDirectorySeparator(Path.GetFullPath(reported));
        string right = Path.TrimEndingDirectorySeparator(Path.GetFullPath(expected));
        return string.Equals(left, right, StringComparison.Ordinal) || string.Equals(Resolved(left), Resolved(right), StringComparison.Ordinal);
    }

    /// <summary>The path with every link on it followed, as the CLI reports its own working directory.</summary>
    private static string Resolved(string path)
    {
        string root = Path.GetPathRoot(path) ?? string.Empty;
        string resolved = root;
        foreach (string part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            resolved = Path.Combine(resolved, part);
            try
            {
                if (new DirectoryInfo(resolved).ResolveLinkTarget(returnFinalTarget: true) is FileSystemInfo target)
                {
                    resolved = target.FullName;
                }
            }
            catch (IOException)
            {
                // Not there, or not readable: the path is compared as written.
            }
        }

        return resolved;
    }
}
