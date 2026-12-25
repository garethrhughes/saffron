using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;

namespace Saffron.Mcp;

/// <summary>A server's tools, or why there are none.</summary>
internal sealed record Listing(IReadOnlyList<ReadTool> Tools, int LeftOut, bool Incomplete, string? Problem);

/// <summary>
/// One start of one connection's server: its <see cref="IServerSide"/>, the client on it, and the end of both (feature 0039, AC-12 to AC-16).
/// It starts once and ends once; a server that ended is another <see cref="ServerRun"/> later, never this one again.
///
/// The library is given a transport of Saffron's only. It gets no logger and no handler: every request of a server's
/// to use the model, ask the user or list folders is answered "Method not found" by the library itself (spike V6).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "EndAsync frees the side it was given; _slots and _stopping hold nothing to free, and a call still letting go of one would throw if it were disposed.")]
internal sealed partial class ServerRun : IStart
{
    private readonly ConnectionHost _host;
    private readonly IServerSide _side;
    private readonly ILogger _logger;
    private readonly SecretPrompt _prompt;
    private readonly Func<ServerRun, CancellationToken, Task<string?>> _lastLook;
    private readonly Action _changed;
    private readonly CancellationTokenSource _stopping = new();
    private readonly SemaphoreSlim _slots = new(ConnectionLimits.CallsAtOnce);
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task<string?> _launched;

    private IServerTransport? _transport;
    private McpClient? _client;

    /// <summary>What this start's versions are made with, so none is another start's.</summary>
    private readonly string _secret = Guid.NewGuid().ToString("N");

    /// <summary>What a tool's definition is made with besides its own: which connection it is and how it is run.</summary>
    private readonly string _definedBy;

    /// <summary>The version each tool was last offered under, and the listing that was.</summary>
    private Dictionary<string, string> _offered = new(StringComparer.Ordinal);
    private long _offeredBy;
    private long _listings;
    private bool _ready;
    private int _calls;
    private string? _held;
    private string? _retired;
    private string? _endCode;
    private bool _excused;

    /// <param name="prompt">Whether the user just pressed for this start, so that the keychain may ask them to unlock it.</param>
    /// <param name="lastLook">Asked when all else is ready, just before the process is started: null, or the code why it is not to be after all.</param>
    /// <param name="changed">Told when how it stands is another, under its lock too.</param>
    public ServerRun(
        ConnectionDefinition definition, int number, IServerSide side, ConnectionHost host, ILogger logger,
        SecretPrompt prompt, Func<ServerRun, CancellationToken, Task<string?>> lastLook, Action changed)
    {
        _prompt = prompt;
        _lastLook = lastLook;
        _changed = changed;
        Definition = definition;
        Number = number;
        _side = side;
        _host = host;
        _logger = logger;
        _definedBy = definition.DefinedBy();
        _launched = Task.Run(LaunchAsync);
        Started = FollowAsync();
    }

    public ConnectionDefinition Definition { get; }

    public SecretPrompt Prompt => _prompt;

    /// <summary>The connection's number in the log, which never has its id.</summary>
    public int Number { get; }

    /// <summary>Completes when the server can be asked: null, or why it never could. Never throws.</summary>
    public Task<string?> Started { get; }

    /// <summary>Completes when nothing of it is left. Never throws.</summary>
    public Task Ended => _ended.Task;

    /// <summary>It takes nothing new: it is ending, or will when its calls are done.</summary>
    public bool Leaving
    {
        get
        {
            lock (_gate)
            {
                return _retired is not null || _endCode is not null;
            }
        }
    }

    /// <summary>How it stands, but for its tools.</summary>
    public ConnectionServerStatus Status
    {
        get
        {
            lock (_gate)
            {
                ConnectionServerStage stage = _endCode is not null ? ConnectionServerStage.Gone : _ready ? ConnectionServerStage.Running : ConnectionServerStage.Starting;
                return new ConnectionServerStatus(Definition, stage, _calls) { Problem = _excused ? null : _endCode, Folders = _excused ? [] : _side.NotAllowed };
            }
        }
    }

