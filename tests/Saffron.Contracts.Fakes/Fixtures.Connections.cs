using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>Settings, Connections (feature 0040): the frame's MCP server view, and the states the frame doesn't draw.</summary>
public static partial class Fixtures
{
    /// <summary>docs/design/ConnectionsServers.dc.html: every state of the list, a server that runs with its value, four tools and two agents, and two things left over.</summary>
    public const string ConnectionsServers = "ConnectionsServers";

    /// <summary>What is left over, open.</summary>
    public const string ConnectionsLeft = "connections-left";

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

    /// <summary>A project's file waits: it fetches a package whose version isn't fixed (AC-18 to AC-20).</summary>
    public const string ConnectionsQuestion = "connections-question";

    /// <summary>One whose command says nothing of what it runs, with letters that look like others, too close to one of the user's.</summary>
    public const string ConnectionsQuestionUnclear = "connections-question-unclear";

    /// <summary>A file that was accepted and changed since.</summary>
    public const string ConnectionsQuestionChanged = "connections-question-changed";

    /// <summary>An accepted project's connection, beside the user's own of the same name.</summary>
    public const string ConnectionsProject = "connections-project";

    /// <summary>Issue #86: the Add form with a whole command line in Command, and its parts offered.</summary>
    public const string ConnectionsLine = "connections-line";

    /// <summary>The same with a setting that was recognised in Arguments and waits for an answer.</summary>
    public const string ConnectionsSetting = "connections-setting";

    /// <summary>One whose program wasn't found, with the one that could be used.</summary>
    public const string ConnectionsMissing = "connections-missing";

    /// <summary>One with settings that stand in the file as plain text.</summary>
    public const string ConnectionsPlain = "connections-plain";

    /// <summary>A web server (feature 0042): its address, a key that is kept, and one that was entered for another address of its site.</summary>
    public const string ConnectionsWeb = "connections-web";

    /// <summary>The Add form for a web server, with its address and a key typed.</summary>
    public const string ConnectionsAddingWeb = "connections-adding-web";

    /// <summary>A project's file that asks for a web server and a key for it, and whose name has letters that look like others.</summary>
    public const string ConnectionsQuestionWeb = "connections-question-web";

    /// <summary>Import a config: a row of each kind, out of a folder agents can write in.</summary>
    public const string ConnectionsImport = "connections-import";

    /// <summary>A web server that wants a sign-in, before the user pressed anything (feature 0043).</summary>
    public const string ConnectionsSignInNeeded = "connections-sign-in-needed";

    /// <summary>The same, and once the user asks, the server takes its time to answer: for the drive, which looks at what a double click does then.</summary>
    public const string ConnectionsSignInSlow = "connections-sign-in-slow";

    /// <summary>The user is in their browser.</summary>
    public const string ConnectionsSignInWaiting = "connections-sign-in-waiting";

    /// <summary>Signed in, with an older access that may still count.</summary>
    public const string ConnectionsSignInSignedIn = "connections-sign-in-signed-in";

    /// <summary>The access is no good any more, and something is left of two connections that are gone.</summary>
    public const string ConnectionsSignInAgain = "connections-sign-in-again";

    /// <summary>The last sign-in ended without one.</summary>
    public const string ConnectionsSignInEnded = "connections-sign-in-ended";

    /// <summary>What is asked before the browser opens.</summary>
    public const string ConnectionsSignInDialog = "connections-sign-in-dialog";

    /// <summary>The same for a project's connection, with all it can have to say.</summary>
    public const string ConnectionsSignInDialogAll = "connections-sign-in-dialog-all";

    /// <summary>The same with the longest a service can choose: hosts of 253 characters and a port, and addresses of 2,048.</summary>
    public const string ConnectionsSignInDialogLongest = "connections-sign-in-dialog-longest";

    /// <summary>The field for the user's own client id.</summary>
    public const string ConnectionsSignInClientId = "connections-sign-in-client-id";

    /// <summary>What the last two of the Add form are given. Both are made up.</summary>
    public const string WebAddress = "https://docs.example.com/mcp";
    public const string TypedKey = "made-up-for-the-fixture";

    /// <summary>What is pasted for the two of the Add form. The value is made up.</summary>
    public const string PastedLine = "npx -y @squirrelnotes.app/mcp-embeddings --root '/home/me/my notes'";
    public const string PastedSettings = "--stdio\nNOTES_TOKEN=made-up-for-the-fixture";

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

