using Saffron.Contracts.Common;

namespace Saffron.Contracts.Connections;

/// <summary>
/// The Connections page's side of the engine (feature 0040): the connections as they are, and the only way the UI changes one. Nothing here
/// gives a value back, nor how long one is. Every change that reads the file carries the <see cref="ConnectionGroup.Version"/> the page showed, or the
/// <see cref="ConnectionChange.Version"/> of Saffron's own change since; when the file is another by then nothing is written, and the next state
/// shows it as it is.
/// A project's connection is changed here too, once its file is accepted (<see cref="IProjectConnections"/>): its tools, agents, folders and the
/// values it lists. All of that is kept by Saffron and never written into the project's file. What only the file says, its command, its
/// values' names and that it is there, gives <see cref="ConnectionChangeOutcome.NotAccepted"/>.
/// </summary>
public interface IConnectionSettings
{
    /// <summary>
    /// The whole state, at once and each time something of it changes. Looking starts no server, reads no value and shows no prompt of the
    /// keychain's: it is asked only whether a value is there.
    /// </summary>
    IAsyncEnumerable<ConnectionsState> ObserveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Adds a connection of the user's and, once it is written, starts its server so that its tools can be listed. Returns without waiting
    /// for the server: the state says how it goes. No agent has the connection until <see cref="SetAgentAsync"/>.
    /// </summary>
    /// <param name="version">Of the user's own group.</param>
    /// <param name="values">
    /// What its server is given from its first start on (issue #86, AC-44, AC-45). Each is in the keychain before the connection is in the file, where only
    /// its name goes. May show the keychain's prompt, once. All or nothing: when one can't be kept, or the file isn't written, those kept go again
    /// (<see cref="ConnectionChange.LeavesValue"/>), and nothing is added or started.
    /// </param>
    Task<ConnectionChange> AddAsync(string version, string id, string command, IReadOnlyList<string> arguments, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken);

    /// <summary>
    /// The same for a web server (feature 0042): as <see cref="AddAsync"/>, but that it is contacted and not started.
    /// </summary>
    /// <param name="address">As typed. Refused with the reason, as <see cref="CheckAddressAsync"/> gives it.</param>
    /// <param name="values">The headers it is sent with each request, each by its name. A key typed for <c>Authorization</c> becomes what <see cref="HeaderValue.OfTyped"/> says. None for an address over http.</param>
    Task<ConnectionChange> AddWebAsync(string version, string id, string address, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken);

    /// <summary>The address Saffron would store and contact for <paramref name="text"/>, or which part of it can't be. Contacts nothing and looks nothing up.</summary>
    Task<ConnectionAddressCheck> CheckAddressAsync(string text, CancellationToken cancellationToken);

    /// <summary>
    /// How much of the beginning of <paramref name="text"/> is the path of a file that is there (issue #86, AC-33): the longest that ends at a space, a tab or its
    /// end. 0 when none is, or it doesn't begin with a '/'. The text is not logged, and has no setting in it: the page takes those out first.
    /// </summary>
    Task<int> ProgramLengthAsync(string text, CancellationToken cancellationToken);

