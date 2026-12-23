using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// The user's connections as running servers (feature 0039, stream A; ADR 0083). One <see cref="ServerRun"/> per connection at most: a
/// changed connection's old server is gone before its new one starts. The file is read again at each offer and call and when it is
/// written, and every start follows from the read it was decided on, one read at a time.
/// </summary>
/// <param name="environment">What a server's environment is made of (<see cref="ConnectionEnvironment.Capture"/>).</param>
public sealed partial class McpConnectionServers(ConnectionHost host, IReadOnlyDictionary<string, string> environment) : IConnectionServers
{
    private readonly ILogger _logger = host.Loggers.CreateLogger<McpConnectionServers>();
    private readonly SemaphoreSlim _reading = new(1);
    private readonly SemaphoreSlim _written = new(0, 1);
    private readonly CancellationTokenSource _closing = new();

    // Guards the fields below it.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ServerRun> _runs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private bool _closed;
    private IDisposable? _watch;
    private bool _following;

    public async Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return await Task.WhenAll(ids.Distinct(StringComparer.Ordinal).Select(id => Task.Run(() => OfferOneAsync(id, cancellationToken), CancellationToken.None))).ConfigureAwait(false);
    }

    public async Task<ConnectionCallResult> CallAsync(
        string id, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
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
                : await CallRunningAsync(id, tool, version, input, refusal, outcome, cancellationToken).ConfigureAwait(false);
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
        int number = NumberOf(id);
        long elapsed = (long)host.Time.GetElapsedTime(began).TotalMilliseconds;
        Called(_logger, number, code, size, length, elapsed);
        return result;
    }

    /// <inheritdoc cref="ServerRun.PlacesFree"/>
    internal int PlacesFree(string id)
    {
        lock (_gate)
        {
            return _runs[id].PlacesFree;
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

    private async Task<ConnectionOffer> OfferOneAsync(string id, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(ConnectionLimits.Offer, host.Time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        ConnectionOffer offer;
        try
        {
            offer = await ReadyAsync(id, either.Token, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            offer = new ConnectionOffer(id, [], ConnectionCodes.Late);
        }

        if (offer.Problem is not null)
        {
            int number = NumberOf(id);
            NotOffered(_logger, number, offer.Problem);
        }

        return offer;
    }

    /// <param name="waiting">Ends the wait: the turn was stopped, or its time for this connection is up.</param>
    /// <param name="stopped">The turn was stopped.</param>
    private async Task<ConnectionOffer> ReadyAsync(string id, CancellationToken waiting, CancellationToken stopped)
    {
        (ServerRun? run, string? problem) = await ObtainAsync(id, waiting).ConfigureAwait(false);
        problem ??= await run!.Started.WaitAsync(waiting).ConfigureAwait(false);
        if (problem is not null)
        {
            return new ConnectionOffer(id, [], problem);
        }

        // A listing has its own limit, past which a server that hangs is ended; the turn does not wait for that.
        Listing listing = await run!.ListAsync(stopped).WaitAsync(waiting).ConfigureAwait(false);

        // Two that would be offered under one name are both left out: which of them a call means could not be told.
        List<ConnectionTool> tools = [.. listing.Tools
            .Select(tool => new ConnectionTool(id, tool.Name, ConnectionToolNames.For(id, tool.Name), tool.Description, tool.InputSchema, tool.Definition, run.VersionOf(tool))
            {
                DescriptionIsCut = tool.DescriptionIsCut,
                DescriptionDigest = tool.DescriptionDigest,
                SchemaDigest = tool.SchemaDigest,
            })
            .GroupBy(tool => tool.OfferedName, StringComparer.Ordinal)
            .Where(same => same.Count() == 1)
            .Select(same => same.Single())];
        return new ConnectionOffer(id, tools, listing.Problem, listing.LeftOut + listing.Tools.Count - tools.Count, listing.Incomplete);
    }

    /// <summary>The connection's server, started when none runs; or why there is none. Waits for one that is ending.</summary>
    private async Task<(ServerRun? Run, string? Problem)> ObtainAsync(string id, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task ending;
            FollowTheFile();
            await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                (ConnectionsRead read, IReadOnlyList<ServerRun> changed) = await ReadAsync(cancellationToken).ConfigureAwait(false);
                EndLater(changed);
                if (read.Find(id) is not ConnectionDefinition definition)
                {
                    return (null, read.Explains(id) ? ConnectionCodes.FileProblem : ConnectionCodes.Unknown);
                }

                if (definition.EnvironmentNames.Count > 0)
                {
                    return (null, ConnectionCodes.NeedsValues);
                }

                lock (_gate)
                {
                    if (_closed)
                    {
                        return (null, ConnectionCodes.Unavailable);
                    }

                    if (!_runs.TryGetValue(id, out ServerRun? run) || run.Ended.IsCompleted)
                    {
                        run = new ServerRun(definition, NumberOf(id), environment, host, _logger);
                        _runs[id] = run;
                        _ = ForgetWhenEndedAsync(id, run);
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

    private async Task<ConnectionCallResult> CallRunningAsync(string id, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken)
    {
        ServerRun? run;
        await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (ConnectionsRead read, IReadOnlyList<ServerRun> changed) = await ReadAsync(cancellationToken).ConfigureAwait(false);
            EndLater(changed);
            if (read.Find(id) is null && read.Explains(id))
            {
                return new ConnectionCallFailed(ConnectionCodes.FileProblem);
            }

            lock (_gate)
            {
                run = _runs.GetValueOrDefault(id);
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
    /// Reads the file and holds each server it has no use for as it is now, one whose connection has a mistake included: no call reaches
    /// it until the file is right again. None is ended for it here, as the user may be in the middle of writing the file. Where agents
    /// can write the file, every server ends at once (infosec F-1). Under <see cref="_reading"/>.
    /// </summary>
    /// <returns>The file, and the servers whose connection is gone or is no longer the one they were started for.</returns>
    private async Task<(ConnectionsRead Read, IReadOnlyList<ServerRun> Changed)> ReadAsync(CancellationToken cancellationToken)
    {
        ConnectionsRead read = await host.Definitions.ReadAsync(cancellationToken).ConfigureAwait(false);
        ServerRun[] runs;
        lock (_gate)
        {
            runs = [.. _runs.Values];
        }

        List<ServerRun> changed = [];
        foreach (ServerRun run in runs)
        {
            string id = run.Definition.Id;
            if (read.AgentsCanWrite)
            {
                run.End(ConnectionCodes.FileProblem);
            }
            else if (read.Find(id) is ConnectionDefinition now ? run.Serves(now) : read.Explains(id))
            {
                run.Hold(read.Find(id) is null ? ConnectionCodes.FileProblem : null);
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
    private void FollowTheFile()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _watch ??= host.Definitions.Watch(Written);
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
            (_, IReadOnlyList<ServerRun> changed) = await ReadAsync(_closing.Token).ConfigureAwait(false);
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

    private async Task ForgetWhenEndedAsync(string id, ServerRun run)
    {
        await run.Ended.ConfigureAwait(false);
        lock (_gate)
        {
            if (_runs.GetValueOrDefault(id) == run)
            {
                _runs.Remove(id);
            }
        }
    }

    /// <summary>What the log calls the connection: 1 for the first one met since Saffron started, and so on. Its id is the user's text.</summary>
    private int NumberOf(string id)
    {
        lock (_gate)
        {
            if (!_numbers.TryGetValue(id, out int number))
            {
                _numbers[id] = number = _numbers.Count + 1;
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
