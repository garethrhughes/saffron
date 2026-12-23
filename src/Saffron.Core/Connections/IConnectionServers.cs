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

    /// <summary>The connection lists values under <c>env</c>, which cannot be entered yet (6b).</summary>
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

    /// <summary>The server sent JSON nested deeper than can be read, and was ended: which call it answered can't be told.</summary>
    public const string MessageTooDeep = "message_too_deep";

    /// <summary>The server asked more of Saffron than it took the answers of, and was ended.</summary>
    public const string TooManyRequests = "too_many_requests";

    /// <summary>The call took longer than <see cref="ConnectionLimits.Call"/>. The server was told to stop.</summary>
    public const string TimedOut = "timed_out";

    /// <summary>Whether <paramref name="code"/> is one of these. Anything else is not kept or logged: it could be a server's words.</summary>
    public static bool IsKnown(string code) => !string.Equals(Sentence(code), Sentence(string.Empty), StringComparison.Ordinal);

    /// <summary>What to tell the user of <paramref name="code"/>. Provisional words, with nothing of the connection in them.</summary>
    public static string Sentence(string code) => code switch
    {
        Unavailable => "Connections don't run here, or Saffron is closing.",
        Unknown => "The connections file has no such connection.",
        FileProblem => "The connections file has a problem, so this connection isn't used.",
        NeedsValues => "This connection needs values Saffron can't keep yet.",
        CommandNotFound => "Its program wasn't found, or can't be run.",
        NotStarted => "Its program didn't start.",
        NotRecorded => "Saffron couldn't keep track of its program, so it was ended.",
        Late => "It wasn't ready in time for this turn.",
        NoAnswer => "It didn't answer, and was ended.",
        Ended => "It stopped.",
        MessageTooLarge => "It sent a message that is too large, and was ended.",
        ServerError => "It answered with an error.",
        InputRefused => "It doesn't take this input.",
        InputNotSent => "The input is too large, isn't an object or holds a broken character. It wasn't sent.",
        NotRunning => "It isn't running. The next turn starts it.",
        Changed => "It has changed since this was approved. Nothing was sent.",
        NotAllowed => "It is no longer allowed. Nothing was sent.",
        CutOff => "Another call of this tool was cut off and may have taken effect. Check before you ask for it again. This call was not sent.",
        AgentsCanChange => "Its program, or a file it is started with, is in a project, a worktree or a Scratchpad, where an agent can change it. It wasn't started.",
        FolderNotAllowed => "It is given a folder in a project, a worktree or a Scratchpad, where agents can change files without asking. If you allow it, an agent could use this server to reach your other files or run programs as you, outside the sandbox. To allow it, add the folder's full path to project_folders under this connection in the connections file. It wasn't started.",
        FolderMayBeCode => "It is given a folder in a project, a worktree or a Scratchpad, where agents can change files without asking. It would run code from there, or Saffron can't tell whether it would. Try the command without extra options. It wasn't started.",
        MessageTooDeep => "It sent a message nested too deep to read, and was ended.",
        TooManyRequests => "It asked Saffron too much without taking the answers, and was ended.",
        TimedOut => "It took too long. It was told to stop.",
        _ => "It didn't work.",
    };
}

/// <summary>What Core gives the servers: the file, the record for the start-up sweep, and the process facts it ends trees with.</summary>
public sealed record ConnectionHost(
    ConnectionsStore Definitions, AgentFolders Agents, Func<string, string, FileOpening>? OpenRegular, IConnectionProcessMarks Marks, IProcessInspector Processes, IAppPaths Paths, TimeProvider Time, ILoggerFactory Loggers);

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
    public Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<ConnectionRef> connections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connections);
        return Task.FromResult<IReadOnlyList<ConnectionOffer>>([.. connections.Select(connection => new ConnectionOffer(connection, [], ConnectionCodes.Unavailable))]);
    }

    public Task<ConnectionCallResult> CallAsync(
        ConnectionRef connection, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken) =>
        Task.FromResult<ConnectionCallResult>(new ConnectionCallFailed(ConnectionCodes.Unavailable));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
