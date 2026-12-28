using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;

namespace Saffron.Core.Connections;

/// <summary>
/// The servers behind the user's connections (feature 0039, stream A; ADR 0083, points 7 and 8). One process per connection, shared by
/// threads, started when an offer needs it and by nothing else. It decides nothing about who may use what: the caller asks only for the
/// connections an agent was granted, leaves out the tools that are off, and calls only what was decided and stored first.
/// </summary>
public interface IConnectionServers : IAsyncDisposable
{
    /// <summary>False where no server can be started on this system: then <see cref="RestartAsync"/> does nothing.</summary>
    bool CanRun { get; }

    /// <summary>
    /// The program a start would find for the bare name <paramref name="command"/>, for the question about a project's file (feature 0040, AC-19): looked for on
    /// the user's own <c>PATH</c> and nowhere else. Null when there is none, or when it isn't a bare name. Whether it may be started is each start's to say.
    /// </summary>
    string? WhereIs(string command);

    /// <summary>
    /// The full path of a program named <paramref name="command"/> in a folder under the user's home where version managers put them (issue #86, AC-48): the first
    /// one that can be run and that agents can't change. The folders are fixed, and are no part of what a start looks in. Runs nothing. Null when there is none.
    /// </summary>
    string? UsualPlaceOf(string command);

    /// <summary>
    /// The tools of each of <paramref name="connections"/>, in that order. The file is read again, the servers not running are started, and each is
    /// asked for its tools, side by side, for at most <see cref="ConnectionLimits.Offer"/>. A connection that cannot be used has a
    /// <see cref="ConnectionOffer.Problem"/> and no tool; nothing is thrown for it.
    /// </summary>
    Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<ConnectionRef> connections, CancellationToken cancellationToken);

    /// <summary>
    /// Calls <paramref name="tool"/>, by the server's own name for it, as it was offered under <paramref name="version"/>
    /// (<see cref="ConnectionTool.Version"/>), with <paramref name="input"/>, a JSON object. Never starts a server
    /// and never makes a call twice. Past <see cref="ConnectionLimits.CallsAtOnce"/> a call waits its turn, within its
    /// <see cref="ConnectionLimits.Call"/>. Cancelling <paramref name="cancellationToken"/> tells the server and gives
    /// <see cref="ConnectionCallCancelled"/>; nothing is thrown.
    /// </summary>
    /// <param name="refusal">
    /// Asked once the call has its place, just before it is sent, which can be minutes after it was made: null, or the code why it may not
    /// be sent any more, which is then the answer. One that throws refuses too.
    /// </param>
    /// <param name="outcome">
    /// Given the result of a call that asked for a place, before that place is another call's, so that the other's <paramref name="refusal"/>
    /// knows of it. Not given one that was refused before that; the result is always returned too.
    /// </param>
    Task<ConnectionCallResult> CallAsync(
        ConnectionRef connection, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken);

    /// <summary>Something of <see cref="Statuses"/> is another now. Raised on any thread, under locks too: a handler returns at once and asks for nothing.</summary>
    event Action? Changed;

    /// <summary>How the last server of each connection that had one since Saffron started stands.</summary>
    IReadOnlyList<ConnectionServerStatus> Statuses { get; }

    /// <summary>
    /// The user pressed Start or Restart (feature 0040, AC-3 and AC-4): ends the server if there is one and, once it is gone, starts another and
    /// asks for its tools, as an offer does but for the wait: <see cref="Statuses"/> says how that goes. Only this may show the keychain's prompt.
    /// </summary>
    /// <returns>False, with nothing done, when a call runs and <paramref name="cutOffCalls"/> is false.</returns>
    Task<bool> RestartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken);

    /// <summary>
    /// The user entered a value of the connection's (AC-15), or changed how it is run (AC-29): a server started before takes no further call and
    /// ends when none runs, and why an earlier one did not start or stopped is no longer said. The tools it listed still are.
    /// </summary>
    void ValuesChanged(ConnectionRef connection);

    /// <summary>Why the connection's last server ended is no longer said, if it was <paramref name="code"/>. One that runs is left alone.</summary>
    void Excuse(ConnectionRef connection, string code);

    /// <summary>Ends the connection's server now, whatever runs in it. Completes once it is gone.</summary>
    /// <param name="forget">The connection is gone too: nothing of its server is remembered.</param>
    Task EndAsync(ConnectionRef connection, bool forget, CancellationToken cancellationToken);
}

