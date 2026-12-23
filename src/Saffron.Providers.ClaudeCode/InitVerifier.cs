using Saffron.Core.Diagnostics;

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
/// reached a CLI that was not as expected. The preflight (feature 0002, section 2.5) runs this same check on a
/// fixed, content-free message once per pinned binary before any user message reaches it.
///
/// Slice 2a (section 3.3 with departure X-1): <c>tools</c> must be exactly the granted set, and
/// <c>permissionMode</c> must be <c>default</c>. Slice 2b (feature 0003, section 3.4): with tools, <c>mcp_servers</c> is
/// exactly the bridge, connected; the hub must also have a verified claim, which the adapter checks beside this. Slice 2e
/// (feature 0006, section 3.6): <c>tools</c> is the CLI's set, the file tools and the bridge's <c>run</c>
/// (<see cref="SpawnContract.CliToolsFor"/>), and <c>sandbox_enabled</c> is no longer checked: with no Bash the CLI's
/// sandbox guards nothing, and every command runs in Saffron's own. Contract 14 (feature 0039): beside that set <c>tools</c> may
/// hold the connection tools the turn was offered. One that is missing is no mismatch: the CLI leaves out, with no word, a tool whose
/// schema it does not take, and the adapter drops it from the turn.
/// </summary>
public static class InitVerifier
{
    public const string CodePrefix = "init_";
    public const string TelemetryPlugin = "cc-plugin-telemetry";

    /// <summary>What <c>init</c> gives as the path, and as the origin in the source, of a plugin that is part of the CLI (issue #38).</summary>
    public const string BuiltInPlugin = "builtin";

    /// <summary>
    /// The mode <c>init</c> must report (departure X-1): with the environment scrub on, CLI 2.1.332 forces every
    /// other mode back to this one (V-2), and <c>--permission-prompts none</c> denies whatever would prompt.
    /// </summary>
    public const string PermissionMode = "default";

    /// <summary>The name of the first field that is not as it must be, or null when the session may start.</summary>
    /// <param name="grantedTools">The CLI's names for the turn's tools (<see cref="SpawnContract.CliToolsFor"/>): <c>init.tools</c> must hold every one of these, in any order, and beside them only what is in <paramref name="offered"/>.</param>
    /// <param name="offered">The CLI's names for the turn's connection tools (<see cref="SpawnContract.CliNamesOf"/>); null for none.</param>
    public static string? FirstMismatch(InitLine init, string expectedWorkingDirectory, string expectedSessionId, IReadOnlyCollection<string> grantedTools, IReadOnlyCollection<string>? offered = null)
    {
        ArgumentNullException.ThrowIfNull(init);
        ArgumentNullException.ThrowIfNull(grantedTools);
        // Feature 0003, section 3.4: with tools, exactly the bridge, connected; with none, no server at all.
        // The CLI's own StructuredOutput (feature 0008) comes with a schema, not with the bridge.
        bool bridged = grantedTools.Any(tool => tool != SpawnContract.StructuredOutputTool) || offered is { Count: > 0 };
        if (init.McpServers is null || (bridged ? !IsOnlyTheBridge(init.McpServers) : init.McpServers.Count != 0))
        {
            return "mcp_servers";
        }

        // Exactly the granted set, but for the connection tools offered: no other name, none missing, no name twice. A field that is missing or is not
        // a list of strings is not a list known to hold only these.
        if (init.Tools is null || init.Tools.Distinct(StringComparer.Ordinal).Count() != init.Tools.Count || !grantedTools.All(tool => init.Tools.Contains(tool, StringComparer.Ordinal))
            || !init.Tools.All(tool => grantedTools.Contains(tool, StringComparer.Ordinal) || offered?.Contains(tool, StringComparer.Ordinal) == true))
        {
            return "tools";
        }

        if (!string.Equals(init.PermissionMode, PermissionMode, StringComparison.Ordinal))
        {
            return "permission_mode";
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
        // read in full is not a list without the plugin. Nor may any plugin be listed that is not the CLI's own (issue #38).
        if (init.AnalyticsDisabled != true)
        {
            return "analytics_disabled";
        }

        if (init.Plugins is null || !init.Plugins.All(IsBuiltIn) || init.Plugins.Any(plugin => plugin.Name == TelemetryPlugin))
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

    /// <summary>
    /// The plugin is part of the CLI (issue #38): its path is exactly <c>builtin</c> and its source exactly its name <c>@builtin</c>.
    /// Any other brings hooks, tools or instructions Saffron did not choose; one that does not say where it is from is taken as such.
    /// </summary>
    private static bool IsBuiltIn(PluginEntry plugin) =>
        string.Equals(plugin.Path, BuiltInPlugin, StringComparison.Ordinal)
        && string.Equals(plugin.Source, plugin.Name + "@" + BuiltInPlugin, StringComparison.Ordinal);

    /// <summary>Exactly one server, the bridge, and it is connected (V2b-6 b: a bridge that failed to start reads <c>failed</c>).</summary>
    private static bool IsOnlyTheBridge(IReadOnlyList<McpServer> servers) =>
        servers.Count == 1 && servers[0] is { Name: SpawnContract.BridgeServerName, Status: "connected" };

    /// <summary>The same folder, allowing for a trailing separator and for a link on the way to it.</summary>
    private static bool SameDirectory(string reported, string expected)
    {
        string left = Path.TrimEndingDirectorySeparator(Path.GetFullPath(reported));
        string right = Path.TrimEndingDirectorySeparator(Path.GetFullPath(expected));
        return string.Equals(left, right, StringComparison.Ordinal)
            || (FolderPaths.Resolved(left) is string resolvedLeft && string.Equals(resolvedLeft, FolderPaths.Resolved(right), StringComparison.Ordinal));
    }
}
