using System.Globalization;
using Saffron.Contracts.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>
/// An agent a connection is granted to, and where it comes from (ADR 0083, point 5): the assistant, Saffron's own agent or the user's.
/// A project's agent has <see cref="DefinitionRootKind.Project"/> and its project's stored id (feature 0040, AC-25). No file can name one: only
/// what the user gave it on the page counts.
/// </summary>
/// <param name="Root">Null for the assistant.</param>
public sealed record ConnectionAgent(DefinitionRootKind? Root, string? Name)
{
    /// <summary>The assistant, with no agent chosen.</summary>
    public static ConnectionAgent Assistant { get; } = new(null, null);

    /// <summary>For a project's agent, whose; null for any other.</summary>
    public string? ProjectId { get; init; }

    public static ConnectionAgent OfProject(string projectId, string name) => new(DefinitionRootKind.Project, name) { ProjectId = projectId };
}

/// <summary>One connection of the user's <c>connections.yml</c>, or of a project's once the user accepted that. All of it is their text: never logged.</summary>
/// <param name="Command">An absolute path, or a name to find on the user's <c>PATH</c>.</param>
/// <param name="Tools">The switches the file sets, by the server's own name for the tool.</param>
/// <param name="EnvironmentNames">The names of the values the server needs (<see cref="IConnectionValues"/>): without each of them it does not start.</param>
public sealed record ConnectionDefinition(
    string Id,
    string Command,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, ConnectionSwitch> Tools,
    IReadOnlyList<ConnectionAgent> Agents,
    IReadOnlyList<string> EnvironmentNames)
{
    /// <summary>The project whose file it is from, by its stored id; null for the user's own.</summary>
    public string? ProjectId { get; init; }

    /// <summary>Which connection it is: two of the same id in two files are two.</summary>
    public ConnectionRef Ref => new(ProjectId, Id);

    /// <summary>The folders agents can change that the user lets this server be given, as absolute paths (ADR 0083, amendment 1).</summary>
    public IReadOnlyList<string> ProjectFolders { get; init; } = [];

    /// <summary>
    /// The projects' agents the user gave this one of their own connections to (feature 0040, AC-25). From Saffron's store: never the file's, and
    /// never written into it. For a project's connection they are in <see cref="Agents"/>, which is all from there.
    /// </summary>
    public IReadOnlyList<ConnectionAgent> ProjectAgents { get; init; } = [];

    /// <summary>For a project's connection, the keys its file has that never count.</summary>
    public IReadOnlyList<string> Ignored { get; init; } = [];

    /// <summary>Whether the user gave the connection to <paramref name="agent"/>.</summary>
    public bool IsGivenTo(ConnectionAgent agent) => Agents.Contains(agent) || ProjectAgents.Contains(agent);

    /// <summary>What <paramref name="tool"/> is set to; <see cref="ConnectionSwitch.Ask"/> when the file does not name it.</summary>
    public ConnectionSwitch SwitchOf(string tool) => Tools.GetValueOrDefault(tool, ConnectionSwitch.Ask);

    /// <summary>
    /// Whether <paramref name="other"/> is run by the same process: the command, its arguments and its values' names are the same. The
    /// switches and the agents are not the process's: they are read at each call.
    /// </summary>
    public bool RunsAs(ConnectionDefinition other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(Command, other.Command, StringComparison.Ordinal)
            && Arguments.SequenceEqual(other.Arguments, StringComparer.Ordinal)
            && EnvironmentNames.SequenceEqual(other.EnvironmentNames, StringComparer.Ordinal);
    }

    /// <summary>The same for two that <see cref="RunsAs"/> each other, and for no others. Opaque: a digest, which holds nothing of the file.</summary>
    public string RunsAsDigest() => Digest.Of([Command, Arguments.Count.ToString(CultureInfo.InvariantCulture), .. Arguments, .. EnvironmentNames]);

    /// <summary>What a tool's definition is made with besides its own (feature 0040, AC-22): which connection it is, and how it is run, its values' names included.</summary>
    public string DefinedBy() => Digest.Of([ConnectionScope.Of(Ref), Id, RunsAsDigest()]);
}

/// <summary>Why a connection, or the whole file, cannot be used. For the user; never logged.</summary>
/// <param name="Id">The connection; null when the file as a whole is refused, or the connection's own name is what is wrong.</param>
/// <param name="Line">Its line in the file, counted from 1; null when there is none.</param>
public sealed record ConnectionProblem(string? Id, int? Line, string Reason)
{
    /// <summary>One connection's name is no name, so the problem has no <see cref="Id"/>, though it is not one of the whole file.</summary>
    public bool IsBadName { get; init; }

    /// <summary>The project whose file it is, by its stored id; null for the user's own.</summary>
    public string? ProjectId { get; init; }

    /// <summary>Why, with each hidden character drawn as U+FFFD: a reason can repeat a little of the file's text.</summary>
    public string Reason { get; init; } = HiddenCharacters.Replace(Reason);
}

/// <summary>The file as it is now.</summary>
public sealed record ConnectionsRead(IReadOnlyList<ConnectionDefinition> Connections, IReadOnlyList<ConnectionProblem> Problems)
{
    /// <summary>Which content this was: the same only for the same bytes, and another when there was no file. Opaque.</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>The file is where agents write, so nothing it says or said counts (infosec over stream A, F-1).</summary>
    public bool AgentsCanWrite { get; init; }

    /// <summary>With <see cref="AgentsCanWrite"/>: there is no file, so nobody misses a connection.</summary>
    public bool IsMissing { get; init; }

    /// <summary>The projects whose file the user has not accepted as it is now, by their stored ids: nothing in it counts (feature 0040, AC-18).</summary>
    public IReadOnlyList<string> Waiting { get; init; } = [];

    public static ConnectionsRead Nothing { get; } = new([], []);

    public ConnectionDefinition? Find(ConnectionRef connection) => Connections.FirstOrDefault(each => each.Ref == connection);

    /// <summary>Whether the file says why there is no <paramref name="connection"/>: a problem of its own, or one of its whole file.</summary>
    public bool Explains(ConnectionRef connection) => Problems.Any(problem =>
        string.Equals(problem.ProjectId, connection.ProjectId, StringComparison.Ordinal)
        && (problem.Id is null ? !problem.IsBadName : string.Equals(problem.Id, connection.Id, StringComparison.Ordinal)));

    /// <summary>Why there is no <paramref name="connection"/> in this read, as one of <see cref="ConnectionCodes"/>.</summary>
    public string WhyNot(ConnectionRef connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Explains(connection) ? ConnectionCodes.FileProblem
            : connection.ProjectId is string project && Waiting.Contains(project, StringComparer.Ordinal) ? ConnectionCodes.NotAccepted
            : ConnectionCodes.Unknown;
    }
}