/// <summary>How a connection's server stands. The definition and the listing are the user's and the server's text: never logged.</summary>
/// <param name="Definition">The connection as the server was started for it.</param>
/// <param name="Calls">The calls that run or wait in it.</param>
public sealed record ConnectionServerStatus(ConnectionDefinition Definition, ConnectionServerStage Stage, int Calls)
{
    /// <summary>One of <see cref="ConnectionCodes"/>: why it is gone.</summary>
    public string? Problem { get; init; }

    /// <summary>With <see cref="ConnectionCodes.FolderNotAllowed"/>: every folder the user would have to allow, by its real path.</summary>
    public IReadOnlyList<string> Folders { get; init; } = [];

    /// <summary>The tools it last listed; or, until it has, those the server before it did when it was run in the same way. Null when nobody has.</summary>
    public ConnectionOffer? Listed { get; init; }
}

public enum ConnectionServerStage
{
    Starting,
    Running,
    Gone,
}

/// <summary>One connection's tools for one turn, or why there is none.</summary>
/// <param name="Problem">One of <see cref="ConnectionCodes"/>; null when the connection is ready.</param>
/// <param name="LeftOut">How many of the tools the server gave are not offered: past a limit, unreadable, or two with one name.</param>
/// <param name="Incomplete">The server had more to list than <see cref="ConnectionLimits"/> lets it, and was not asked for the rest.</param>
public sealed record ConnectionOffer(ConnectionRef Connection, IReadOnlyList<ConnectionTool> Tools, string? Problem, int LeftOut = 0, bool Incomplete = false);

/// <summary>
/// A tool as its server describes it, less its <c>_meta</c>, <c>annotations</c> and title. All of it is text from outside: never logged,
/// never shown as Saffron's own words.
/// </summary>
/// <param name="Tool">The server's own name for it, which the switches and a call use.</param>
/// <param name="OfferedName">What the agent sees (<see cref="ConnectionToolNames"/>). No two tools of an offer have the same.</param>
/// <param name="Description">At most <see cref="ConnectionLimits.DescriptionLength"/> characters; the rest was cut.</param>
/// <param name="InputSchema">A JSON object of at most <see cref="ConnectionLimits.SchemaBytes"/>. Whether a runtime takes it is not checked here.</param>
/// <param name="Definition">
/// The same for as long as the connection, how it is run (its values' names included) and the tool's name, description and schema are: what an allowance for a
/// thread is tied to. Opaque, and holds none of them.
/// </param>
/// <param name="Version">
/// This definition from this start of the server: what an approval is for, and what a call must give back. Opaque. It does not outlive the
/// server.
/// </param>
public sealed record ConnectionTool(ConnectionRef Connection, string Tool, string OfferedName, string Description, JsonElement InputSchema, string Definition, string Version)
{
    /// <summary>The server's own text as it came, hidden characters included: for the user, on a card. <see cref="Description"/> is what the model gets.</summary>
    public string ServerDescription { get => field ?? Description; init; }

    /// <summary>The server's description was longer than is kept.</summary>
    public bool DescriptionIsCut { get; init; }

    /// <summary>A digest of the whole description; with <see cref="SchemaDigest"/> it tells which part of a tool changed. <see cref="Definition"/> alone says whether it did.</summary>
    public string DescriptionDigest { get; init; } = string.Empty;

    /// <summary>A digest of the schema: what the tool takes.</summary>
    public string SchemaDigest { get; init; } = string.Empty;
}

public abstract record ConnectionCallResult;

/// <summary>
/// The server answered. <paramref name="Text"/> is from outside: not fenced here, with its hidden characters as they came. An image or a
/// file in it is named in a line in brackets and not passed on.
/// </summary>
/// <param name="IsError">The tool said that it failed.</param>
/// <param name="FullLength">How many characters there were; more than <paramref name="Text"/> holds when it was cut.</param>
public sealed record ConnectionAnswer(string Text, bool IsError, int FullLength) : ConnectionCallResult
{
    /// <summary>What to say of the cut, in Saffron's words, outside the fence; null when nothing was cut.</summary>
    public string? CutNotice => FullLength > Text.Length
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Saffron cut this result: the first {Text.Length:N0} of {FullLength:N0} characters are here.")
        : null;
}

/// <summary>There is no answer. <paramref name="Code"/> is one of <see cref="ConnectionCodes"/>: never the server's or a library's text.</summary>
public sealed record ConnectionCallFailed(string Code) : ConnectionCallResult;