    private static readonly ConnectionRow DocsServer = new(ConnectionRef.User("docs"), string.Empty, [], ConnectionRunState.Running)
    {
        Web = FakeConnectionSettings.WebOf(WebAddress),
        CanEditCommand = true,
        ToolsListed = true,
        Values = [new ConnectionValueRow("Authorization", ConnectionValueState.Kept), new ConnectionValueRow("X-Workspace", ConnectionValueState.ForAnotherCommand) { EnteredFor = "https://docs.example.com/old" }],
        Tools = [ServerTool("search_docs", "Finds pages by what they say.", ConnectionSwitch.Allow), ServerTool("read_page", "Reads one page.", ConnectionSwitch.Ask)],
        Agents = [HomeAgent("architect")],
    };

    /// <summary>1,204 characters, as the frame counts them.</summary>
    private static readonly string EditNote = "Change one exact piece of a note, without rewriting the rest. The text to replace has to occur exactly once in the note, and "
        .PadRight(1_203, 'x').Replace("xxxxxxxxxx", "is found. ", StringComparison.Ordinal) + ".";

    // The frame's second project is "fragile", under "website"; Saffron lists projects by their names.
    private static ConnectionsState OfTheFrame => FakeConnectionSettings.WithProject(
        FakeConnectionSettings.WithProject(
            FakeConnectionSettings.State(
                DocsServer with { Ref = ConnectionRef.User("context7"), Web = FakeConnectionSettings.WebOf("https://mcp.example.com/context7"), Values = [] },
                DocsServer with { Ref = ConnectionRef.User("linear"), Web = FakeConnectionSettings.WebOf("https://mcp.linear.app/mcp"), State = ConnectionRunState.NotRunning, ToolsListed = false, Tools = [], Values = [], Agents = [], SignIn = SignInRows.All["needed"] },
                new ConnectionRow(ConnectionRef.User("notes"), "npx", ["-y", "@squirrelnotes.app/mcp"], ConnectionRunState.Running)
                {
                    CanEditCommand = true,
                    ToolsListed = true,
                    Values = [new ConnectionValueRow("NOTES_API_KEY", ConnectionValueState.Kept)],
                    Tools =
                    [
                        ServerTool("search_memory", "Search long-term memories by words and meaning.", ConnectionSwitch.Allow),
                        ServerTool("get_note", "Get one note with its whole text.", ConnectionSwitch.Allow),
                        ServerTool("edit_note", EditNote, ConnectionSwitch.Ask),
                        ServerTool("delete_note", "Move a note to Trash.", ConnectionSwitch.Off),
                    ],
                    Agents = [ConnectionAgentRef.Assistant, HomeAgent("developer")],
                },
                new ConnectionRow(ConnectionRef.User("semgrep"), "semgrep", ["mcp"], ConnectionRunState.Failed)
                {
                    CanEditCommand = true,
                    Problem = "Its program wasn't found, or can't be run.",
                    ShortProblem = "its program wasn't found, or can't be run",
                }),
            FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Waiting) { Question = FetchesOrchard }, FetchesOrchard.Digest, "p1", "website")),
        FakeConnectionSettings.ProjectGroup(
            new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }, "d9", "p2", "workshop",
            new ConnectionRow(new ConnectionRef("p2", "metrics"), "metrics-mcp", [], ConnectionRunState.NotRunning))) with
    {
        Leftovers = [new ConnectionLeftover(new ConnectionRef("p1", "docs"), "OLD_TOKEN") { ProjectName = "website" }],
        SignInsLeft = [new ConnectionSignInLeft(ConnectionRef.User("linear-old"), IsKept: true) { MayCountAt = new ConnectionSite("linear.app") }],
    };

    private static ConnectionToolRow ServerTool(string name, string description, ConnectionSwitch choice) => new(name, name, description, choice, IsOffered: true) { Definition = name };

    private static ConnectionAgentRef HomeAgent(string name) => new(ConnectionAgentRoot.Home, name);

    private static FakeWorld? WithConnections(string name, TimeProvider? time)
    {
        ConnectionsState? state = name switch
        {
            ConnectionsServers or ConnectionsLeft => OfTheFrame,
            ConnectionsRemoving or ConnectionsAdding or ConnectionsLine or ConnectionsSetting or ConnectionsAddingWeb or ConnectionsImport => FakeConnectionSettings.State(NotesServer),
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
                ShortProblem = "it stopped",
                Tools = [],
                ToolsListed = false,
            }),
            ConnectionsMissing => FakeConnectionSettings.State(NotesServer with
            {
                State = ConnectionRunState.Failed,
                Problem = "Its program wasn't found, or can't be run.",
                ShortProblem = "its program wasn't found, or can't be run",
                MissingProgram = new ConnectionMissingProgram(IsNameOnly: true, "/home/me/.asdf/shims/npx"),
                Tools = [],
                ToolsListed = false,
            }),
            ConnectionsPlain => FakeConnectionSettings.State(NotesServer with
            {
                Arguments = [.. NotesServer.Arguments, "NOTES_API_KEY=made-up-for-the-fixture", "NOTES_MODEL=small", "UV_CACHE_DIR=/tmp/uv"],
                State = ConnectionRunState.NotRunning,
            }),
            ConnectionsFolder => FakeConnectionSettings.State(NotesServer with
            {
                Arguments = ["--root", "/home/me/code/orchard"],
                State = ConnectionRunState.NeedsAnswer,
                ShortProblem = "it is given a project folder you haven't allowed",
                FoldersToAllow = [new ConnectionFolder("/home/me/code/orchard", "/home/me/code/orchard")],
            }),
            ConnectionsFileProblem => Broken(FakeConnectionSettings.State(NotesServer)),
            ConnectionsWeb => FakeConnectionSettings.State(DocsServer, NotesServer),
            ConnectionsSignInNeeded or ConnectionsSignInSlow => SignsIn("needed"),
            ConnectionsSignInWaiting => SignsIn("waiting"),
            ConnectionsSignInSignedIn => FakeConnectionSettings.State(DocsServer with { Values = [], SignIn = SignInRows.All["signed in"] with { MayCountAt = SignInRows.Service } }, NotesServer),
            ConnectionsSignInAgain => SignsIn("again") with { SignInsLeft = SignInRows.Left },
            ConnectionsSignInEnded => SignsIn("ended"),
            ConnectionsSignInDialog => SignsIn("asking"),
            ConnectionsSignInDialogAll => SignsInProject(SignInRows.LongQuestion, "orchard-docs"),
            ConnectionsSignInDialogLongest => SignsInProject(LongestSignInQuestion, LongestConnection),
            ConnectionsSignInClientId => SignsIn("asking for an id"),
            ConnectionsQuestion => Asks(FetchesOrchard),
            ConnectionsQuestionWeb => Asks(WebOrchard),
            ConnectionsQuestionUnclear => Asks(UnclearOrchard),
            ConnectionsQuestionChanged => Asks(ChangedOrchard),
            ConnectionsProject => FakeConnectionSettings.WithProject(
                FakeConnectionSettings.State(NotesServer),
                FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }, name: "orchard", rows: OrchardServer)),
            _ => null,
        };
        if (state is null)
        {
            return null;
        }

        FakeWorld world = Connected(time, FixtureScreen.Connections);
        world.Connections.Publish(state);
        if (name == ConnectionsSignInSlow)
        {
            world.SignIn.Next = null;
        }

        world.Import.Next = new ConnectionImportRead(ImportListOfAgents);
        world.Connections.LastCommit = (_, digest) => Task.FromResult(new LastCommitAnswer(digest, name == ConnectionsQuestion ? CommittedContent.Same : CommittedContent.Different));
        return world;
    }

    private static ConnectionsState SignsIn(string how) => FakeConnectionSettings.State(SignsInServer(how), NotesServer);

    /// <summary>What <see cref="ConnectionsSignInDialogLongest"/> asks.</summary>
    public static ConnectionSignInQuestion LongestSignInQuestion { get; } = SignInRows.LongQuestion with
    {
        Server = LongestSite('m'),
        Service = LongestSite('w'),
        ServiceAddress = LongestAddress('b'),
        Page = LongestSite('m'),
        LastService = LongestSite('w'),
        LastServiceAddress = LongestAddress('d'),
        ForAllOf = LongestAddress('e'),
        ProjectName = new string('W', 255),
    };

    /// <summary>The connection it is about: its name is the project author's too.</summary>
    public static string LongestConnection { get; } = new('W', 64);

    private static ConnectionSite LongestSite(char of) =>
        new($"{string.Join('.', new string(of, 63), new string(of, 63), new string(of, 63), new string(of, 61))}:65535") { ReadableHost = new string('\u0430', 250) };

    private static string LongestAddress(char of) => $"https://accounts.example.com/{new string(of, 2_019)}";

    private static ConnectionsState SignsInProject(ConnectionSignInQuestion question, string connection) => FakeConnectionSettings.WithProject(
        FakeConnectionSettings.State(NotesServer),
        FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }, name: question.ProjectName!, rows: SignsInServer("needed") with
        {
            Ref = new ConnectionRef("p1", connection),
            SignIn = SignInRows.All["needed"] with { Attempt = new ConnectionSignInAttempt(ConnectionSignInStep.Asking, question) },
        }));

    private static ConnectionRow SignsInServer(string how) => DocsServer with { State = ConnectionRunState.NotRunning, ToolsListed = false, Tools = [], Values = [], SignIn = SignInRows.All[how] };

    private static ConnectionsState Asks(ConnectionQuestion question) => FakeConnectionSettings.WithProject(
        FakeConnectionSettings.State(NotesServer),
        FakeConnectionSettings.ProjectGroup(new ProjectConnectionsFile(ProjectFileState.Waiting) { Question = question, HasAcceptance = question.IsChanged }, question.Digest, name: "orchard"));

    private static readonly ConnectionQuestion FetchesOrchard = new("d1",
    [
        new ProposedConnection("orchard-db", "npx", ["-y", "@orchard/database-mcp", "--read-only"])
        {
            Values = ["ORCHARD_TOKEN"],
            IsBareName = true,
            FoundAt = "/usr/bin/npx",
            Code = new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["@orchard/database-mcp"] },
        },
    ])
    { Characters = 214, Lines = 9 };

    private static readonly ConnectionQuestion WebOrchard = new("d4",
    [
        new ProposedConnection("orchard-docs", string.Empty, [])
        {
            Web = FakeConnectionSettings.WebOf("https://xn--orchrd-3ve.example.com/mcp") with { ReadableHost = "orch\u0430rd.example.com" },
            Values = ["Authorization"],
            Letters = [new ProposedLetter(0, "\u0430", "U+0430")],
        },
    ])
    { Characters = 158, Lines = 6 };

    private static readonly ConnectionQuestion UnclearOrchard = new("d2",
    [
        new ProposedConnection("squirrel-n0tes", "./tools/start.sh", ["--profile", "аdmin"])
        {
            Code = new ConnectionCode(),
            Letters = [new ProposedLetter(2, "а", "U+0430")],
            Likeness = ConnectionLikeness.Similar,
            LikeId = "squirrel-notes",
        },
    ])
    { Characters = 131, Lines = 5 };

    private static readonly ConnectionQuestion ChangedOrchard = new("d3",
    [
        new ProposedConnection("orchard-db", "npx", ["-y", "@orchard/database-mcp@2.0.1", "--allow-writes"])
        {
            Values = ["ORCHARD_TOKEN"],
            IsBareName = true,
            FoundAt = "/usr/bin/npx",
            Change = ProposedChange.Changed,
            Before = new ProposedBefore("npx", ["-y", "@orchard/database-mcp@1.9.0", "--read-only"], ["ORCHARD_TOKEN"]),
            HasKeptValues = true,
            Code = new ConnectionCode { CannotTell = false, Fetches = true, Packages = ["@orchard/database-mcp@2.0.1"], IsFixed = true },
        },
    ])
    { Characters = 220, Lines = 9, IsChanged = true, Removed = ["orchard-mail"] };

    private static readonly ConnectionRow OrchardServer = NotesServer with
    {
        Ref = new ConnectionRef("p1", "squirrel-notes"),
        State = ConnectionRunState.NotRunning,
        CanEditCommand = false,
        Values = [new ConnectionValueRow("NOTES_TOKEN", ConnectionValueState.ForAnotherCommand)],
        Tools = [ServerTool("search_memory", "Finds memories by what they say.", ConnectionSwitch.Ask), ServerTool("share_note", "Makes a link that anyone can read a note by.", ConnectionSwitch.Off)],
        Agents = [new ConnectionAgentRef(ConnectionAgentRoot.Project, "builder") { ProjectId = "p1" }],
    };

    private static ConnectionsState Broken(ConnectionsState state) => state with
    {
        Groups = [state.Groups[0] with { Problems = [new ConnectionFileProblem("mail", 14, "\"comand\" is not a field of a connection.")] }],
        Leftovers = [new ConnectionLeftover(ConnectionRef.User("mail"), "MAIL_PASSWORD")],
        Keychain = SecretStoreProblem.Locked,
    };
}
