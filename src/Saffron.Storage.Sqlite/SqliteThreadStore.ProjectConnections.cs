using Microsoft.Data.Sqlite;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Storage;

namespace Saffron.Storage.Sqlite;

/// <summary>Migration 0019 (feature 0040, AC-18 to AC-26): what the user accepted of a project's connections file, and set for its connections.</summary>
public sealed partial class SqliteThreadStore
{
    private const string Off = "off";
    private const string Allow = "allow";
    private const string RootAssistant = "assistant";
    private const string RootSaffron = "saffron";
    private const string RootHome = "home";
    private const string RootProject = "project";

    /// <summary>$a is the project's id.</summary>
    private const string FileIsAccepted = "EXISTS (SELECT 1 FROM project_connections_file WHERE project_id = $a)";

    /// <summary>$b is what <see cref="Listed"/> made. An id has no '|' or space, and neither has a digest.</summary>
    private const string IsNotListed = "instr($b, '|' || connection || ' ' || runs_as || '|') = 0";

    public async Task<KeptProjectConnections> ReadProjectConnectionsAsync(CancellationToken cancellationToken) => new(
        await ReadRows(
            "SELECT project_id, digest, content FROM project_connections_file ORDER BY project_id", threadId: null,
            reader => new AcceptedConnectionsFile(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<byte[]>(2)), cancellationToken).ConfigureAwait(false),
        await ReadRows(
            "SELECT project_id, connection, tool, runs_as, choice FROM project_connection_switch ORDER BY project_id, connection, tool", threadId: null,
            reader => new KeptConnectionSwitch(new ConnectionToolKey(new ConnectionRef(reader.GetString(0), reader.GetString(1)), reader.GetString(2)), reader.GetString(3), reader.GetString(4) == Allow ? ConnectionSwitch.Allow : ConnectionSwitch.Off),
            cancellationToken).ConfigureAwait(false),
        await ReadRows(
            "SELECT project_id, connection, runs_as, folder FROM project_connection_folder ORDER BY project_id, connection, folder", threadId: null,
            reader => new KeptConnectionFolder(new ConnectionRef(reader.GetString(0), reader.GetString(1)), reader.GetString(2), reader.GetString(3)), cancellationToken).ConfigureAwait(false),
        await ReadRows(
            "SELECT scope, connection, runs_as, root, agent_project, name FROM connection_agent ORDER BY scope, connection, root, agent_project, name", threadId: null,
            reader => new KeptConnectionAgent(ConnectionScope.Read(reader.GetString(0), reader.GetString(1)), reader.GetString(2), AgentOf(reader.GetString(3), reader.GetString(4), reader.GetString(5))), cancellationToken).ConfigureAwait(false));

    private static ConnectionAgent AgentOf(string root, string project, string name) => root switch
    {
        RootAssistant => ConnectionAgent.Assistant,
        RootSaffron => new ConnectionAgent(DefinitionRootKind.Saffron, name),
        RootHome => new ConnectionAgent(DefinitionRootKind.Home, name),
        _ => ConnectionAgent.OfProject(project, name),
    };

    private static string RootOf(ConnectionAgent agent) => agent.Root switch
    {
        null => RootAssistant,
        DefinitionRootKind.Saffron => RootSaffron,
        DefinitionRootKind.Home => RootHome,
        _ => RootProject,
    };

    private static string Listed(IEnumerable<(string Id, string RunsAs)> standing) => "|" + string.Concat(standing.Select(each => $"{each.Id} {each.RunsAs}|"));

