using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;

namespace Saffron.Mcp;

/// <summary>A server's tools, or why there are none.</summary>
internal sealed record Listing(IReadOnlyList<ReadTool> Tools, int LeftOut, bool Incomplete, string? Problem);

/// <summary>
/// One start of one connection's server: its process, the client on its two streams, and the end of both (feature 0039, AC-12 to AC-16).
/// It starts once and ends once; a server that ended is another <see cref="ServerRun"/> later, never this one again.
///
/// The process is Saffron's own: a session leader with an environment and a folder of its own, ended by the system if Saffron dies, and on
/// record before it is sent a word. The library is given its streams only. It gets no logger and no handler: every request of a server's
/// to use the model, ask the user or list folders is answered "Method not found" by the library itself (spike V6).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "EndAsync frees the process and its streams; _slots and _stopping hold nothing to free, and a call still letting go of one would throw if it were disposed.")]
internal sealed partial class ServerRun
{
    private const string ListMethod = "tools/list";
    private const string CallMethod = "tools/call";

    private readonly ConnectionHost _host;
    private readonly string? _program;
    private readonly IReadOnlyDictionary<string, string> _environment;
    private readonly ILogger _logger;
    private readonly RunId _mark = new("connection-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _stopping = new();
    private readonly SemaphoreSlim _slots = new(ConnectionLimits.CallsAtOnce);
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task<string?> _launched;

    private Process? _process;
    private CappedStream? _output;
    private ProcessTree? _tree;
    private McpClient? _client;
    private bool _marked;
    private int _calls;
    private string? _retired;
    private string? _endCode;

    /// <param name="program">The program's absolute path; null when it was not found, and the run ends as that.</param>
    public ServerRun(ConnectionDefinition definition, int number, string? program, IReadOnlyDictionary<string, string> environment, ConnectionHost host, ILogger logger)
    {
        Definition = definition;
        Number = number;
        _program = program;
        _environment = environment;
        _host = host;
        _logger = logger;
        _launched = Task.Run(LaunchAsync);
        Started = FollowAsync();
    }

    public ConnectionDefinition Definition { get; }

    /// <summary>The connection's number in the log, which never has its id.</summary>
    public int Number { get; }

    /// <summary>Completes when the server can be asked: null, or why it never could. Never throws.</summary>
    public Task<string?> Started { get; }

    /// <summary>Completes when the process and its record are gone. Never throws.</summary>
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

    /// <summary>Ends it now, whatever runs. The first code given is the one that stands.</summary>
    public void End(string code)
    {
        lock (_gate)
        {
            if (_endCode is null)
            {
                _endCode = code;
                _ = Task.Run(EndAsync);
            }
        }
    }

    /// <summary>The server's tools as they are now, page by page (AC-16). Throws <see cref="OperationCanceledException"/> only for <paramref name="cancellationToken"/>.</summary>
    public async Task<Listing> ListAsync(CancellationToken cancellationToken)
    {
        long began = _host.Time.GetTimestamp();
        CancellationTokenSource limit = new(ConnectionLimits.Offer, _host.Time);
        CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        Task<Listing> pages = Task.Run(() => PagesAsync(either.Token), CancellationToken.None);
        Listing listing;
        try
        {
            listing = await pages.WaitAsync(either.Token).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            listing = new Listing([], 0, false, CodeOf(failure, limit.IsCancellationRequested ? ConnectionCodes.NoAnswer : null));
        }
        finally
        {
            DisposeAfter(pages, either, limit);
        }

        if (listing.Problem == ConnectionCodes.NoAnswer)
        {
            // It hangs, unless it is only busy: a server may take one thing at a time, and a call of another thread's is then the reason.
            EndUnlessCalled(ConnectionCodes.NoAnswer);
        }

        _tree!.Remember();
        long elapsed = Elapsed(began);
        Listed(_logger, Number, listing.Problem ?? "ok", listing.Tools.Count, listing.LeftOut, elapsed);
        return listing;
    }

    /// <summary>
    /// One call. Never throws. <paramref name="cancellationToken"/> and the time limit each send the server the protocol's cancel, by the
    /// library, and do not wait for what it makes of it.
    /// </summary>
    public async Task<ConnectionCallResult> CallAsync(string tool, JsonElement input, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_retired is not null || _endCode is not null)
            {
                return new ConnectionCallFailed(_retired ?? _endCode!);
            }

            _calls++;
        }