/// <summary>The caller cancelled the call. The server was told, but may have done what was asked.</summary>
public sealed record ConnectionCallCancelled : ConnectionCallResult;

/// <summary>Why a connection gives no tool, or a call no answer. Fixed words: safe in a log.</summary>
public static class ConnectionCodes
{
    /// <summary>Connections do not run on this platform, or Saffron is closing.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>The file holds no such connection.</summary>
    public const string Unknown = "unknown";

    /// <summary>The file has a problem that takes this connection out (<see cref="ConnectionsRead.Problems"/> says which).</summary>
    public const string FileProblem = "file_problem";

    /// <summary>
    /// The connection is a project's, and the user has not accepted what its file holds now (feature 0040, AC-20). A server that ran is ended, and a
    /// call that ran in it was cut off.
    /// </summary>
    public const string NotAccepted = "file_not_accepted";

    /// <summary>The user has a connection of this name, which the turn uses in place of the project's (feature 0040, AC-22).</summary>
    public const string UsersIsUsed = "users_is_used";

    /// <summary>The user's own file has a mistake in its connection of this name, so whom they gave it isn't known, and the project's is not used in its place (AC-22).</summary>
    public const string UsersHasProblem = "users_has_problem";

    /// <summary>A value the connection lists is missing, was entered for another way of running, or can't be read from the keychain (feature 0040, AC-14). It was not started.</summary>
    public const string NeedsValues = "needs_values";

    /// <summary>No such program at the path, or on the user's <c>PATH</c>, that can be run.</summary>
    public const string CommandNotFound = "command_not_found";

    /// <summary>The system did not start the program, or its folder could not be made.</summary>
    public const string NotStarted = "not_started";

    /// <summary>The process could not be read, or recorded for the start-up sweep; it was ended before it was sent anything.</summary>
    public const string NotRecorded = "not_recorded";

    /// <summary>Not ready within the turn's wait. The server may still be starting, or may be ending after its connection was changed.</summary>
    public const string Late = "late";

    /// <summary>The server never answered, and was ended.</summary>
    public const string NoAnswer = "no_answer";

    /// <summary>The server ended, or closed its output.</summary>
    public const string Ended = "server_ended";

    /// <summary>The server sent a message past <see cref="ConnectionLimits.MessageBytes"/>, and was ended.</summary>
    public const string MessageTooLarge = "message_too_large";

    /// <summary>The server answered with an error of the protocol, or with something that is not an answer.</summary>
    public const string ServerError = "server_error";

    /// <summary>The server asked for more, or gave another result that is not complete, and Saffron does not go on with it: a request is sent once. Whether it did anything of it nobody can say.</summary>
    public const string AsksForMore = "asks_for_more";

    /// <summary>The server says the input, or the tool's name, is not one it takes.</summary>
    public const string InputRefused = "input_refused";

    /// <summary>The input is not a JSON object, or is past <see cref="ConnectionLimits.MessageBytes"/>. Nothing was sent.</summary>
    public const string InputNotSent = "input_not_sent";

    /// <summary>No server runs for this connection. A call does not start one: the next turn does.</summary>
    public const string NotRunning = "not_running";

    /// <summary>
    /// The tool is not the one that was offered: its connection was changed in the file or taken out of it, its server was started again,
    /// or the server describes it in another way now. Nothing was sent.
    /// </summary>
    public const string Changed = "changed";

    /// <summary>The user has turned the tool off, or taken the connection from the agent, since the call was made. Nothing was sent.</summary>
    public const string NotAllowed = "not_allowed";

    /// <summary>Another call of the tool was cut off since this one was decided, and may have taken effect. This one was not sent. (DQ-311.)</summary>
    public const string CutOff = "cut_off";

    /// <summary>
    /// The program, or a file among its arguments, is in a project, a worktree or a Scratchpad, where an agent can change what would run
    /// as the user. It was not started.
    /// </summary>
    public const string AgentsCanChange = "agents_can_change";

    /// <summary>
    /// An argument names a folder in a project, a worktree or a Scratchpad that the user has not allowed for this connection
    /// (<see cref="ConnectionDefinition.ProjectFolders"/>). It was not started.
    /// </summary>
    public const string FolderNotAllowed = "folder_not_allowed";

