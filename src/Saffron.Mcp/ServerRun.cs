using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;

namespace Saffron.Mcp;

/// <summary>A server's tools, or why there are none.</summary>
internal sealed record Listing(IReadOnlyList<ReadTool> Tools, int LeftOut, bool Incomplete, string? Problem);

/// <summary>
/// One start of one connection's server: its process, the client on its two streams, and the end of both (feature 0039, AC-12 to AC-16).
/// It starts once and ends once; a server that ended is another <see cref="ServerRun"/> later, never this one again.
///
/// The process is Saffron's own: a session leader with an environment and a folder of its own, ended by the system if Saffron dies, and on
/// record before it is sent a word. The library is given a transport of Saffron's over its streams only. It gets no logger and no handler: every request of a server's
/// to use the model, ask the user or list folders is answered "Method not found" by the library itself (spike V6).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "EndAsync frees the process and its streams; _slots and _stopping hold nothing to free, and a call still letting go of one would throw if it were disposed.")]
internal sealed partial class ServerRun
{
    private readonly ConnectionHost _host;
    private readonly IReadOnlyDictionary<string, string> _environment;
    private readonly ILogger _logger;
    private readonly SecretPrompt _prompt;
    private readonly Func<ServerRun, CancellationToken, Task<string?>> _lastLook;
    private readonly Action _changed;
    private readonly RunId _mark = new("connection-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _stopping = new();
    private readonly SemaphoreSlim _slots = new(ConnectionLimits.CallsAtOnce);
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task<string?> _launched;

    private Process? _process;
    private ProcessTree? _tree;
    private ServerTransport? _transport;

    /// <summary>The entries of the connection's project folders this start needed; null until that is known.</summary>
    private volatile IReadOnlyList<string>? _granted;
    private volatile IReadOnlyList<string> _notAllowed = [];
    private McpClient? _client;

    /// <summary>What this start's versions are made with, so none is another start's.</summary>
    private readonly string _secret = Guid.NewGuid().ToString("N");

    /// <summary>What a tool's definition is made with besides its own: which connection it is and how it is run.</summary>
    private readonly string _definedBy;

    /// <summary>The version each tool was last offered under, and the listing that was.</summary>
    private Dictionary<string, string> _offered = new(StringComparer.Ordinal);
    private long _offeredBy;
    private long _listings;
    private bool _marked;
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
        ConnectionDefinition definition, int number, IReadOnlyDictionary<string, string> environment, ConnectionHost host, ILogger logger,
        SecretPrompt prompt, Func<ServerRun, CancellationToken, Task<string?>> lastLook, Action changed)
    {
        _prompt = prompt;
        _lastLook = lastLook;
        _changed = changed;
        Definition = definition;
        Number = number;
        _environment = environment;
        _host = host;
        _logger = logger;
        _definedBy = definition.DefinedBy();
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

    /// <summary>How it stands, but for its tools.</summary>
    public ConnectionServerStatus Status
    {
        get
        {
            lock (_gate)
            {
                ConnectionServerStage stage = _endCode is not null ? ConnectionServerStage.Gone : _ready ? ConnectionServerStage.Running : ConnectionServerStage.Starting;
                return new ConnectionServerStatus(Definition, stage, _calls) { Problem = _excused ? null : _endCode, Folders = _excused ? [] : _notAllowed };
            }
        }
    }

    /// <summary>
    /// Whether this server is the one <paramref name="now"/> asks for: run in the same way, and given no folder of a project's that is no
    /// longer allowed. One it was not started with is nothing to it, once that can be told.
    /// </summary>
    public bool Serves(ConnectionDefinition now) =>
        now.RunsAs(Definition) && !(_granted ?? Definition.ProjectFolders).Except(now.ProjectFolders, StringComparer.Ordinal).Any();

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
        try
        {
            listing = await TimeLimit.RunAsync(token => Task.Run(() => PagesAsync(token), CancellationToken.None), ConnectionLimits.Offer, _host.Time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            listing = new Listing([], 0, false, CodeOf(failure, ConnectionCodes.NoAnswer));
        }

        if (listing.Problem is null)
        {
            Offer(asked, listing.Tools);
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
            _tree!.Remember();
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

            JsonElement result = await AskAsync(ServerTransport.CallMethod, new JsonObject { ["name"] = tool, ["arguments"] = JsonObject.Create(input) }, cancellationToken).ConfigureAwait(false);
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

            JsonElement result = await AskAsync(ServerTransport.ListMethod, parameters, cancellationToken).ConfigureAwait(false);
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
        using ServerTransport.OneRequest once = _transport!.Expect();
        try
        {
            JsonRpcResponse response = await _client!.SendRequestAsync(new JsonRpcRequest { Id = once.Id, Method = method, Params = parameters }, cancellationToken).ConfigureAwait(false);
            return ServerMessages.Element(response.Result);
        }
        catch (Exception failure) when (once.IsUnfinished || failure is ServerTransport.NotExpectedException)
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
        await Task.WhenAny(_process!.WaitForExitAsync(CancellationToken.None), _client!.Completion).ConfigureAwait(false);
        End(PassedLimit() ?? ConnectionCodes.Ended);
    }

    /// <summary>Starts the process and connects to it. Null, or why not. Never throws, and ends nothing: <see cref="EndAsync"/> does.</summary>
    private async Task<string?> LaunchAsync()
    {
        // Here, on a thread of its own: a folder of PATH can be on a network that does not answer.
        string? path = _environment.GetValueOrDefault(ConnectionEnvironment.PathVariable);
        if (CommandPath.Find(Definition.Command, path) is not string program)
        {
            return ConnectionCodes.CommandNotFound;
        }

        string folder = _host.Paths.ConnectionDirectory(ConnectionScope.FolderName(Definition.Ref));
        try
        {
            PrivateFiles.CreateDirectory(_host.Paths.ConnectionRoot);
            PrivateFiles.DeleteDirectoryOfAnother(folder);
            PrivateFiles.CreateDirectory(folder);
            ConnectionValuesRead read = await ReadValuesAsync().ConfigureAwait(false);
            if (read.Problem is string missing)
            {
                return missing;
            }

            Dictionary<string, string> values = read.Values.ToDictionary(value => value.Key, value => value.Value.Reveal(), StringComparer.Ordinal);
            ProgramVerdict verdict = ProgramRule.Check(
                program, Definition.Arguments, Definition.ProjectFolders, [.. values.Values], _environment.GetValueOrDefault("HOME"), folder, path, _host.Agents, _host.OpenRegular);
            _granted = verdict.Granted;
            _notAllowed = verdict.NotAllowed;
            if (verdict.Refusal is string refused)
            {
                return refused;
            }

            // Last of all: reading the values can have waited for the user.
            if (await _lastLook(this, _stopping.Token).ConfigureAwait(false) is string notNow)
            {
                return notNow;
            }

            _process = StartProcess(program, folder, values);
        }
        catch (OperationCanceledException)
        {
            // It is being ended, and that has its own code.
            return ConnectionCodes.NotStarted;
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

    /// <summary>A prompt the user leaves open holds nothing but this start, and ends with it.</summary>
    private async Task<ConnectionValuesRead> ReadValuesAsync()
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
        _transport = new ServerTransport(_process!.StandardInput.BaseStream, _process.StandardOutput.BaseStream, _host.Time, End);
        Task<McpClient>? connecting = null;
        McpClientOptions options = new()
        {
            ClientInfo = new Implementation { Name = "saffron", Version = typeof(ServerRun).Assembly.GetName().Version?.ToString(3) ?? "0" },
            InitializationTimeout = ConnectionLimits.Start,
            TimeProvider = _host.Time,
        };
        try
        {
            _client = await TimeLimit.RunAsync(
                token => connecting = Task.Run(() => McpClient.CreateAsync(_transport, options, loggerFactory: null, token), CancellationToken.None),
                ConnectionLimits.Start, _host.Time, _stopping.Token).ConfigureAwait(false);
            _tree!.Remember();
            return null;
        }
        catch (Exception failure)
        {
            // One that connects after all is not left behind.
            Forget(connecting!.ContinueWith(late => late.IsCompletedSuccessfully ? late.Result.DisposeAsync().AsTask() : Task.CompletedTask, TaskScheduler.Default).Unwrap());
            return CodeOf(failure, ConnectionCodes.NoAnswer);
        }
    }

    /// <param name="values">The one place they go: into the process's environment, before what Saffron sets, which none of them replaces (feature 0040, AC-13 and AC-16).</param>
    private Process StartProcess(string program, string folder, IReadOnlyDictionary<string, string> values)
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

            // Its three streams and nothing else Saffron has open.
            InheritedHandles = [],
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
        foreach ((string name, string value) in values)
        {
            info.Environment[name] = value;
        }

        foreach (string name in ConnectionEnvironment.Names)
        {
            if (_environment.TryGetValue(name, out string? value))
            {
                info.Environment[name] = value;
            }
        }

        // What the server starts by name is not Saffron's to check, so it finds none where agents write. No PATH, not an empty one: that
        // is the folder the program is in.
        if (_environment.TryGetValue(ConnectionEnvironment.PathVariable, out string? path))
        {
            string kept = ProgramRule.WithoutAgentFolders(path, _host.Agents);
            _ = info.Environment.Remove(ConnectionEnvironment.PathVariable);
            if (kept.Length > 0)
            {
                info.Environment[ConnectionEnvironment.PathVariable] = kept;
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
            string code = _endCode!;
            await _stopping.CancelAsync().ConfigureAwait(false);
            await _launched.ConfigureAwait(false);
            bool gone = true;
            if (_process is not null)
            {
                left = await EndProcessAsync(gently: code is ConnectionCodes.Changed or ConnectionCodes.Unavailable).ConfigureAwait(false);
                gone = _process.HasExited;
            }

            if (_marked && gone)
            {
                await _host.Marks.ForgetAsync(_mark).ConfigureAwait(false);
            }

            PrivateFiles.DeleteDirectoryOfAnother(_host.Paths.ConnectionDirectory(ConnectionScope.FolderName(Definition.Ref)));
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

    /// <summary>
    /// How many processes were still there after the server's own was gone. <paramref name="gently"/>: its input is closed first, which the
    /// protocol says ends a server, and it has a moment to finish what it was writing.
    /// </summary>
    private async Task<int> EndProcessAsync(bool gently)
    {
        if (gently && _client is not null && !_process!.HasExited)
        {
            // While it is there to have them: a child of one that has ended is nobody's.
            _tree!.Remember();
            if (_transport!.CloseInput())
            {
                await WithinAsync(_process.WaitForExitAsync(CancellationToken.None), ConnectionLimits.Close).ConfigureAwait(false);
            }
        }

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

            await WithinAsync(_process.WaitForExitAsync(CancellationToken.None), ConnectionLimits.End).ConfigureAwait(false);
        }

        int left = _tree?.Sweep() ?? 0;
        if (_client is not null)
        {
            // Its last words first: an answer already in the pipe when the server went is still an answer.
            await WithinAsync(_client.Completion, ConnectionLimits.End).ConfigureAwait(false);
            await WithinAsync(_client.DisposeAsync().AsTask(), ConnectionLimits.End).ConfigureAwait(false);
        }

        return left;
    }

    /// <summary>Waits for what a kill or a closed input should bring about, but not for ever: something out of reach may still hold the server's streams.</summary>
    private async Task WithinAsync(Task task, TimeSpan limit)
    {
        try
        {
            await task.WaitAsync(limit, _host.Time).ConfigureAwait(false);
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