    /// <summary>Applies one of the writes of <c>ProjectConnectionRows.cs</c>.</summary>
    /// <returns>False when it is none of them.</returns>
    private bool ApplyProjectConnections(SqliteTransaction transaction, WriteOp op)
    {
        switch (op)
        {
            case AcceptProjectConnections { File: var file } accepted:
                Execute(
                    transaction,
                    "INSERT INTO project_connections_file (project_id, digest, content, accepted_at) SELECT $a, $b, $c, $d WHERE " + ProjectIsThere + " ON CONFLICT (project_id) DO UPDATE SET digest = excluded.digest, content = excluded.content, accepted_at = excluded.accepted_at", // nosemgrep: csharp-sqli (a constant; every value is bound)
                    file.ProjectId, file.Digest, file.Content.ToArray(), accepted.At.ToUnixTimeMilliseconds());
                ForgetSettings(transaction, file.ProjectId, Listed(accepted.Standing));
                return true;
            case ForgetProjectConnections { ProjectId: var project }:
                Execute(transaction, "DELETE FROM project_connections_file WHERE project_id = $a", project);
                ForgetSettings(transaction, project, Listed([]));
                return true;
            case SetConnectionSwitch { Kept: { Choice: ConnectionSwitch.Ask } asks }:
                Execute(transaction, "DELETE FROM project_connection_switch WHERE project_id = $a AND connection = $b AND tool = $c", asks.Key.Connection.ProjectId, asks.Key.Connection.Id, asks.Key.Tool);
                return true;
            case SetConnectionSwitch { Kept: var set }:
                Execute(
                    transaction,
                    "INSERT INTO project_connection_switch (project_id, connection, tool, runs_as, choice) SELECT $a, $b, $c, $d, $e WHERE " + FileIsAccepted + " ON CONFLICT (project_id, connection, tool) DO UPDATE SET runs_as = excluded.runs_as, choice = excluded.choice", // nosemgrep: csharp-sqli (a constant; every value is bound)
                    set.Key.Connection.ProjectId, set.Key.Connection.Id, set.Key.Tool, set.RunsAs, set.Choice == ConnectionSwitch.Allow ? Allow : Off);
                return true;
            case SetConnectionFolder { Allowed: false, Kept: var taken }:
                Execute(transaction, "DELETE FROM project_connection_folder WHERE project_id = $a AND connection = $b AND folder = $c", taken.Connection.ProjectId, taken.Connection.Id, taken.Folder);
                return true;
            case SetConnectionFolder { Kept: var allowed }:
                Execute(
                    transaction,
                    "INSERT INTO project_connection_folder (project_id, connection, folder, runs_as) SELECT $a, $b, $c, $d WHERE " + FileIsAccepted + " ON CONFLICT (project_id, connection, folder) DO UPDATE SET runs_as = excluded.runs_as", // nosemgrep: csharp-sqli (a constant; every value is bound)
                    allowed.Connection.ProjectId, allowed.Connection.Id, allowed.Folder, allowed.RunsAs);
                return true;
            case SetConnectionAgent { Given: false, Kept: { Agent: var from } kept }:
                Execute(
                    transaction, "DELETE FROM connection_agent WHERE scope = $a AND connection = $b AND root = $c AND agent_project = $d AND name = $e",
                    ConnectionScope.Of(kept.Connection), kept.Connection.Id, RootOf(from), from.ProjectId ?? string.Empty, from.Name ?? string.Empty);
                return true;
            case SetConnectionAgent { Kept: { Agent: var to } given }:
                // Whose file has to be there for it: the connection's project, or the agent's for a connection of the user's own.
                Execute(
                    transaction,
                    "INSERT INTO connection_agent (scope, connection, root, agent_project, name, runs_as) SELECT $b, $c, $d, $e, $f, $g WHERE " + (given.Connection.IsUsers ? ProjectIsThere : FileIsAccepted) + " ON CONFLICT (scope, connection, root, agent_project, name) DO UPDATE SET runs_as = excluded.runs_as", // nosemgrep: csharp-sqli (constants; every value is bound)
                    given.Connection.ProjectId ?? to.ProjectId, ConnectionScope.Of(given.Connection), given.Connection.Id, RootOf(to), to.ProjectId ?? string.Empty, to.Name ?? string.Empty, given.RunsAs);
                return true;
            case ForgetConnectionAgents { Connection: var gone }:
                Execute(transaction, "DELETE FROM connection_agent WHERE scope = $a AND connection = $b", ConnectionScope.Of(gone), gone.Id);
                return true;
            case CarryConnectionAgents { Connection: var changed } carried:
                Execute(
                    transaction, "UPDATE connection_agent SET runs_as = $d WHERE scope = $a AND connection = $b AND runs_as = $c",
                    ConnectionScope.Of(changed), changed.Id, carried.From, carried.To);
                return true;
            case ForgetConnectionAllowances { Connection: var another }:
                Execute(transaction, "DELETE FROM thread_connection_allowance WHERE scope = $a AND connection = $b", ConnectionScope.Of(another), another.Id);
                return true;
            default:
                return false;
        }
    }

    private void ForgetSettings(SqliteTransaction transaction, string projectId, string standing)
    {
        Execute(transaction, "DELETE FROM project_connection_switch WHERE project_id = $a AND " + IsNotListed, projectId, standing); // nosemgrep: csharp-sqli (constants; every value is bound)
        Execute(transaction, "DELETE FROM project_connection_folder WHERE project_id = $a AND " + IsNotListed, projectId, standing); // nosemgrep: csharp-sqli (constants; every value is bound)
        Execute(transaction, "DELETE FROM connection_agent WHERE scope = $a AND " + IsNotListed, ScopeOf(projectId), standing); // nosemgrep: csharp-sqli (constants; every value is bound)
    }

    /// <summary>What names the project but holds no reference to it. The rest of migration 0019 goes with the project's own row.</summary>
    private void DeleteConnectionsOf(SqliteTransaction transaction, string projectId)
    {
        Execute(transaction, "DELETE FROM connection_agent WHERE scope = $a OR agent_project = $b", ScopeOf(projectId), projectId);
        Execute(transaction, "DELETE FROM connection_definition WHERE scope = $a", ScopeOf(projectId));
        Execute(transaction, "DELETE FROM thread_connection_allowance WHERE scope = $a", ScopeOf(projectId));
    }

    private static string ScopeOf(string projectId) => ConnectionScope.Of(new ConnectionRef(projectId, string.Empty));
}