    /// <summary>
    /// A folder in a project, a worktree or a Scratchpad stands where the program may take its code from, or where Saffron cannot tell. The
    /// user cannot allow it. It was not started.
    /// </summary>
    public const string FolderMayBeCode = "folder_may_be_code";

    /// <summary>
    /// A value leads into a project, a worktree or a Scratchpad. What the program does with a value can't be told, so it is taken as code
    /// (feature 0040, AC-16). The user cannot allow it. It was not started.
    /// </summary>
    public const string ValueMayBeCode = "value_may_be_code";

    /// <summary>The server sent JSON nested deeper than can be read, and was ended: which call it answered can't be told.</summary>
    public const string MessageTooDeep = "message_too_deep";

    /// <summary>The server asked more of Saffron than it took the answers of, and was ended.</summary>
    public const string TooManyRequests = "too_many_requests";

    /// <summary>The call took longer than <see cref="ConnectionLimits.Call"/>. The server was told to stop.</summary>
    public const string TimedOut = "timed_out";

    /// <summary>A web server's site can't be reached: no such name, nobody there, or no answer in <see cref="ConnectionLimits.Connect"/> (feature 0042). Nothing was sent.</summary>
    public const string NotReached = "not_reached";

    /// <summary>No secure connection could be made: its certificate isn't one the system trusts, or it speaks no encryption Saffron does. Nothing was sent.</summary>
    public const string NotTrusted = "not_trusted";

    /// <summary>The address, or one its name leads to, is one a connection may not go to (<see cref="WebPlaces"/>). Nothing was sent.</summary>
    public const string PlaceRefused = "place_refused";

    /// <summary>The site answered with a redirect, which is never followed. The connection is over.</summary>
    public const string Redirected = "redirected";

    /// <summary>The site refused the request for want of a key. An answer: nothing was done.</summary>
    public const string WantsKey = "wants_key";

    /// <summary>The same, and it says that it wants a sign-in in a browser.</summary>
    public const string WantsSignIn = "wants_sign_in";

    /// <summary>
    /// The site's last answer asked for a sign-in, and there is none that is still good: it isn't contacted until the user signs in (feature 0043, AC-20). Nothing was
    /// sent, or it answered that nothing was done.
    /// </summary>
    public const string MustSignIn = "must_sign_in";

    /// <summary>The site didn't take the access any more, or it ran out while the call waited, and Saffron has renewed it since. Nothing was done, and the next request has the new one (AC-19).</summary>
    public const string AccessRenewed = "access_renewed";

    /// <summary>The access ran out, and its renewal failed for now: the service can't be reached, or has a fault. Nothing was done.</summary>
    public const string AccessNotRenewed = "access_not_renewed";

    /// <summary>The keychain can't be read, so Saffron doesn't know the access. Nothing was sent.</summary>
    public const string AccessNotRead = "access_not_read";

    /// <summary>The site wants more than the user's sign-in allows it (AC-22). An answer: nothing was done.</summary>
    public const string WantsMoreAccess = "wants_more_access";

    /// <summary>The site refused this to the user it is signed in for. An answer: nothing was done.</summary>
    public const string AccessRefused = "access_refused";

    /// <summary>The site refused the key it was sent, or what the key may do. An answer: nothing was done.</summary>
    public const string KeyRefused = "key_refused";

    /// <summary>The site says that it was asked too often. Whether it did anything of the request nobody can say.</summary>
    public const string TooOften = "too_often";

    /// <summary>The site answered with an error of its own, or with something that is no answer of a connection's server. What it did of the request nobody can say.</summary>
    public const string SiteError = "site_error";

    /// <summary>The way to the site broke before it had answered.</summary>
    public const string Broken = "broken";

    /// <summary>
    /// Whether <paramref name="code"/> is why something that was to be sent never was, found out only as it was about to leave. For it alone a call that was on
    /// its way is as good as one never made.
    /// </summary>
    public static bool NothingWasSent(string code) => code is NotReached or NotTrusted or PlaceRefused;

    /// <summary>Whether <paramref name="code"/> is one of these. Anything else is not kept or logged: it could be a server's words.</summary>
    public static bool IsKnown(string code) => !string.Equals(Sentence(code), Sentence(string.Empty), StringComparison.Ordinal);

