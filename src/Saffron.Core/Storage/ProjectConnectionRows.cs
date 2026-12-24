using Saffron.Contracts.Connections;
using Saffron.Core.Connections;

namespace Saffron.Core.Storage;

// Feature 0040, AC-18 to AC-26: migration 0019's rows and the writes that make them. All of it is the user's, or a repository's: never logged.

/// <summary>The last content of a project's connections file the user accepted (AC-20).</summary>
/// <param name="Digest">Of <paramref name="Content"/>, as <c>DefinitionStore.Hash</c> gives it.</param>
public sealed record AcceptedConnectionsFile(string ProjectId, string Digest, ReadOnlyMemory<byte> Content)
{
    public override string ToString() => nameof(AcceptedConnectionsFile);
}

/// <summary>A tool of a project's connection the user turned off or set to Allow. It counts for a connection run in exactly this way (AC-21).</summary>
/// <param name="RunsAs"><see cref="ConnectionDefinition.RunsAsDigest"/>.</param>
public sealed record KeptConnectionSwitch(ConnectionToolKey Key, string RunsAs, ConnectionSwitch Choice)
{
    public override string ToString() => nameof(KeptConnectionSwitch);
}

/// <summary>A folder the user lets a project's connection be given, run in exactly this way.</summary>
public sealed record KeptConnectionFolder(ConnectionRef Connection, string RunsAs, string Folder)
{
    public override string ToString() => nameof(KeptConnectionFolder);
}

/// <summary>An agent the user gave a connection to, where the user's own file can't say it: any agent of a project's connection, or a project's agent of the user's own.</summary>
/// <param name="RunsAs"><see cref="ConnectionDefinition.RunsAsDigest"/>: it counts for a connection run in exactly this way, the user's own too.</param>
public sealed record KeptConnectionAgent(ConnectionRef Connection, string RunsAs, ConnectionAgent Agent)
{
    public override string ToString() => nameof(KeptConnectionAgent);
}

/// <summary>All of migration 0019's tables, as they are.</summary>
public sealed record KeptProjectConnections(
    IReadOnlyList<AcceptedConnectionsFile> Files, IReadOnlyList<KeptConnectionSwitch> Switches, IReadOnlyList<KeptConnectionFolder> Folders, IReadOnlyList<KeptConnectionAgent> Agents)
{
    public static KeptProjectConnections None { get; } = new([], [], [], []);

    public override string ToString() => nameof(KeptProjectConnections);
}

/// <summary>
/// The user accepted this content of the project's file, in place of any before it. In the same write, what they had set goes for every connection but
/// <paramref name="Standing"/> (AC-21): an Allow never outlives the command it was for. Nothing for a project that is gone.
/// </summary>
/// <param name="Standing">The connections of this content, each with how it is run.</param>
public sealed record AcceptProjectConnections(AcceptedConnectionsFile File, IReadOnlyList<(string Id, string RunsAs)> Standing, DateTimeOffset At) : WriteOp;

/// <summary>The user stopped using the file: the acceptance goes, and all they had set for its connections.</summary>
public sealed record ForgetProjectConnections(string ProjectId) : WriteOp;

/// <summary>Sets a tool of a project's connection; nothing once its file isn't accepted. <see cref="ConnectionSwitch.Ask"/> is what a tool without a row is.</summary>
public sealed record SetConnectionSwitch(KeptConnectionSwitch Kept) : WriteOp;

/// <summary>Allows a folder, or takes it back; nothing once the file isn't accepted.</summary>
public sealed record SetConnectionFolder(KeptConnectionFolder Kept, bool Allowed) : WriteOp;

/// <summary>Gives the connection to an agent, or takes it away. Nothing once the project's file isn't accepted, or the agent's project is gone.</summary>
public sealed record SetConnectionAgent(KeptConnectionAgent Kept, bool Given) : WriteOp;

/// <summary>The connection is gone: so is each agent's it was given to here.</summary>
public sealed record ForgetConnectionAgents(ConnectionRef Connection) : WriteOp;

/// <summary>The user changed how the connection is run, on the page: each agent they had given it to run as <paramref name="From"/> has it run as <paramref name="To"/>.</summary>
public sealed record CarryConnectionAgents(ConnectionRef Connection, string From, string To) : WriteOp;

/// <summary>No thread allows a tool of <paramref name="Connection"/> any more: it is another program under the same id, or nothing (feature 0040, AC-21).</summary>
public sealed record ForgetConnectionAllowances(ConnectionRef Connection) : WriteOp;