    /// <summary>
    /// Start and Restart: ends the server if one runs, and starts it. Returns once the old one is gone, without waiting for the new one. With
    /// a call running and <paramref name="cutOffCalls"/> false nothing is done: <see cref="ConnectionChangeOutcome.CallsRunning"/>.
    /// May show the keychain's prompt. It writes nothing, and carries the version all the same: what starts is what the user looked at.
    /// </summary>
    Task<ConnectionChange> RestartAsync(string version, ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the connection out of the file, ends its server whatever runs in it, and deletes its values, what Saffron keeps of its tools, and
    /// the threads' allowances for them. A value that can't be deleted gives <see cref="ConnectionChangeOutcome.ValueNotDeleted"/>, with the
    /// rest done, and is in <see cref="ConnectionsState.Leftovers"/> until it is. The page asks the user first.
    /// </summary>
    Task<ConnectionChange> RemoveAsync(string version, ConnectionRef connection, CancellationToken cancellationToken);

    /// <summary>
    /// Sets a tool, by <see cref="ConnectionToolRow.Tool"/>. It counts from the next call, in running threads too. Allow is for the tool as the
    /// page showed it: described in another way at a call, or when nobody had seen it described, that call asks first.
    /// </summary>
    /// <param name="definition"><see cref="ConnectionToolRow.Definition"/> of the row the user looked at, null included.</param>
    Task<ConnectionChange> SetToolAsync(string version, ConnectionRef connection, string tool, ConnectionSwitch choice, string? definition, CancellationToken cancellationToken);

    /// <summary>
    /// Runs the connection by another command, with its tools' switches and its agents as they were. It is another program all the same: each tool on Allow
    /// asks once before that counts again, the values wait for <see cref="UseKeptValuesAsync"/> or new ones, and a project's folder has to be
    /// allowed again. The server takes no further call and ends when none runs; none is started. Only while <see cref="ConnectionRow.CanEditCommand"/>.
    /// </summary>
    /// <param name="values">Of names it doesn't list yet, for the new command: as for <see cref="AddAsync"/>, but for the start.</param>
    Task<ConnectionChange> SetCommandAsync(string version, ConnectionRef connection, string command, IReadOnlyList<string> arguments, IReadOnlyList<ConnectionNewValue> values, CancellationToken cancellationToken);

    /// <summary>
    /// Gives a web server of the user's another address, with its tools' switches and its agents as they were. Each tool on Allow asks once before that counts
    /// again, and none of its keys is sent there: at the same scheme, host and port they wait for <see cref="UseKeptValuesAsync"/>, and elsewhere for new ones
    /// (<see cref="ConnectionValueState"/>). The session with the old address ends as <see cref="SetCommandAsync"/> says, and nothing is contacted.
    /// </summary>
    Task<ConnectionChange> SetAddressAsync(string version, ConnectionRef connection, string address, CancellationToken cancellationToken);

    /// <summary>
    /// Takes settings out of the arguments of a connection of the user's and keeps their values in the keychain, under their names (issue #86, AC-51). The
    /// values are read from the file here: none is handed over. As for any changed command, the values it has already wait for <see cref="UseKeptValuesAsync"/>, a
    /// tool on Allow asks once, and a project's folder has to be allowed again. All or nothing, as for <see cref="AddAsync"/>. None is started.
    /// </summary>
    Task<ConnectionChange> MoveSettingsAsync(string version, ConnectionRef connection, IReadOnlyList<ConnectionSettingPlace> settings, CancellationToken cancellationToken);

    /// <summary>Gives the connection to an agent, or takes it away. It counts from the next call, in running threads too.</summary>
    Task<ConnectionChange> SetAgentAsync(string version, ConnectionRef connection, ConnectionAgentRef agent, bool given, CancellationToken cancellationToken);

    /// <summary>
    /// Lets the server be given one folder agents can change, by <see cref="ConnectionFolder.Path"/>, and starts it. Only a folder that is in
    /// the connection's <see cref="ConnectionRow.FoldersToAllow"/> now can be; the page shows <see cref="ConnectionWords.FolderRisk"/> first.
    /// </summary>
    Task<ConnectionChange> AllowFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken);

