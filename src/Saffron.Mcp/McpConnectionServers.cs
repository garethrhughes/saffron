using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;

namespace Saffron.Mcp;

/// <summary>
/// The user's connections as running servers (feature 0039, stream A; ADR 0083). One <see cref="ServerRun"/> per connection at most: a
/// changed connection's old server is gone before its new one starts. The file is read again at each offer and call and when it is
/// written, and every start follows from the read it was decided on, one read at a time.
/// </summary>
/// <param name="environment">What a server's environment is made of (<see cref="ConnectionEnvironment.Capture"/>).</param>
public sealed partial class McpConnectionServers(ConnectionHost host, IReadOnlyDictionary<string, string> environment) : IConnectionServers
{
    private readonly WebPlumbing _plumbing = WebPlumbing.OfSystem;

    /// <summary>For tests, whose web servers have names and certificates of the test's own.</summary>
    internal McpConnectionServers(ConnectionHost host, IReadOnlyDictionary<string, string> environment, WebPlumbing plumbing)
        : this(host, environment) => _plumbing = plumbing;

    public bool CanRun => true;

    public string? WhereIs(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Contains('/', StringComparison.Ordinal) ? null : CommandPath.Find(command, environment.GetValueOrDefault(ConnectionEnvironment.PathVariable));
    }

    public string? UsualPlaceOf(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return UsualPlaces.Find(command, environment.GetValueOrDefault("HOME"), environment.GetValueOrDefault(ConnectionEnvironment.PathVariable), host.Agents, host.OpenRegular);
    }

    private readonly ILogger _logger = host.Loggers.CreateLogger<McpConnectionServers>();
    private readonly SemaphoreSlim _reading = new(1);
    private readonly SemaphoreSlim _written = new(0, 1);
    private readonly CancellationTokenSource _closing = new();

    // Guards the fields below it.
    private readonly Lock _gate = new();
    private readonly Dictionary<ConnectionRef, ServerRun> _runs = [];
    private readonly Dictionary<ConnectionRef, int> _numbers = [];

    // For the page: each connection's last server, and the last tools listed for it. Neither is used for a call.
    private readonly Dictionary<ConnectionRef, ServerRun> _last = [];
    private readonly Dictionary<ConnectionRef, (string RunsAs, ConnectionOffer Offer)> _listed = [];
    private bool _closed;
    private ConnectionsFollower? _watch;
    private bool _following;