    /// <summary>What to tell the user of <paramref name="code"/>. Provisional words, with nothing of the connection in them.</summary>
    public static string Sentence(string code) => code switch
    {
        Unavailable => "Connections don't run here, or Saffron is closing.",
        Unknown => "The connections file has no such connection.",
        FileProblem => "The connections file has a problem, so this connection isn't used.",
        NotAccepted => "The project's connections file has changed, or you haven't accepted it. Look at it on the Connections page.",
        UsersIsUsed => "You have a connection of this name yourself, and that one is used.",
        UsersHasProblem => "Your own connections file has a problem with a connection of this name, so this one isn't used either.",
        NeedsValues => "It needs a value Saffron doesn't have, or can't read from the keychain. Look at it on the Connections page. It wasn't started.",
        CommandNotFound => "Its program wasn't found, or can't be run.",
        NotStarted => "Its program didn't start.",
        NotRecorded => "Saffron couldn't keep track of its program, so it was ended.",
        Late => "It wasn't ready in time for this turn.",
        NoAnswer => "It didn't answer, and was ended.",
        Ended => "It stopped.",
        MessageTooLarge => "It sent a message that is too large, and was ended.",
        ServerError => "It answered with an error.",
        AsksForMore => "It didn't finish its answer, and Saffron can't go on with it.",
        InputRefused => "It doesn't take this input.",
        InputNotSent => "The input is too large, isn't an object or holds a broken character. It wasn't sent.",
        NotRunning => "It isn't running. The next turn starts it.",
        Changed => "It has changed since this was approved. Nothing was sent.",
        NotAllowed => "It is no longer allowed. Nothing was sent.",
        CutOff => "Another call of this tool was cut off and may have taken effect. Check before you ask for it again. This call was not sent.",
        AgentsCanChange => "Its program, or a file it is started with, is in a project, a worktree or a Scratchpad, where an agent can change it. It wasn't started.",
        FolderNotAllowed => $"It is given a folder in a project, a worktree or a Scratchpad, where agents can change files without asking. {ConnectionWords.FolderRisk} Allow it on the Connections page, or add the folder's full path to project_folders under this connection in the connections file. It wasn't started.",
        FolderMayBeCode => "It is given a folder in a project, a worktree or a Scratchpad, where agents can change files without asking. It would run code from there, or Saffron can't tell whether it would. Try the command without extra options. It wasn't started.",
        ValueMayBeCode => "One of its values leads into a project, a worktree or a Scratchpad, where agents can change files without asking. It wasn't started.",
        MessageTooDeep => "It sent a message nested too deep to read, and was ended.",
        TooManyRequests => "It asked Saffron too much without taking the answers, and was ended.",
        TimedOut => "It took too long. It was told to stop.",
        NotReached => "The site can't be reached. Nothing was sent.",
        NotTrusted => "No secure connection could be made with the site, or this computer doesn't trust its certificate. Nothing was sent.",
        PlaceRefused => "Its address leads to this computer or into a private network, where this connection can't go. Nothing was sent.",
        Redirected => "The site points to another address, which Saffron doesn't follow. If you trust that address, enter it instead.",
        WantsKey => "The site wants a key.",
        WantsSignIn => "The site wants the user to sign in with a browser. They can do that on the Connections page.",
        MustSignIn => "The user has to sign in to it on the Connections page first. Nothing was done.",
        AccessRenewed => "The sign-in was renewed just now, and nothing was done. Try again.",
        AccessNotRenewed => "The sign-in has run out, and Saffron couldn't renew it now. Try again later. Nothing was done.",
        AccessNotRead => "Saffron can't read the sign-in, as the keychain is locked or can't be used. Nothing was done.",
        WantsMoreAccess => "The site wants more access than the user gave it. They can sign in again on the Connections page. Nothing was done.",
        AccessRefused => "The site doesn't allow this to the user who is signed in. Nothing was done.",
        KeyRefused => "The site refused the key.",
        TooOften => "The site says it was asked too often. Wait a little.",
        SiteError => "The site answered with an error, or not as a connection's server does.",
        Broken => "The connection to the site broke before it answered.",
        _ => "It didn't work.",
    };

