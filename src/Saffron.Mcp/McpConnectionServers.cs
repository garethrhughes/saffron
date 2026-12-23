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

    public async Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return await Task.WhenAll(ids.Distinct(StringComparer.Ordinal).Select(id => Task.Run(() => OfferOneAsync(id, cancellationToken), CancellationToken.None))).ConfigureAwait(false);
    }

    public async Task<ConnectionCallResult> CallAsync(string id, string tool, JsonElement input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(tool);
        long began = host.Time.GetTimestamp();
        int size = input.ValueKind == JsonValueKind.Object ? Encoding.UTF8.GetByteCount(input.GetRawText()) : 0;
        ConnectionCallResult result;
        try
        {
            result = input.ValueKind != JsonValueKind.Object || size > ConnectionLimits.MessageBytes
                ? new ConnectionCallFailed(ConnectionCodes.InputNotSent)
                : await CallRunningAsync(id, tool, input, cancellationToken).ConfigureAwait(false);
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

    public async ValueTask DisposeAsync()
    {
        ServerRun[] runs;
        lock (_gate)
        {
            _closed = true;
            runs = [.. _runs.Values];
            _watch?.Dispose();
            _watch = null;
        }

        await _closing.CancelAsync().ConfigureAwait(false);
        foreach (ServerRun run in runs)
        {
            run.End(ConnectionCodes.Unavailable);
        }

        await Task.WhenAll(runs.Select(run => run.Ended)).ConfigureAwait(false);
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
            .Select(tool => new ConnectionTool(id, tool.Name, ConnectionToolNames.For(id, tool.Name), tool.Description, tool.InputSchema))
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
            await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ConnectionsRead read = await ReadAsync(cancellationToken).ConfigureAwait(false);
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
                        FollowTheFile();
                        run = new ServerRun(definition, NumberOf(id), CommandPath.Find(definition.Command, environment.GetValueOrDefault(ConnectionEnvironment.PathVariable)), environment, host, _logger);
                        _runs[id] = run;
                        _ = ForgetWhenEndedAsync(id, run);
                        return (run, null);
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

    private async Task<ConnectionCallResult> CallRunningAsync(string id, string tool, JsonElement input, CancellationToken cancellationToken)
    {
        ServerRun? run;
        await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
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
            : await run.CallAsync(tool, input, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the file and retires each server whose connection is no longer the one it was started for. Under <see cref="_reading"/>.</summary>
    private async Task<ConnectionsRead> ReadAsync(CancellationToken cancellationToken)
    {
        ConnectionsRead read = await host.Definitions.ReadAsync(cancellationToken).ConfigureAwait(false);
        ServerRun[] runs;
        lock (_gate)
        {
            runs = [.. _runs.Values];
        }

        foreach (ServerRun run in runs)
        {
            if (read.Find(run.Definition.Id) is not ConnectionDefinition now || !now.RunsAs(run.Definition))
            {
                run.Retire();
            }
        }

        return read;
    }

    /// <summary>From the first server on, the file is read whenever it is written (AC-15). Under <see cref="_gate"/>.</summary>
    private void FollowTheFile()
    {
        if (_watch is not null || (_watch = host.Definitions.Watch(Written)) is null)
        {
            return;
        }

        _ = ReadWhenWrittenAsync();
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
                await _reading.WaitAsync(_closing.Token).ConfigureAwait(false);
                try
                {
                    await ReadAsync(_closing.Token).ConfigureAwait(false);
                }
                finally
                {
                    _reading.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Saffron closes.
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

    [LoggerMessage(EventId = 9010, Level = LogLevel.Warning, Message = "Connection {Number}: not offered, {Code}")]
    private static partial void NotOffered(ILogger logger, int number, string code);

    [LoggerMessage(EventId = 9011, Level = LogLevel.Information, Message = "Connection {Number}: call ended, {Code}; {InputBytes} bytes in, {ResultCharacters} characters out, {ElapsedMilliseconds} ms")]
    private static partial void Called(ILogger logger, int number, string code, int inputBytes, int resultCharacters, long elapsedMilliseconds);
}