        try
        {
            return await SendCallAsync(tool, input, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _tree!.Remember();
            lock (_gate)
            {
                _calls--;
                if (_retired is not null && _calls == 0)
                {
                    End(_retired);
                }
            }
        }
    }

    private async Task<ConnectionCallResult> SendCallAsync(string tool, JsonElement input, CancellationToken cancellationToken)
    {
        CancellationTokenSource limit = new(ConnectionLimits.Call, _host.Time);
        CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        Task<JsonElement>? sent = null;
        try
        {
            await _slots.WaitAsync(either.Token).ConfigureAwait(false);

            // On another thread: a server that does not read its input can hold the write, and must not hold Saffron.
            sent = Task.Run(() => AskAsync(CallMethod, new JsonObject { ["name"] = tool, ["arguments"] = JsonObject.Create(input) }, either.Token), CancellationToken.None);
            _ = sent.ContinueWith(_ => _slots.Release(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            JsonElement result = await sent.WaitAsync(either.Token).ConfigureAwait(false);
            return ServerMessages.Answer(result) is ConnectionAnswer answer ? answer : new ConnectionCallFailed(ConnectionCodes.ServerError);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            return new ConnectionCallCancelled();
        }
        catch (Exception failure)
        {
            return new ConnectionCallFailed(CodeOf(failure, limit.IsCancellationRequested ? ConnectionCodes.TimedOut : null));
        }
        finally
        {
            DisposeAfter(sent ?? Task.CompletedTask, either, limit);
        }
    }

    private async Task<Listing> PagesAsync(CancellationToken cancellationToken)
    {
        List<ReadTool> tools = [];
        int leftOut = 0;
        string? cursor = null;
        for (int page = 0; page < ConnectionLimits.ToolPages; page++)
        {
            JsonObject parameters = [];
            if (cursor is not null)
            {
                parameters["cursor"] = cursor;
            }

            if (ServerMessages.Page(await AskAsync(ListMethod, parameters, cancellationToken).ConfigureAwait(false)) is not ToolPage read)
            {
                return new Listing([], 0, false, ConnectionCodes.ServerError);
            }

            foreach (ReadTool? tool in read.Tools)
            {
                if (tool is null || tools.Count == ConnectionLimits.Tools)
                {
                    leftOut++;
                }
                else
                {
                    tools.Add(tool);
                }
            }

            if (read.Next is null)
            {
                return new Listing(tools, leftOut, false, null);
            }

            if (tools.Count == ConnectionLimits.Tools)
            {
                break;
            }

            cursor = read.Next;
        }

        return new Listing(tools, leftOut, true, null);
    }

    /// <summary>One request and its result, as JSON. The library sends the server a cancel when <paramref name="cancellationToken"/> is cancelled.</summary>
    private async Task<JsonElement> AskAsync(string method, JsonObject parameters, CancellationToken cancellationToken)
    {
        JsonRpcResponse response = await _client!.SendRequestAsync(new JsonRpcRequest { Method = method, Params = parameters }, cancellationToken).ConfigureAwait(false);
        return ServerMessages.Element(response.Result);
    }

    /// <summary>What went wrong, as one of Saffron's codes. An exception's text can hold what the server sent: it goes nowhere, and its type to the log.</summary>
    /// <param name="limitCode">The code of the time limit that passed; null when none did.</param>
    private string CodeOf(Exception failure, string? limitCode)
    {
        string kind = failure.GetType().Name;
        NotAnswered(_logger, Number, kind);
        if (_output?.Passed == true)
        {
            return ConnectionCodes.MessageTooLarge;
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

        // Cancelled by neither the caller nor a limit, or a stream that failed: the library's session is over.
        return limitCode ?? (failure is IOException or OperationCanceledException ? ConnectionCodes.Ended : ConnectionCodes.ServerError);
    }

    private bool HasGone()
    {
        lock (_gate)
        {
            if (_endCode is not null)
            {
                return true;
            }
        }

        return _client?.Completion.IsCompleted == true || _process?.HasExited == true;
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
        _ = WatchAsync();
        return null;
    }

    private async Task WatchAsync()
    {
        await Task.WhenAny(_process!.WaitForExitAsync(CancellationToken.None), _client!.Completion).ConfigureAwait(false);
        End(_output!.Passed ? ConnectionCodes.MessageTooLarge : ConnectionCodes.Ended);
    }

    /// <summary>Starts the process and connects to it. Null, or why not. Never throws, and ends nothing: <see cref="EndAsync"/> does.</summary>
    private async Task<string?> LaunchAsync()
    {
        if (_program is null)
        {
            return ConnectionCodes.CommandNotFound;
        }

        string folder = _host.Paths.ConnectionDirectory(Definition.Id);
        try
        {
            PrivateFiles.CreateDirectory(_host.Paths.ConnectionRoot);
            PrivateFiles.DeleteDirectory(folder);
            PrivateFiles.CreateDirectory(folder);
            _process = StartProcess(_program, folder);
        }
        catch (Exception failure) when (failure is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            return ConnectionCodes.NotStarted;
        }

        // Read and thrown away (AC-14): it can hold anything, and a server whose error output nobody reads stops when the pipe is full.
        Forget(_process.StandardError.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None));
        if (_host.Processes.BootId is not string boot || _host.Processes.Read(_process.Id) is not ProcessFacts facts)
        {
            return _process.HasExited ? ConnectionCodes.Ended : ConnectionCodes.NotRecorded;
        }

        _tree = new ProcessTree(_host.Processes, _process.Id, facts.UserId, facts.StartTicks);
        try
        {
            await _host.Marks.NoteAsync(new ProcessMark(_mark, _process.Id, _process.Id, facts.StartTicks, boot), _stopping.Token).ConfigureAwait(false);
            _marked = true;
        }
        catch (Exception)
        {
            // Whatever stopped the write, a process no sweep would find is not kept. The row may be there all the same.
            _marked = true;
            return ConnectionCodes.NotRecorded;
        }

        return await ConnectAsync().ConfigureAwait(false);
    }

    private async Task<string?> ConnectAsync()
    {
        _output = new CappedStream(_process!.StandardOutput.BaseStream, ConnectionLimits.MessageBytes);
        CancellationTokenSource limit = new(ConnectionLimits.Start, _host.Time);
        CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, _stopping.Token);
        McpClientOptions options = new()
        {
            ClientInfo = new Implementation { Name = "saffron", Version = typeof(ServerRun).Assembly.GetName().Version?.ToString(3) ?? "0" },
            InitializationTimeout = ConnectionLimits.Start,
            TimeProvider = _host.Time,
        };
        Task<McpClient> connecting = Task.Run(
            () => McpClient.CreateAsync(new StreamClientTransport(_process.StandardInput.BaseStream, _output), options, loggerFactory: null, either.Token), CancellationToken.None);
        try
        {
            _client = await connecting.WaitAsync(either.Token).ConfigureAwait(false);
            _tree!.Remember();
            return null;
        }
        catch (Exception failure)
        {
            // One that connects after all is not left behind.
            Forget(connecting.ContinueWith(late => late.IsCompletedSuccessfully ? late.Result.DisposeAsync().AsTask() : Task.CompletedTask, TaskScheduler.Default).Unwrap());
            return CodeOf(failure, limit.IsCancellationRequested || failure is TimeoutException ? ConnectionCodes.NoAnswer : null);
        }
        finally
        {
            DisposeAfter(connecting, either, limit);
        }
    }

    private Process StartProcess(string program, string folder)
    {
        ProcessStartInfo info = new(program, Definition.Arguments)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,

            // As the runtime's CLI (ADR 0025, point 9): a session leader, so its session and group are its pid; ended by the system when
            // Saffron ends, however it ends.
            StartDetached = true,
        };
        if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
        {
            info.KillOnParentExit = true;
        }
        else
        {
            throw new PlatformNotSupportedException("A server that would outlive Saffron is not started.");
        }

        info.Environment.Clear();
        foreach (string name in ConnectionEnvironment.Names)
        {
            if (_environment.TryGetValue(name, out string? value))
            {
                info.Environment[name] = value;
            }
        }

        return Process.Start(info) ?? throw new InvalidOperationException("No process was started.");
    }