    /// <summary>Whether this server is the one <paramref name="now"/> asks for.</summary>
    public bool Serves(ConnectionDefinition now) => _side.Serves(now);

    /// <summary>
    /// Sends no call, with <paramref name="code"/> as the reason, until it is told null: the file as it was last read has no use for this
    /// server, or a mistake where it is.
    /// </summary>
    public void Hold(string? code)
    {
        lock (_gate)
        {
            _held = code;
        }
    }

    /// <summary>Its connection was changed or taken out of the file: ends it now, or when the last call that runs is done (AC-15).</summary>
    public void Retire()
    {
        lock (_gate)
        {
            _retired ??= ConnectionCodes.Changed;
            if (_calls == 0)
            {
                End(_retired);
            }
        }
    }

    /// <summary>The user changed what it was started with: one that runs is retired, and why one that ended did so is no longer said.</summary>
    public void Outdate()
    {
        lock (_gate)
        {
            if (_endCode is null)
            {
                Retire();
                return;
            }

            Excuse(_endCode);
        }
    }

    /// <summary>Why it ended is no longer said, if it was <paramref name="code"/>.</summary>
    public void Excuse(string code)
    {
        lock (_gate)
        {
            if (_endCode == code && !_excused)
            {
                _excused = true;
                _changed();
            }
        }
    }

    /// <summary>Ends it now, whatever runs. The first code given is the one that stands.</summary>
    public void End(string code)
    {
        lock (_gate)
        {
            if (_endCode is null)
            {
                _endCode = code;
                _ = Task.Run(EndAsync);
                _changed();
            }
        }
    }

    /// <summary>The user ends it: now, unless a call runs and that was not to be cut off. A call that is learns no more than that the server stopped.</summary>
    /// <returns>Whether it ends.</returns>
    public bool TryEnd(bool cutOffCalls)
    {
        lock (_gate)
        {
            if (_endCode is null && _calls > 0 && !cutOffCalls)
            {
                return false;
            }

            End(_calls > 0 ? ConnectionCodes.Ended : ConnectionCodes.Changed);
            return true;
        }
    }