    /// <summary>
    /// Why a turn goes without a connection, as the end of "notes was left out: ..." in the thread (review 0003, answer 4), and why its row in the list stands as it does (DQ-413): a clause of its own for each, none of them
    /// <see cref="Sentence"/> cut short. What there is to do, and what it risks, is on the page the line leads to.
    /// </summary>
    public static string Reason(string code) => code switch
    {
        Unavailable => "connections don't run here, or Saffron was closing",
        Unknown => "it isn't in the connections file",
        FileProblem => "the connections file has a problem with it",
        NotAccepted => "its project's file waits for your answer",
        UsersIsUsed => "you have one of this name yourself, and that one is used",
        UsersHasProblem => "your own file has a problem with one of this name",
        NeedsValues => "it needs a value Saffron doesn't have or can't read",
        CommandNotFound => "its program wasn't found, or can't be run",
        NotStarted => "its program didn't start",
        NotRecorded => "Saffron couldn't keep track of its program",
        Late => "it wasn't ready in time",
        NoAnswer => "it didn't answer",
        Ended => "it stopped",
        MessageTooLarge => "it sent a message that is too large",
        MessageTooDeep => "it sent a message Saffron can't read",
        TooManyRequests => "it asked too much of Saffron",
        ServerError => "it answered with an error",
        AsksForMore => "it didn't finish its answer",
        NotRunning => "it isn't running",
        Changed => "it had just changed",
        NotAllowed => "it is no longer allowed",
        AgentsCanChange => "agents can change its program or a file it is started with",
        FolderNotAllowed => "it is given a project folder you haven't allowed",
        FolderMayBeCode => "it may run code from a folder agents can change",
        ValueMayBeCode => "one of its values leads into a folder agents can change",
        TimedOut => "it took too long",
        NotReached => "its site can't be reached",
        NotTrusted => "no secure connection could be made with its site",
        PlaceRefused => "its address leads to this computer or a private network",
        Redirected => "its site points to another address",
        WantsKey => "its site wants a key",
        WantsSignIn or MustSignIn => "you need to sign in",
        AccessRenewed => "its sign-in was just renewed",
        AccessNotRenewed => "its sign-in couldn't be renewed now",
        AccessNotRead => "its sign-in can't be read from the keychain",
        WantsMoreAccess => "its site wants more access than you gave it",
        AccessRefused => "its site doesn't let you do this",
        KeyRefused => "its site refused the key",
        TooOften => "its site was asked too often",
        SiteError => "its site answered with an error",
        Broken => "the connection to its site broke",

        // An unknown code, and those that are only ever of a call.
        _ => "it didn't work",
    };
}

/// <summary>What Core gives the servers: the file, the values, the record for the start-up sweep, and the process facts it ends trees with.</summary>
public sealed record ConnectionHost(
    ConnectionFiles Definitions, IConnectionValues Values, AgentFolders Agents, Func<string, string, FileOpening>? OpenRegular, IConnectionProcessMarks Marks, IProcessInspector Processes, IAppPaths Paths, TimeProvider Time, ILoggerFactory Loggers)
{
    /// <summary>What the user signed in to (feature 0043).</summary>
    public IConnectionTokens Tokens { get; init; } = new NoConnectionTokens();
}

/// <summary>
/// The record of a server's process that may outlive the app (feature 0039, AC-13; ADR 0025, point 9): in the same table as a runtime's,
/// so the same start-up sweep ends what a crash left.
/// </summary>
public interface IConnectionProcessMarks
{
    /// <summary>Completes once the mark is on disk; throws when it is not.</summary>
    ValueTask NoteAsync(ProcessMark mark, CancellationToken cancellationToken);

    ValueTask ForgetAsync(RunId run);
}

/// <summary>Where no head gives servers (Windows and macOS until slice 9): every connection is refused and nothing starts.</summary>
public sealed class UnavailableConnectionServers : IConnectionServers
{
    public bool CanRun => false;

    public string? WhereIs(string command) => null;

    public string? UsualPlaceOf(string command) => null;

    public Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<ConnectionRef> connections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connections);
        return Task.FromResult<IReadOnlyList<ConnectionOffer>>([.. connections.Select(connection => new ConnectionOffer(connection, [], ConnectionCodes.Unavailable))]);
    }

    public Task<ConnectionCallResult> CallAsync(
        ConnectionRef connection, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken) =>
        Task.FromResult<ConnectionCallResult>(new ConnectionCallFailed(ConnectionCodes.Unavailable));

    public event Action? Changed
    {
        add { }
        remove { }
    }

    public IReadOnlyList<ConnectionServerStatus> Statuses => [];

    public Task<bool> RestartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) => Task.FromResult(true);

    public void ValuesChanged(ConnectionRef connection)
    {
    }

    public void Excuse(ConnectionRef connection, string code)
    {
    }

    public Task EndAsync(ConnectionRef connection, bool forget, CancellationToken cancellationToken) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