    /// <summary>Ends the process and everything it started, then takes its record and its folder away. Runs once. Never throws.</summary>
    private async Task EndAsync()
    {
        int left = 0;
        try
        {
            await _stopping.CancelAsync().ConfigureAwait(false);
            await _launched.ConfigureAwait(false);
            bool gone = true;
            if (_process is not null)
            {
                left = await EndProcessAsync().ConfigureAwait(false);
                gone = _process.HasExited;
            }

            if (_marked && gone)
            {
                await _host.Marks.ForgetAsync(_mark).ConfigureAwait(false);
            }

            PrivateFiles.DeleteDirectory(_host.Paths.ConnectionDirectory(Definition.Id));
        }
        catch (Exception failure)
        {
            // The record stays for the next start's sweep, or the folder for the next start of this connection or of Saffron.
            NotTidied(_logger, Number, failure.GetType().Name);
        }
        finally
        {
            _process?.Dispose();
            ServerEnded(_logger, Number, _endCode!, left);
            _ended.TrySetResult();
        }
    }

    /// <summary>How many processes were still there after the server's own was gone.</summary>
    private async Task<int> EndProcessAsync()
    {
        if (!_process!.HasExited)
        {
            if (_tree is null)
            {
                _process.Kill(entireProcessTree: true);
            }
            else
            {
                _tree.Kill();
            }

            await WithinAsync(_process.WaitForExitAsync(CancellationToken.None)).ConfigureAwait(false);
        }

        int left = _tree?.Sweep() ?? 0;
        if (_client is not null)
        {
            // Its last words first: an answer already in the pipe when the server went is still an answer.
            await WithinAsync(_client.Completion).ConfigureAwait(false);
            await WithinAsync(_client.DisposeAsync().AsTask()).ConfigureAwait(false);
        }

        return left;
    }

    /// <summary>Waits for what a kill has brought about, but not for ever: something out of reach may still hold the server's streams.</summary>
    private async Task WithinAsync(Task task)
    {
        try
        {
            await task.WaitAsync(ConnectionLimits.End, _host.Time).ConfigureAwait(false);
        }
        catch (Exception)
        {
            Forget(task);
        }
    }

    private long Elapsed(long began) => (long)_host.Time.GetElapsedTime(began).TotalMilliseconds;

    /// <summary>Lets go of a task whose failure says nothing new, so it is not reported as one nobody saw.</summary>
    private static void Forget(Task task) =>
        _ = task.ContinueWith(static done => _ = done.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    /// <summary>
    /// The library may still use a token after the wait for it was given up. Called once that wait is over, never before it: a task that
    /// is quick would have the token's source disposed while the wait still asks for it.
    /// </summary>
    private static void DisposeAfter(Task task, CancellationTokenSource first, CancellationTokenSource second)
    {
        Forget(task);
        _ = task.ContinueWith(
            _ =>
            {
                first.Dispose();
                second.Dispose();
            },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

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
