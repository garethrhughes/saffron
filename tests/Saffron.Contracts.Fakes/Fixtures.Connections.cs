using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>Settings, Connections (feature 0040): the frame's MCP server view, and the states the frame doesn't draw.</summary>
public static partial class Fixtures
{
    /// <summary>docs/design/Connections.dc.html, the MCP server view: one server that runs, with its value, five tools and three agents.</summary>
    public const string Connections = "Connections";

    /// <summary>No connection yet.</summary>
    public const string ConnectionsEmpty = "connections-empty";

    /// <summary>One needs a value, with the field for it open.</summary>
    public const string ConnectionsValue = "connections-value";

    /// <summary>One can't be used, and says why.</summary>
    public const string ConnectionsFailed = "connections-failed";

    /// <summary>One waits for an answer about a project's folder.</summary>
    public const string ConnectionsFolder = "connections-folder";

    /// <summary>The file has a mistake, the keychain is locked and a value is left over.</summary>
    public const string ConnectionsFileProblem = "connections-file-problem";

    /// <summary>The question before one is removed.</summary>
    public const string ConnectionsRemoving = "connections-removing";

    /// <summary>The Add form.</summary>
    public const string ConnectionsAdding = "connections-adding";

    private static readonly ConnectionRow NotesServer = new(ConnectionRef.User("squirrel-notes"), "npx", ["-y", "@squirrelnotes.app/mcp@1.4.2"], ConnectionRunState.Running)
    {
        CanEditCommand = true,
        ToolsListed = true,
        Values = [new ConnectionValueRow("NOTES_TOKEN", ConnectionValueState.Kept)],
        Tools =
        [
            ServerTool("search_memory", "Finds memories by what they say.", ConnectionSwitch.Allow),
            ServerTool("get_note", "Reads one note.", ConnectionSwitch.Allow),
            ServerTool("remember_memory", "Saves a memory.", ConnectionSwitch.Ask),
            ServerTool("update_note", "Changes a note. The text it had is kept as an earlier version.", ConnectionSwitch.Ask),
            ServerTool("share_note", "Makes a link that anyone can read a note by.", ConnectionSwitch.Off),
        ],
        Agents = [HomeAgent("architect"), HomeAgent("technical-writer"), HomeAgent("reader")],
    };

    private static ConnectionToolRow ServerTool(string name, string description, ConnectionSwitch choice) => new(name, name, description, choice, IsOffered: true) { Definition = name };

    private static ConnectionAgentRef HomeAgent(string name) => new(ConnectionAgentRoot.Home, name);

    private static FakeWorld? WithConnections(string name, TimeProvider? time)
    {
        ConnectionsState? state = name switch
        {
            Connections or ConnectionsRemoving or ConnectionsAdding => FakeConnectionSettings.State(NotesServer),
            ConnectionsEmpty => FakeConnectionSettings.Empty(),
            ConnectionsValue => FakeConnectionSettings.State(NotesServer with
            {
                State = ConnectionRunState.NeedsValue,
                Values = [new ConnectionValueRow("NOTES_TOKEN", ConnectionValueState.Missing)],
                Tools = [],
                ToolsListed = false,
                Agents = [],
            }),
            ConnectionsFailed => FakeConnectionSettings.State(NotesServer with
            {
                State = ConnectionRunState.Failed,
                Problem = "It ended before it said what tools it has.",
                Tools = [],
                ToolsListed = false,
            }),
            ConnectionsFolder => FakeConnectionSettings.State(NotesServer with
            {
                Arguments = ["--root", "/home/me/code/orchard"],
                State = ConnectionRunState.NeedsAnswer,
                FoldersToAllow = [new ConnectionFolder("/home/me/code/orchard", "/home/me/code/orchard")],
            }),
            ConnectionsFileProblem => Broken(FakeConnectionSettings.State(NotesServer)),
            _ => null,
        };
        if (state is null)
        {
            return null;
        }

        FakeWorld world = Connected(time, FixtureScreen.Connections);
        world.Connections.Publish(state);
        return world;
    }

    private static ConnectionsState Broken(ConnectionsState state) => state with
    {
        Groups = [state.Groups[0] with { Problems = [new ConnectionFileProblem("mail", 14, "\"comand\" is not a field of a connection.")] }],
        Leftovers = [new ConnectionLeftover(ConnectionRef.User("mail"), "MAIL_PASSWORD")],
        Keychain = SecretStoreProblem.Locked,
    };
}