    /// <summary>The server's tools as they are now, page by page (AC-16). Throws <see cref="OperationCanceledException"/> only for <paramref name="cancellationToken"/>.</summary>
    public async Task<Listing> ListAsync(CancellationToken cancellationToken)
    {
        long began = _host.Time.GetTimestamp();
        long asked = Interlocked.Increment(ref _listings);
        Listing listing;
        bool isOfTheWeb = false;
        try
        {
            listing = await TimeLimit.RunAsync(token => Task.Run(() => PagesAsync(token), CancellationToken.None), ConnectionLimits.Offer, _host.Time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            isOfTheWeb = WebFailure.In(failure) is not null;
            listing = new Listing([], 0, false, CodeOf(failure, ConnectionCodes.NoAnswer));
        }

        if (listing.Problem is null)
        {
            Offer(asked, listing.Tools);
        }

        if (listing.Problem == ConnectionCodes.NoAnswer || isOfTheWeb)
        {
            // It hangs, unless it is only busy: a server may take one thing at a time, and a call of another thread's is then the reason. A site that can't
            // be reached or wants another key says so here first, and the next offer asks it from the start.
            EndUnlessCalled(listing.Problem!);
        }

        _side.Remember();
        long elapsed = Elapsed(began);
        Listed(_logger, Number, listing.Problem ?? "ok", listing.Tools.Count, listing.LeftOut, elapsed);
        return listing;
    }

    /// <summary>How many calls could be sent now without waiting for another's place. For tests.</summary>
    internal int PlacesFree => _slots.CurrentCount;

    /// <summary>What a call of <paramref name="tool"/> must give back: this definition, from this start of the server.</summary>
    public string VersionOf(ReadTool tool) => Digest.Of([_secret, tool.Definition]);

    /// <summary>
    /// One call of a tool as it was offered under <paramref name="version"/>. Never throws. <paramref name="cancellationToken"/> and the
    /// time limit each send the server the protocol's cancel, by the library, and do not wait for what it makes of it.
    /// </summary>
    public async Task<ConnectionCallResult> CallAsync(
        string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (WhyNot(tool, version) is string refused)
            {
                return new ConnectionCallFailed(refused);
            }

            _calls++;
            _changed();
        }

        CallPlace place = new(_slots);
        try
        {
            ConnectionCallResult result = await ResultAsync().ConfigureAwait(false);
            outcome(result);
            return result;
        }
        finally
        {
            place.OutcomeIsKnown();
            _side.Remember();
            lock (_gate)
            {
                _calls--;
                _changed();
                if (_retired is not null && _calls == 0)
                {
                    End(_retired);
                }
            }
        }

        async Task<ConnectionCallResult> ResultAsync()
        {
            try
            {
                // On another thread: a server that does not read its input can hold the write, and must not hold Saffron.
                return await TimeLimit.RunAsync(
                    token => Task.Run(() => SendCallAsync(place, tool, version, input, refusal, token), CancellationToken.None), ConnectionLimits.Call, _host.Time, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                return new ConnectionCallCancelled();
            }
            catch (Exception failure)
            {
                return new ConnectionCallFailed(CodeOf(failure, ConnectionCodes.TimedOut));
            }
        }
    }

    /// <summary>Waits for the call's place and sends it. The place is not another's before the library is done with it, however long ago the caller was.</summary>
    private async Task<ConnectionCallResult> SendCallAsync(CallPlace place, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, CancellationToken cancellationToken)
    {
        await place.TakeAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await _side.PrepareAsync(cancellationToken).ConfigureAwait(false) is string notReady)
            {
                return new ConnectionCallFailed(notReady);
            }

            // It may have waited minutes for its place, so both are asked again: the caller first, as that takes time.
            if (await RefusalAsync(refusal, cancellationToken).ConfigureAwait(false) is string notNow)
            {
                return new ConnectionCallFailed(notNow);
            }

            lock (_gate)
            {
                if (WhyNot(tool, version) is string refused)
                {
                    return new ConnectionCallFailed(refused);
                }
            }

            JsonElement result = await AskAsync(RequestLedger.CallMethod, new JsonObject { ["name"] = tool, ["arguments"] = JsonObject.Create(input) }, cancellationToken).ConfigureAwait(false);
            return ServerMessages.Answer(result) is ConnectionAnswer answer ? answer : new ConnectionCallFailed(ConnectionCodes.ServerError);
        }
        finally
        {
            place.LibraryIsDone();
        }
    }

    /// <summary>The caller's last word: null, or the code why not. One that fails has not said yes.</summary>
    private static async Task<string?> RefusalAsync(Func<CancellationToken, Task<string?>> refusal, CancellationToken cancellationToken)
    {
        try
        {
            return await refusal(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return ConnectionCodes.NotAllowed;
        }
    }

    /// <summary>Why a call may not be sent now; null when it may. Under <see cref="_gate"/>.</summary>
    private string? WhyNot(string tool, string version) =>
        _retired ?? _endCode ?? _held ?? (_offered.TryGetValue(tool, out string? offered) && string.Equals(offered, version, StringComparison.Ordinal) ? null : ConnectionCodes.Changed);

    /// <summary>Takes a listing as what the server offers now, unless one asked for later has come already.</summary>
    private void Offer(long asked, IReadOnlyList<ReadTool> tools)
    {
        Dictionary<string, string> offered = new(StringComparer.Ordinal);
        foreach (ReadTool tool in tools)
        {
            offered[tool.Name] = VersionOf(tool);
        }

        lock (_gate)
        {
            if (asked > _offeredBy)
            {
                _offeredBy = asked;
                _offered = offered;
            }
        }
    }

    private async Task<Listing> PagesAsync(CancellationToken cancellationToken)
    {
        List<ReadTool> tools = [];
        int leftOut = 0;
        long bytes = 0;
        string? cursor = null;
        for (int page = 0; page < ConnectionLimits.ToolPages; page++)
        {
            JsonObject parameters = [];
            if (cursor is not null)
            {
                parameters["cursor"] = cursor;
            }

            JsonElement result = await AskAsync(RequestLedger.ListMethod, parameters, cancellationToken).ConfigureAwait(false);
            bytes += JsonMarshal.GetRawUtf8Value(result).Length;
            if (ServerMessages.Page(result, ConnectionLimits.Tools - tools.Count, _definedBy) is not ToolPage read)
            {
                return new Listing([], 0, false, ConnectionCodes.ServerError);
            }

            tools.AddRange(read.Tools);
            leftOut += read.LeftOut;
            if (read.Next is null)
            {
                return new Listing(tools, leftOut, false, null);
            }

            if (tools.Count == ConnectionLimits.Tools || bytes > ConnectionLimits.ListingBytes)
            {
                break;
            }

            cursor = read.Next;
        }

        return new Listing(tools, leftOut, true, null);
    }

    /// <summary>
    /// One request and its result, as JSON. It is sent once: when its result doesn't finish it, or the library would send it again, this throws
    /// <see cref="AskedForMoreException"/>. The library sends the server a cancel when <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    private async Task<JsonElement> AskAsync(string method, JsonObject parameters, CancellationToken cancellationToken)
    {
        using RequestLedger.OneRequest once = _transport!.Requests.Expect();
        try
        {
            JsonRpcResponse response = await _client!.SendRequestAsync(new JsonRpcRequest { Id = once.Id, Method = method, Params = parameters }, cancellationToken).ConfigureAwait(false);
            return ServerMessages.Element(response.Result);
        }
        catch (Exception failure) when (once.IsUnfinished || failure is NotExpectedException)
        {
            throw new AskedForMoreException();
        }
    }

    /// <summary>What went wrong, as one of Saffron's codes. An exception's text can hold what the server sent: it goes nowhere, and its type to the log.</summary>
    /// <param name="limitCode">The code for a time limit that passed.</param>
    private string CodeOf(Exception failure, string limitCode)
    {
        string kind = failure.GetType().Name;
        NotAnswered(_logger, Number, kind);
        if (PassedLimit() is string passed)
        {
            return passed;
        }

        if (failure is AskedForMoreException)
        {
            return ConnectionCodes.AsksForMore;
        }

        if (WebFailure.In(failure) is WebFailure web)
        {
            return web.Code;
        }

        if (failure is McpProtocolException { ErrorCode: McpErrorCode.InvalidParams })
        {
            return ConnectionCodes.InputRefused;
        }

        if (failure is McpProtocolException)
        {
            return ConnectionCodes.ServerError;
        }

        if (HasGone())
        {
            lock (_gate)
            {
                return _endCode ?? ConnectionCodes.Ended;
            }
        }

        return failure switch
        {
            TimeoutException => limitCode,

            // Cancelled by neither the caller nor a limit, or a stream that failed: the library's session is over.
            IOException or OperationCanceledException => ConnectionCodes.Ended,
            _ => ConnectionCodes.ServerError,
        };
    }

    /// <summary>The limit the server passed that ends it, as a code; null when it passed none.</summary>
    private string? PassedLimit() => _transport?.Code;

    private bool HasGone()
    {
        lock (_gate)
        {
            if (_endCode is not null)
            {
                return true;
            }
        }

        return _client?.Completion.IsCompleted == true || _side.HasGone;
    }

    private void EndUnlessCalled(string code)
    {
        lock (_gate)
        {
            if (_calls == 0)
            {
                End(code);
            }
        }
    }

    /// <summary>Waits for the launch, then watches the server until it goes, or ends what the launch left.</summary>
    private async Task<string?> FollowAsync()
    {
        long began = _host.Time.GetTimestamp();
        string? problem = await _launched.ConfigureAwait(false);
        if (problem is not null)
        {
            End(problem);
            await Ended.ConfigureAwait(false);
            lock (_gate)
            {
                return _endCode;
            }
        }

        long elapsed = Elapsed(began);
        StartedAfter(_logger, Number, elapsed);
        lock (_gate)
        {
            _ready = true;
            _changed();
        }

        _ = WatchAsync();
        return null;
    }

    private async Task WatchAsync()
    {
        await Task.WhenAny(_side.Gone, _client!.Completion).ConfigureAwait(false);
        End(PassedLimit() ?? ConnectionCodes.Ended);
    }

    /// <summary>Opens the way to the server and connects to it. Null, or why not. Never throws, and ends nothing: <see cref="EndAsync"/> does.</summary>
    private async Task<string?> LaunchAsync()
    {
        (_transport, string? problem) = await _side.OpenAsync(this, End, _stopping.Token).ConfigureAwait(false);
        return problem ?? await ConnectAsync().ConfigureAwait(false);
    }

    public Task<string?> LastLookAsync(CancellationToken cancellationToken) => _lastLook(this, cancellationToken);

    /// <summary>A prompt the user leaves open holds nothing but this start, and ends with it.</summary>
    public async Task<ConnectionValuesRead> ValuesAsync()
    {
        try
        {
            return await _host.Values.ReadAsync(Definition, _prompt, _stopping.Token).WaitAsync(_stopping.Token).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            return new ConnectionValuesRead(new Dictionary<string, SecretText>(), ConnectionCodes.NeedsValues);
        }
    }

    private async Task<string?> ConnectAsync()
    {
        Task<McpClient>? connecting = null;
        McpClientOptions options = new()
        {
            ClientInfo = new Implementation { Name = "saffron", Version = _side.ClientVersion },
            InitializationTimeout = ConnectionLimits.Start,
            TimeProvider = _host.Time,
        };
        try
        {
            _client = await TimeLimit.RunAsync(
                token => connecting = Task.Run(() => McpClient.CreateAsync(_transport!, options, loggerFactory: null, token), CancellationToken.None),
                ConnectionLimits.Start, _host.Time, _stopping.Token).ConfigureAwait(false);
            _side.Remember();
            return null;
        }
        catch (Exception failure)
        {
            // One that connects after all is not left behind.
            LooseEnds.Forget(connecting!.ContinueWith(late => late.IsCompletedSuccessfully ? late.Result.DisposeAsync().AsTask() : Task.CompletedTask, TaskScheduler.Default).Unwrap());
            return CodeOf(failure, ConnectionCodes.NoAnswer);
        }
    }

    /// <summary>Ends the server, whatever it is. Runs once. Never throws.</summary>
    private async Task EndAsync()
    {
        try
        {
            string code = _endCode!;
            await _stopping.CancelAsync().ConfigureAwait(false);
            await _launched.ConfigureAwait(false);
            await _side.EndAsync(code, _client).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            NotTidied(_logger, Number, failure.GetType().Name);
        }
        finally
        {
            _side.Dispose();
            ServerEnded(_logger, Number, _endCode!, _side.Left);
            _ended.TrySetResult();
        }
    }

    private long Elapsed(long began) => (long)_host.Time.GetElapsedTime(began).TotalMilliseconds;

    [LoggerMessage(EventId = 9000, Level = LogLevel.Information, Message = "Connection {Number}: server ready after {ElapsedMilliseconds} ms")]
    private static partial void StartedAfter(ILogger logger, int number, long elapsedMilliseconds);

    [LoggerMessage(EventId = 9001, Level = LogLevel.Information, Message = "Connection {Number}: server gone, {Code}; {Left} processes of it ended after it")]
    private static partial void ServerEnded(ILogger logger, int number, string code, int left);

    [LoggerMessage(EventId = 9002, Level = LogLevel.Information, Message = "Connection {Number}: tools listed, {Code}, {Count} read, {LeftOut} left out, {ElapsedMilliseconds} ms")]
    private static partial void Listed(ILogger logger, int number, string code, int count, int leftOut, long elapsedMilliseconds);

    [LoggerMessage(EventId = 9003, Level = LogLevel.Warning, Message = "Connection {Number}: its record or folder could not be taken away: {Failure}")]
    private static partial void NotTidied(ILogger logger, int number, string failure);

    [LoggerMessage(EventId = 9004, Level = LogLevel.Debug, Message = "Connection {Number}: a question had no answer: {Failure}")]
    private static partial void NotAnswered(ILogger logger, int number, string failure);
}
