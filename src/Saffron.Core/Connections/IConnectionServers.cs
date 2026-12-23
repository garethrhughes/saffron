using System.Text.Json;
using Microsoft.Extensions.Logging;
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
    /// The tools of each of <paramref name="ids"/>, in that order. The file is read again, the servers not running are started, and each is
    /// asked for its tools, side by side, for at most <see cref="ConnectionLimits.Offer"/>. A connection that cannot be used has a
    /// <see cref="ConnectionOffer.Problem"/> and no tool; nothing is thrown for it.
    /// </summary>
    Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Calls <paramref name="tool"/>, by the server's own name for it, with <paramref name="input"/>, a JSON object. Never starts a server
    /// and never makes a call twice. Past <see cref="ConnectionLimits.CallsAtOnce"/> a call waits its turn, within its
    /// <see cref="ConnectionLimits.Call"/>. Cancelling <paramref name="cancellationToken"/> tells the server and gives
    /// <see cref="ConnectionCallCancelled"/>; nothing is thrown.
    /// </summary>
    Task<ConnectionCallResult> CallAsync(string id, string tool, JsonElement input, CancellationToken cancellationToken);
}

/// <summary>One connection's tools for one turn, or why there is none.</summary>
/// <param name="Problem">One of <see cref="ConnectionCodes"/>; null when the connection is ready.</param>
/// <param name="LeftOut">How many of the tools the server gave are not offered: past a limit, unreadable, or two with one name.</param>
/// <param name="Incomplete">The server had more to list than <see cref="ConnectionLimits"/> lets it, and was not asked for the rest.</param>
public sealed record ConnectionOffer(string Id, IReadOnlyList<ConnectionTool> Tools, string? Problem, int LeftOut = 0, bool Incomplete = false);

/// <summary>
/// A tool as its server describes it, less its <c>_meta</c>, <c>annotations</c> and title. All of it is text from outside: never logged,
/// never shown as Saffron's own words.
/// </summary>
/// <param name="Tool">The server's own name for it, which the switches and a call use.</param>
/// <param name="OfferedName">What the agent sees (<see cref="ConnectionToolNames"/>). No two tools of an offer have the same.</param>
/// <param name="Description">At most <see cref="ConnectionLimits.DescriptionLength"/> characters; the rest was cut.</param>
/// <param name="InputSchema">A JSON object of at most <see cref="ConnectionLimits.SchemaBytes"/>. Whether a runtime takes it is not checked here.</param>
public sealed record ConnectionTool(string Connection, string Tool, string OfferedName, string Description, JsonElement InputSchema);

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

    /// <summary>The connection was changed in the file, or taken out of it, since its server was started. Nothing was sent.</summary>
    public const string Changed = "changed";

    /// <summary>The call took longer than <see cref="ConnectionLimits.Call"/>. The server was told to stop.</summary>
    public const string TimedOut = "timed_out";
}

/// <summary>What Core gives the servers: the file, the record for the start-up sweep, and the process facts it ends trees with.</summary>
public sealed record ConnectionHost(
    ConnectionsStore Definitions, IConnectionProcessMarks Marks, IProcessInspector Processes, IAppPaths Paths, TimeProvider Time, ILoggerFactory Loggers);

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
    public Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return Task.FromResult<IReadOnlyList<ConnectionOffer>>([.. ids.Select(id => new ConnectionOffer(id, [], ConnectionCodes.Unavailable))]);
    }

    public Task<ConnectionCallResult> CallAsync(string id, string tool, JsonElement input, CancellationToken cancellationToken) =>
        Task.FromResult<ConnectionCallResult>(new ConnectionCallFailed(ConnectionCodes.Unavailable));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