    public async Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<ConnectionRef> connections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connections);
        return await Task.WhenAll(connections.Distinct().Select(connection => Task.Run(() => OfferOneAsync(connection, cancellationToken), CancellationToken.None))).ConfigureAwait(false);
    }

    public async Task<ConnectionCallResult> CallAsync(
        ConnectionRef connection, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(refusal);
        ArgumentNullException.ThrowIfNull(outcome);
        long began = host.Time.GetTimestamp();
        int size = input.ValueKind == JsonValueKind.Object ? Encoding.UTF8.GetByteCount(input.GetRawText()) : 0;
        ConnectionCallResult result;
        try
        {
            result = input.ValueKind != JsonValueKind.Object || size > ConnectionLimits.MessageBytes || HalfCharacters.AreIn(input.GetRawText())
                ? new ConnectionCallFailed(ConnectionCodes.InputNotSent)
                : await CallRunningAsync(connection, tool, version, input, refusal, outcome, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new ConnectionCallCancelled();
        }

        (string code, int length) = result switch
        {
            ConnectionAnswer answer => (answer.IsError ? "tool_error" : "ok", answer.FullLength),
            ConnectionCallFailed failed => (failed.Code, 0),
            _ => ("cancelled", 0),
        };
        int number = NumberOf(connection);
        long elapsed = (long)host.Time.GetElapsedTime(began).TotalMilliseconds;
        Called(_logger, number, code, size, length, elapsed);
        return result;
    }

    public event Action? Changed;

    public IReadOnlyList<ConnectionServerStatus> Statuses
    {
        get
        {
            lock (_gate)
            {
                return [.. _last.Values.Select(run => run.Status with
                {
                    Listed = _listed.TryGetValue(run.Definition.Ref, out (string RunsAs, ConnectionOffer Offer) listed) && string.Equals(listed.RunsAs, run.Definition.RunsAsDigest(), StringComparison.Ordinal) ? listed.Offer : null,
                })];
            }
        }
    }

    public async Task<bool> RestartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken)
    {
        if (RunOf(connection) is ServerRun run)
        {
            if (!run.TryEnd(cutOffCalls))
            {
                return false;
            }

            await run.Ended.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        _ = StartPressedAsync(connection);
        return true;
    }

    public void ValuesChanged(ConnectionRef connection) => LastOf(connection)?.Outdate();

    public void Excuse(ConnectionRef connection, string code) => LastOf(connection)?.Excuse(code);

    private ServerRun? LastOf(ConnectionRef connection)
    {
        lock (_gate)
        {
            return _last.GetValueOrDefault(connection);
        }
    }

    public async Task EndAsync(ConnectionRef connection, bool forget, CancellationToken cancellationToken)
    {
        if (RunOf(connection) is ServerRun run)
        {
            run.TryEnd(cutOffCalls: true);
            await run.Ended.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (forget)
        {
            lock (_gate)
            {
                _last.Remove(connection);
                _listed.Remove(connection);
            }

            Tell();
        }
    }

    private ServerRun? RunOf(ConnectionRef connection)
    {
        lock (_gate)
        {
            return _runs.GetValueOrDefault(connection);
        }
    }

    /// <summary>What <see cref="OfferOneAsync"/> does, for the user's press: no turn waits, so nothing but the server's own limits ends the wait.</summary>
    private async Task StartPressedAsync(ConnectionRef connection)
    {
        try
        {
            ConnectionOffer offer = await Task.Run(() => ReadyAsync(connection, SecretPrompt.Allowed, _closing.Token, _closing.Token), CancellationToken.None).ConfigureAwait(false);
            if (offer.Problem is not null)
            {
                int number = NumberOf(connection);
                NotOffered(_logger, number, offer.Problem);
            }
        }
        catch (OperationCanceledException)
        {
            // Saffron closes.
        }
    }

    private void Tell() => Changed?.Invoke();

    /// <inheritdoc cref="ServerRun.PlacesFree"/>
    internal int PlacesFree(ConnectionRef connection)
    {
        lock (_gate)
        {
            return _runs[connection].PlacesFree;
        }
    }

    public async ValueTask DisposeAsync()
    {
        ServerRun[] runs;
        lock (_gate)
        {
            _closed = true;
            runs = [.. _runs.Values];
            _watch?.Dispose();
            _watch = null;
            host.Agents.Changed -= Written;
        }

        await _closing.CancelAsync().ConfigureAwait(false);
        foreach (ServerRun run in runs)
        {
            run.End(ConnectionCodes.Unavailable);
        }

        try
        {
            await Task.WhenAll(runs.Select(run => run.Ended)).WaitAsync(ConnectionLimits.Quit, host.Time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The system ends them as Saffron goes, and those still on record are looked for at its next start.
            NotAllEnded(_logger);
        }
    }

    private async Task<ConnectionOffer> OfferOneAsync(ConnectionRef connection, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(ConnectionLimits.Offer, host.Time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        ConnectionOffer offer;
        try
        {
            offer = await ReadyAsync(connection, SecretPrompt.Never, either.Token, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            offer = new ConnectionOffer(connection, [], ConnectionCodes.Late);
        }

        if (offer.Problem is not null)
        {
            int number = NumberOf(connection);
            NotOffered(_logger, number, offer.Problem);
        }

        return offer;
    }

    /// <param name="prompt">For a server that is started now; one that is starting already goes on as it began.</param>
    /// <param name="waiting">Ends the wait: the turn was stopped, or its time for this connection is up.</param>
    /// <param name="stopped">The turn was stopped.</param>
    private async Task<ConnectionOffer> ReadyAsync(ConnectionRef connection, SecretPrompt prompt, CancellationToken waiting, CancellationToken stopped)
    {
        (ServerRun? run, string? problem) = await ObtainAsync(connection, prompt, waiting).ConfigureAwait(false);
        problem ??= await run!.Started.WaitAsync(waiting).ConfigureAwait(false);
        if (problem is not null)
        {
            return new ConnectionOffer(connection, [], problem);
        }

        // A listing has its own limit, past which a server that hangs is ended; the turn does not wait for that.
        return await ListedAsync(run!, stopped).WaitAsync(waiting).ConfigureAwait(false);
    }

    /// <summary>The server's tools as an offer, kept for the page when they came, whether or not the turn still waits.</summary>
    private async Task<ConnectionOffer> ListedAsync(ServerRun run, CancellationToken stopped)
    {
        ConnectionRef connection = run.Definition.Ref;
        Listing listing = await run.ListAsync(stopped).ConfigureAwait(false);

        // Two that would be offered under one name are both left out: which of them a call means could not be told.
        List<ConnectionTool> tools = [.. listing.Tools
            .Select(tool => new ConnectionTool(connection, tool.Name, ConnectionToolNames.For(connection.Id, tool.Name), tool.Description, tool.InputSchema, tool.Definition, run.VersionOf(tool))
            {
                DescriptionIsCut = tool.DescriptionIsCut,
                DescriptionDigest = tool.DescriptionDigest,
                SchemaDigest = tool.SchemaDigest,
            })
            .GroupBy(tool => tool.OfferedName, StringComparer.Ordinal)
            .Where(same => same.Count() == 1)
            .Select(same => same.Single())];
        ConnectionOffer offer = new(connection, tools, listing.Problem, listing.LeftOut + listing.Tools.Count - tools.Count, listing.Incomplete);
        if (offer.Problem is null)
        {
            lock (_gate)
            {
                if (_last.GetValueOrDefault(connection) == run)
                {
                    _listed[connection] = (run.Definition.RunsAsDigest(), offer);
                }
            }

            Tell();
        }

        return offer;
    }

    /// <summary>The connection's server, started when none runs; or why there is none. Waits for one that is ending.</summary>
    private async Task<(ServerRun? Run, string? Problem)> ObtainAsync(ConnectionRef connection, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task ending;
            FollowTheFile(connection);
            await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                (ConnectionsRead read, IReadOnlyList<ServerRun> changed) = await ReadAsync(connection, cancellationToken).ConfigureAwait(false);
                EndLater(changed);
                if (read.Find(connection) is not ConnectionDefinition definition)
                {
                    return (null, read.WhyNot(connection));
                }

                lock (_gate)
                {
                    if (_closed)
                    {
                        return (null, ConnectionCodes.Unavailable);
                    }

                    if (!_runs.TryGetValue(connection, out ServerRun? run) || run.Ended.IsCompleted)
                    {
                        run = new ServerRun(definition, NumberOf(connection), definition.Web is ConnectionWeb web ? new WebSide(definition, web, _plumbing, host) : new ProcessSide(definition, environment, host), host, _logger, prompt, LastLookAsync, Tell);
                        _runs[connection] = _last[connection] = run;
                        _ = ForgetWhenEndedAsync(connection, run);
                        Tell();
                        return (run, null);
                    }

                    if (!run.Serves(definition))
                    {
                        // The turn asks for the connection as it is now, and there is one server for each at most.
                        run.Retire();
                    }

                    if (!run.Leaving)
                    {
                        return (run, null);
                    }

                    ending = run.Ended;
                }
            }
            finally
            {
                _reading.Release();
            }

            await ending.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The last word before a process is started, with its values in hand (feature 0040): whether the file, read again now, still asks for
    /// this server, a project's file being the one the user accepted (AC-20). The one place every start passes, so what else a start needs of
    /// the user belongs here. What changes after it is seen as any change is, and ends the server.
    /// </summary>
    /// <returns>Null, or why it is not to be started.</returns>
    private async Task<string?> LastLookAsync(ServerRun run, CancellationToken cancellationToken)
    {
        ConnectionRef connection = run.Definition.Ref;
        ConnectionsRead read = await host.Definitions.ReadAsync(connection.ProjectId, cancellationToken).ConfigureAwait(false);
        return read.AgentsCanWrite && connection.IsUsers ? ConnectionCodes.FileProblem
            : read.Find(connection) is ConnectionDefinition now ? (run.Serves(now) ? null : ConnectionCodes.Changed)
            : read.WhyNot(connection);
    }

    private async Task<ConnectionCallResult> CallRunningAsync(ConnectionRef connection, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken)
    {
        ServerRun? run;
        await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (ConnectionsRead read, IReadOnlyList<ServerRun> changed) = await ReadAsync(connection, cancellationToken).ConfigureAwait(false);
            EndLater(changed);
            if (read.Find(connection) is null && (read.Explains(connection) || !connection.IsUsers))
            {
                return new ConnectionCallFailed(read.WhyNot(connection));
            }

            lock (_gate)
            {
                run = _runs.GetValueOrDefault(connection);
            }
        }
        finally
        {
            _reading.Release();
        }

        return run is null || !run.Started.IsCompletedSuccessfully || await run.Started.ConfigureAwait(false) is not null
            ? new ConnectionCallFailed(ConnectionCodes.NotRunning)
            : await run.CallAsync(tool, version, input, refusal, outcome, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the user's file and holds each server it has no use for as it is now, one whose connection has a mistake included: no call reaches
    /// it until the file is right again. None is ended for it here, as the user may be in the middle of writing the file. Where agents
    /// can write the file, every server of it ends at once (infosec F-1), and so does a project's as soon as its file isn't word for word the
    /// accepted one, whatever runs in it: nobody has accepted what is there (feature 0040, AC-20). Under <see cref="_reading"/>.
    /// </summary>
    /// <param name="asked">The connection the caller wants, whose project may have no server yet.</param>
    /// <returns>The file, and the servers whose connection is gone or is no longer the one they were started for.</returns>
    private async Task<(ConnectionsRead Read, IReadOnlyList<ServerRun> Changed)> ReadAsync(ConnectionRef? asked, CancellationToken cancellationToken)
    {
        // None is added meanwhile: that too is done under _reading.
        ServerRun[] runs;
        lock (_gate)
        {
            runs = [.. _runs.Values];
        }

        ConnectionsRead read = await host.Definitions.ReadAsync(runs.Select(run => run.Definition.Ref.ProjectId).Append(asked?.ProjectId), cancellationToken).ConfigureAwait(false);

        List<ServerRun> changed = [];
        foreach (ServerRun run in runs)
        {
            ConnectionRef connection = run.Definition.Ref;
            if (!connection.IsUsers)
            {
                if (read.Find(connection) is not ConnectionDefinition accepted)
                {
                    run.End(read.WhyNot(connection));
                }
                else if (!run.Serves(accepted))
                {
                    // As the user ends it: a call that runs isn't told that nothing was sent.
                    run.TryEnd(cutOffCalls: true);
                }
            }
            else if (read.AgentsCanWrite)
            {
                run.End(ConnectionCodes.FileProblem);
            }
            else if (read.Find(connection) is ConnectionDefinition now ? run.Serves(now) : read.Explains(connection))
            {
                run.Hold(read.Find(connection) is null ? ConnectionCodes.FileProblem : null);
            }
            else
            {
                run.Hold(ConnectionCodes.Changed);
                if (!run.Leaving)
                {
                    changed.Add(run);
                }
            }
        }

        return (read, changed);
    }

    /// <summary>
    /// From the first offer on, the file is read whenever it is written (AC-15), and whenever a project is added, which can make it one
    /// that agents write (infosec F-1). Before the read an offer starts from, so nothing can change unseen between the two.
    /// </summary>
    private void FollowTheFile(ConnectionRef connection)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _watch ??= host.Definitions.Follow(Written);
            _watch.Include([connection.ProjectId]);
            if (!_following)
            {
                _following = true;
                host.Agents.Changed += Written;
                _ = ReadWhenWrittenAsync();
            }
        }
    }

    /// <summary>Has the file read again, and then those it still has no use for ended, whether or not it could be watched.</summary>
    private void EndLater(IReadOnlyList<ServerRun> changed)
    {
        if (changed.Count > 0)
        {
            Written();
        }
    }

    private void Written()
    {
        try
        {
            _written.Release();
        }
        catch (SemaphoreFullException)
        {
            // A read is already on its way, and has not begun.
        }
    }

    private async Task ReadWhenWrittenAsync()
    {
        try
        {
            while (true)
            {
                await _written.WaitAsync(_closing.Token).ConfigureAwait(false);
                IReadOnlyList<ServerRun> seen = await ReadInTurnAsync([]).ConfigureAwait(false);
                while (seen.Count > 0)
                {
                    await Task.Delay(ConnectionLimits.Settle, host.Time, _closing.Token).ConfigureAwait(false);
                    seen = await ReadInTurnAsync(seen).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Saffron closes.
        }
    }

    /// <summary>Tells each of <paramref name="seen"/> to end whose connection is still gone or changed.</summary>
    /// <returns>The servers this read is the first to find so.</returns>
    private async Task<IReadOnlyList<ServerRun>> ReadInTurnAsync(IReadOnlyList<ServerRun> seen)
    {
        await _reading.WaitAsync(_closing.Token).ConfigureAwait(false);
        try
        {
            (_, IReadOnlyList<ServerRun> changed) = await ReadAsync(asked: null, _closing.Token).ConfigureAwait(false);
            foreach (ServerRun run in changed.Intersect(seen))
            {
                run.Retire();
            }

            return [.. changed.Except(seen)];
        }
        finally
        {
            _reading.Release();
        }
    }

    private async Task ForgetWhenEndedAsync(ConnectionRef connection, ServerRun run)
    {
        await run.Ended.ConfigureAwait(false);
        lock (_gate)
        {
            if (_runs.GetValueOrDefault(connection) == run)
            {
                _runs.Remove(connection);
            }
        }
    }

    /// <summary>What the log calls the connection: 1 for the first one met since Saffron started, and so on. Its connection is the user's text.</summary>
    private int NumberOf(ConnectionRef connection)
    {
        lock (_gate)
        {
            if (!_numbers.TryGetValue(connection, out int number))
            {
                _numbers[connection] = number = _numbers.Count + 1;
            }

            return number;
        }
    }

    [LoggerMessage(EventId = 9012, Level = LogLevel.Warning, Message = "Not every connection's server had ended when Saffron closed")]
    private static partial void NotAllEnded(ILogger logger);

    [LoggerMessage(EventId = 9010, Level = LogLevel.Warning, Message = "Connection {Number}: not offered, {Code}")]
    private static partial void NotOffered(ILogger logger, int number, string code);

    [LoggerMessage(EventId = 9011, Level = LogLevel.Information, Message = "Connection {Number}: call ended, {Code}; {InputBytes} bytes in, {ResultCharacters} characters out, {ElapsedMilliseconds} ms")]
    private static partial void Called(ILogger logger, int number, string code, int inputBytes, int resultCharacters, long elapsedMilliseconds);
}