    /// <summary>Takes back one of the connection's <see cref="ConnectionRow.AllowedFolders"/>, by its path, and ends at once a server that was started with it.</summary>
    Task<ConnectionChange> TakeBackFolderAsync(string version, ConnectionRef connection, string folder, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps a value in the keychain and nowhere else, in place of one that is there. A name the connection doesn't list yet is added to it, once the
    /// keychain has the value. A server with the old value takes no further call and ends when none runs; the next use starts it with the new one.
    /// May show the keychain's prompt. Cancelled while the keychain is asked, the value may have been replaced all the same.
    /// </summary>
    Task<ConnectionChange> SaveValueAsync(string version, ConnectionRef connection, string name, SecretText value, CancellationToken cancellationToken);

    /// <summary>
    /// The user's word that the values in <see cref="ConnectionValueState.ForAnotherCommand"/> may be given to the connection as it runs now.
    /// </summary>
    Task<ConnectionChange> UseKeptValuesAsync(string version, ConnectionRef connection, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a value from the keychain, a connection's or one of <see cref="ConnectionsState.Leftovers"/>, and ends at once a server that has it.
    /// The connection goes on listing the name, so it needs a value again. May show the keychain's prompt.
    /// </summary>
    Task<ConnectionChange> DeleteValueAsync(ConnectionRef connection, string name, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the name out of the connection, and then does as <see cref="DeleteValueAsync"/>. When the file can't be written the value stays; when the value
    /// can't be deleted it is in <see cref="ConnectionsState.Leftovers"/>.
    /// </summary>
    Task<ConnectionChange> RemoveValueNameAsync(string version, ConnectionRef connection, string name, CancellationToken cancellationToken);

    /// <summary>Asks the keychain anew which values are there. <paramref name="mayPrompt"/>, on the user's press only, lets it ask to be unlocked.</summary>
    Task LookAgainAsync(bool mayPrompt, CancellationToken cancellationToken);
}

/// <summary>One connection: the user's own, or one a project's file brings. Two of the same id are two connections.</summary>
/// <param name="ProjectId">The project's stored id; null for the user's own.</param>
public sealed record ConnectionRef(string? ProjectId, string Id)
{
    public bool IsUsers => ProjectId is null;

    /// <summary>One of the user's own.</summary>
    public static ConnectionRef User(string id) => new(null, id);

    /// <summary>Nothing of the user's.</summary>
    public override string ToString() => nameof(ConnectionRef);
}

/// <summary>A value that goes to the keychain together with a connection's command.</summary>
/// <param name="Name">By the rule for one (<see cref="ConnectionValueNames"/>), and not listed by the connection yet.</param>
public sealed record ConnectionNewValue(string Name, SecretText Value)
{
    public override string ToString() => nameof(ConnectionNewValue);
}

/// <summary>A setting among a connection's arguments, as <see cref="CommandSettings"/> found it.</summary>
/// <param name="Argument"><see cref="CommandSetting.Place"/>.</param>
public sealed record ConnectionSettingPlace(int Argument, string Name)
{
    public override string ToString() => nameof(ConnectionSettingPlace);
}

/// <param name="Groups">The user's own first, always there; then one for each project with a file.</param>
/// <param name="Leftovers">Values that are kept and belong to no connection any more, or could not be deleted: listed until they are.</param>
/// <param name="Keychain">Why the keychain can't be asked now; <see cref="SecretStoreProblem.None"/> when it can, or when nothing had to be asked.</param>
public sealed record ConnectionsState(IReadOnlyList<ConnectionGroup> Groups, IReadOnlyList<ConnectionLeftover> Leftovers, SecretStoreProblem Keychain)
{
    /// <summary>False where Saffron can start no server on this system. Everything can be changed all the same, and no connection runs.</summary>
    public bool CanRun { get; init; } = true;

    /// <summary>What is left of sign-ins of connections that are gone, or couldn't be deleted (feature 0043).</summary>
    public IReadOnlyList<ConnectionSignInLeft> SignInsLeft { get; init; } = [];

    /// <summary>Every project there is, with a connections file or without: its agents can be given a connection.</summary>
    public IReadOnlyList<ConnectionProject> Projects { get; init; } = [];
}

/// <param name="Id">The project's stored id.</param>
/// <param name="Name">As drawn.</param>
public sealed record ConnectionProject(string Id, string Name);

/// <summary>One file's connections.</summary>
/// <param name="ProjectId">Null for the user's own file.</param>
/// <param name="ShownPath">The file as the page names it, such as <c>~/.saffron/connections.yml</c>.</param>
/// <param name="Path">The file's full path, for "Open the file"; null when there is no home folder.</param>
/// <param name="Version">Which content this is; opaque. Every change names it.</param>
/// <param name="Problems">Why the file, or one connection in it, can't be used. While there is one, nothing here can be changed.</param>
public sealed record ConnectionGroup(string? ProjectId, string ShownPath, string? Path, string Version, IReadOnlyList<ConnectionRow> Connections, IReadOnlyList<ConnectionFileProblem> Problems)
{
    /// <summary>The project's name as drawn; null for the user's own.</summary>
    public string? ProjectName { get; init; }

    /// <summary>How the project's file stands, and what the user is asked about it; null for the user's own.</summary>
    public ProjectConnectionsFile? File { get; init; }

    /// <summary>
    /// Whether the user can change anything here now: for their own file, that it has no mistake and is not where agents can write; for a project's,
    /// that they accepted what it holds. Saffron never writes a project's file: what the user sets for its connections is Saffron's own to keep.
    /// </summary>
    public bool CanChange => Problems.Count == 0 && File is null or { State: ProjectFileState.Accepted };
}

/// <param name="Id">The connection; null when it is the whole file, or the connection's own name is what is wrong.</param>
/// <param name="Line">Counted from 1; null when there is none.</param>
public sealed record ConnectionFileProblem(string? Id, int? Line, string Reason);

/// <summary>Where a connection stands.</summary>
public enum ConnectionRunState
{
    NotRunning,
    Starting,
    Running,

    /// <summary>A value is missing, was entered for another command, or can't be asked for (<see cref="ConnectionRow.Values"/>).</summary>
    NeedsValue,

    /// <summary>The user has something to answer: <see cref="ConnectionRow.FoldersToAllow"/>.</summary>
    NeedsAnswer,

    /// <summary>It was tried and can't be used, or stopped by itself; <see cref="ConnectionRow.Problem"/> says why. Start tries again.</summary>
    Failed,
}

/// <summary>A connection as it is now. Every text to draw is from a file or a server: hidden characters are drawn as codes already.</summary>
/// <param name="Command">As drawn.</param>
/// <param name="Arguments">Each as drawn.</param>
public sealed record ConnectionRow(ConnectionRef Ref, string Command, IReadOnlyList<string> Arguments, ConnectionRunState State)
{
    /// <summary>For a web server, where it is; then <see cref="Command"/> is empty. Null for one Saffron runs.</summary>
    public ConnectionWebRow? Web { get; init; }

    /// <summary>For a web server, how signing in to it stands (feature 0043); null for one Saffron runs.</summary>
    public ConnectionSignInRow? SignIn { get; init; }

    /// <summary>Why it is in its state, as a sentence; null when there is nothing to say.</summary>
    public string? Problem { get; init; }

    /// <summary>
    /// <see cref="Problem"/> as a clause for the list, without a capital or a full stop (feature 0047, H-S19): one of Saffron's own for the code, never the server's words, a
    /// path, an address or a value.
    /// </summary>
    public string? ShortProblem { get; init; }

    /// <summary>The code of <see cref="Problem"/>.</summary>
    public string? ProblemCode { get; init; }

    /// <summary>For a connection whose program wasn't found: what was looked for, and what could be used in its place. Null for any other.</summary>
    public ConnectionMissingProgram? MissingProgram { get; init; }

    /// <summary>
    /// <see cref="Command"/> and <see cref="Arguments"/> are the file's own text, with nothing hidden in them, so what the user makes of them can be given
    /// to <see cref="IConnectionSettings.SetCommandAsync"/>. When false they are changed in the file.
    /// </summary>
    public bool CanEditCommand { get; init; }

    /// <summary>How many calls run or wait in its server now: Restart and Remove would cut them off.</summary>
    public int CallsRunning { get; init; }

    /// <summary>Whether its server has listed its tools since Saffron started, run as it is now.</summary>
    public bool ToolsListed { get; init; }

    /// <summary>The tools the server last listed, then those the file names that it did not.</summary>
    public IReadOnlyList<ConnectionToolRow> Tools { get; init; } = [];

    /// <summary>How many of the server's tools can't be used and aren't listed.</summary>
    public int ToolsLeftOut { get; init; }

    /// <summary>The server had more tools than Saffron asks for.</summary>
    public bool HasMoreTools { get; init; }

    /// <summary>The agents that have it.</summary>
    public IReadOnlyList<ConnectionAgentRef> Agents { get; init; } = [];

    public IReadOnlyList<ConnectionValueRow> Values { get; init; } = [];

    /// <summary>The folders its last start was refused for, each of which the user can allow. Empty when there is nothing to offer.</summary>
    public IReadOnlyList<ConnectionFolder> FoldersToAllow { get; init; } = [];

    /// <summary>The folders the user allowed.</summary>
    public IReadOnlyList<ConnectionFolder> AllowedFolders { get; init; } = [];
}

/// <param name="Web">What the text is the address of; null when it can't be used.</param>
/// <param name="Refused">Then why, as a sentence that names the part and repeats nothing of it.</param>
public sealed record ConnectionAddressCheck(ConnectionWebRow? Web, string? Refused);

/// <summary>A web server's address, as Saffron stores, shows and contacts it (feature 0042, AC-2): one text, in ASCII.</summary>
/// <param name="Address">All of it.</param>
/// <param name="Host">In ASCII.</param>
public sealed record ConnectionWebRow(string Address, string Host)
{
    /// <summary>The host as it reads, when that isn't <see cref="Host"/>.</summary>
    public string? ReadableHost { get; init; }

    /// <summary>It is on this computer: whatever program listens on that port gets the calls.</summary>
    public bool IsThisComputer { get; init; }

    /// <summary>False for http, which has no key.</summary>
    public bool IsEncrypted { get; init; } = true;

    public override string ToString() => nameof(ConnectionWebRow);
}

/// <param name="IsNameOnly">It was looked for in the folders of the <c>PATH</c> Saffron was started with.</param>
/// <param name="UsualPlace">
/// The full path of a program of that name in one of the folders under the user's home where version managers put them (issue #86, AC-48): to be made the command
/// if the user says so. Nothing was run to find it. Null when there is none, or agents could change it.
/// </param>
public sealed record ConnectionMissingProgram(bool IsNameOnly, string? UsualPlace)
{
    public override string ToString() => nameof(ConnectionMissingProgram);
}

/// <summary>What the user set a connection's tool to (feature 0039, "The file"). <see cref="Ask"/> is the default, whatever the server says (ADR 0083, point 3).</summary>
public enum ConnectionSwitch
{
    Ask,
    Off,
    Allow,
}

/// <param name="Tool">The server's own name: to give back, never to draw.</param>
/// <param name="Shown">The name as drawn.</param>
/// <param name="Description">The server's words, as drawn; empty when it gave none or the tool is not offered.</param>
/// <param name="IsOffered">False for a tool the file names and the server did not list. Always true while <see cref="ConnectionRow.ToolsListed"/> is false, as nobody knows.</param>
public sealed record ConnectionToolRow(string Tool, string Shown, string Description, ConnectionSwitch Switch, bool IsOffered)
{
    /// <summary>What this row shows of the tool, to give back with a switch. Opaque; null when the server hasn't described it.</summary>
    public string? Definition { get; init; }

    /// <summary>The server's description was longer than Saffron keeps: <see cref="Description"/> ends where it was cut, and the page says so.</summary>
    public bool DescriptionIsCut { get; init; }
}

/// <summary>Where an agent that can have a connection comes from.</summary>
public enum ConnectionAgentRoot
{
    /// <summary>Saffron's own, with no agent chosen.</summary>
    Assistant,

    /// <summary>One Saffron ships.</summary>
    Saffron,

    /// <summary>One of the user's, for every project.</summary>
    Home,

    /// <summary>One a project's repository brings (<see cref="ConnectionAgentRef.ProjectId"/>). Every call it makes asks, a tool on Allow too.</summary>
    Project,
}

/// <param name="Name">Empty for the assistant.</param>
public sealed record ConnectionAgentRef(ConnectionAgentRoot Root, string Name)
{
    public static ConnectionAgentRef Assistant { get; } = new(ConnectionAgentRoot.Assistant, string.Empty);

    /// <summary>For <see cref="ConnectionAgentRoot.Project"/>, the project's stored id: another project's agent of the same name is another. Null for any other.</summary>
    public string? ProjectId { get; init; }
}

public enum ConnectionValueState
{
    /// <summary>There is none.</summary>
    Missing,

    /// <summary>There is one, and the server gets it.</summary>
    Kept,

    /// <summary>There is one, entered when the connection was run in another way: it is given only after <see cref="IConnectionSettings.UseKeptValuesAsync"/>.</summary>
    ForAnotherCommand,

    /// <summary>
    /// There is one, entered for something it can't be moved from: a web server at another scheme, host or port, another address in a project's file, or the
    /// other kind of connection (feature 0042, AC-15). It is given to nothing: the user enters one again, or deletes it.
    /// </summary>
    ForAnotherPlace,

    /// <summary>The keychain can't be asked: <see cref="ConnectionsState.Keychain"/>.</summary>
    Unknown,
}

/// <summary>A value the connection lists. Says that there is one and never anything of it.</summary>
/// <param name="Name">To give back. For a web server's header in lower case, as those names are compared without it.</param>
public sealed record ConnectionValueRow(string Name, ConnectionValueState State)
{
    /// <summary>The name as the file has it, when that isn't <see cref="Name"/>.</summary>
    public string? WrittenAs { get; init; }

    /// <summary>The name to draw.</summary>
    public string Shown => WrittenAs ?? Name;

    /// <summary>
    /// For a web server's, the whole address it was entered for when that is another than the connection's now: shown beside the new one, both whole, before
    /// <see cref="IConnectionSettings.UseKeptValuesAsync"/>.
    /// </summary>
    public string? EnteredFor { get; init; }
}

/// <summary>A value that is kept with nothing to use it: its connection is gone, or its deletion failed.</summary>
public sealed record ConnectionLeftover(ConnectionRef Connection, string Name)
{
    /// <summary>For a project's connection, the project's name as drawn, also once the project is gone; null for the user's own, or when it isn't known.</summary>
    public string? ProjectName { get; init; }
}

/// <param name="Path">To give back.</param>
/// <param name="Shown">To draw.</param>
public sealed record ConnectionFolder(string Path, string Shown);

public enum ConnectionChangeOutcome
{
    Done,

    /// <summary>The file is not the one the page showed. Nothing was done.</summary>
    FileChanged,

    /// <summary>The file has a mistake, or can't be read. Nothing was done.</summary>
    FileHasProblem,

    /// <summary>The connection is written in a form Saffron doesn't change by lines. Nothing was done; the user can in the file.</summary>
    FormNotChangeable,

    /// <summary>The file, or its folder, could not be written. Nothing was done.</summary>
    NotWritten,

    /// <summary>What was given can't be used. Nothing was done.</summary>
    NotAccepted,

    /// <summary>There is no such connection, tool, value or folder to change any more. Nothing was done.</summary>
    Gone,

    /// <summary>A call is running and would be cut off. Nothing was done.</summary>
    CallsRunning,

    /// <summary>The keychain could not be used (<see cref="ConnectionChange.Keychain"/>). The value was not kept.</summary>
    ValueNotKept,

    /// <summary>The keychain could not delete a value (<see cref="ConnectionChange.Keychain"/>), which is still there and is listed.</summary>
    ValueNotDeleted,

    /// <summary>Another sign-in is under way, and there is one at a time (<see cref="IConnectionSignIn"/>). Nothing was done.</summary>
    SignInRunning,

    /// <summary>Saffron's own database could not be written, so it did not go on: <see cref="ConnectionChange.Reason"/> says what may have been done.</summary>
    NotSaved,
}

/// <param name="Reason">Why, as a sentence; null when done, unless a connection was added and can't be started on this system (<see cref="ConnectionsState.CanRun"/>). Never holds a value.</param>
public sealed record ConnectionChange(ConnectionChangeOutcome Outcome, string? Reason = null, SecretStoreProblem Keychain = SecretStoreProblem.None)
{
    public static ConnectionChange Done { get; } = new(ConnectionChangeOutcome.Done);

    /// <summary>
    /// The file's version once this change was in it, whatever became of the rest: what the next press on the same page gives. Null when this
    /// put nothing in the file, and the version the page has is still the one to give.
    /// </summary>
    public string? Version { get; init; }

    /// <summary>A value of a change that wasn't made is in the keychain still, as it couldn't be deleted again: it is in <see cref="ConnectionsState.Leftovers"/>.</summary>
    public bool LeavesValue { get; init; }

    /// <summary>For <see cref="ConnectionChangeOutcome.FileHasProblem"/>, the line, counted from 1.</summary>
    public int? Line { get; init; }

    public bool IsDone => Outcome == ConnectionChangeOutcome.Done;

    /// <summary>The file has it: also when only Saffron's own database failed after that.</summary>
    public bool IsWritten => IsDone || Version is not null;
}

/// <summary>What the page has to say word for word. Provisional but for <see cref="FolderRisk"/>.</summary>
public static class ConnectionWords
{
    /// <summary>What an agent could do through an allowed folder, as the owner confirmed it (ADR 0083, amendment 1).</summary>
    public const string FolderRisk = "If you allow it, an agent could use this server to reach your other files or run programs as you, outside the sandbox.";

    /// <summary>A connection as Saffron names it anywhere (AC-22): a project's says whose it is.</summary>
    /// <param name="connection">Its id as drawn.</param>
    /// <param name="projectName">As drawn; null for the user's own.</param>
    public static string Named(string connection, string? projectName) => projectName is null ? connection : $"{connection}, from the project {projectName}";

    /// <summary>The most characters of a project's name within a sentence of Saffron's: it is a repository's own word, and can be long or read like a sentence (review 0003, row 27).</summary>
    public const int LongestProjectName = 30;

    /// <param name="name">As drawn.</param>
    public static string CutProject(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length <= LongestProjectName)
        {
            return name;
        }

        int end = LongestProjectName - 1;
        return string.Concat(name.AsSpan(0, char.IsHighSurrogate(name[end - 1]) ? end - 1 : end), "\u2026");
    }

    /// <summary>Over Accept for a project's file: what an accepted program can reach, all that the owner was told (feature 0040, AC-19), as a heading, points and a last line (DQ-331; review 0003, row 1).</summary>
    public const string ProgramReachTitle = "What you accept runs as you. It can:";
    public const string ProgramReachEnd = "Saffron can't tell whether it is safe, or notice if the program itself changes.";
    public static IReadOnlyList<string> ProgramReachPoints { get; } =
    [
        "reach your files, your SSH keys and your Claude login",
        "while your keychain is unlocked, reach your Claude and GitHub tokens and the keys of your other connections",
        "change your connections file and Saffron's records",
        "steer an agent with what its tools say, for example into using your other connections",
    ];

    /// <summary>The same for a web server in it (feature 0042, AC-19; DQ-376; review 0003, row 2).</summary>
    public const string SiteReachTitle = "What an agent sends to a web server goes to its site, and is kept by its owner's rules.";
    public const string SiteReachEnd = "Saffron can't tell who runs a site, or notice if that changes.";
    public static IReadOnlyList<string> SiteReachPoints { get; } =
    [
        "The project's author chose the site, and an agent working in the project can propose another.",
        "The site sees your IP address and when Saffron connects.",
        "A tool you set to Allow sends without showing you what.",
        "What its tools say can steer an agent, for example into using your other connections.",
    ];

    /// <summary>Beside where a value is entered (feature 0040, AC-13). DQ-315.</summary>
    public const string ValueReach = "Saffron keeps it in your keychain and gives it only to this server, which can pass it on. If the server repeats it in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic. Other programs of yours, such as your other servers, can normally read it while the server runs or your keychain is unlocked.";

    /// <summary>The same for a web server's key (feature 0042, AC-22; ADR 0083, amendment 4). DQ-374.</summary>
    /// <param name="host">Where the key goes, as drawn.</param>
    public static string KeyReach(string host) =>
        $"Saffron keeps it in your keychain and sends it only to {host}, with every request. If the server repeats it in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic. Other programs of yours, such as your other servers, can normally read it while your keychain is unlocked. The site also sees your IP address and when Saffron connects.";

    /// <summary>The same over the list of Import a config, for the values it takes from the file (feature 0042, AC-27). DQ-377.</summary>
    public const string ImportReach = "Values from the file go to your keychain, and each is given only to its own server, which can pass it on. If a server repeats one in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic. Other programs of yours, such as your other servers, can normally read them while your keychain is unlocked or the server runs.";
}
