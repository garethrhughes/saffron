using System.ComponentModel;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Saffron.Providers.ClaudeCode.Processes;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>The recorded CLI output under Fixtures/, with the session and the working directory filled in.</summary>
public static class Recorded
{
    public const string Session = "5b0c2f6e-3a1d-4c7e-9f20-8d4b6a1e7c35";
    public const string WorkingDirectory = "/data/scratch/0193a6f0c0de7000a000000000000001";

    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static IReadOnlyList<string> AllFiles => Directory.GetFiles(Folder, "*.jsonl");

    /// <summary>The init line the CLI writes under the spawn contract.</summary>
    public static string Init(string session = Session, string cwd = WorkingDirectory) => Lines("init", session, cwd)[0];

    /// <summary>The lines of a recorded turn after its init.</summary>
    public static string[] Lines(string name, string session = Session, string cwd = WorkingDirectory) =>
        [.. File.ReadAllLines(Path.Combine(Folder, name + ".jsonl")).Select(line => line.Replace("{{session}}", session, StringComparison.Ordinal).Replace("{{cwd}}", cwd, StringComparison.Ordinal))];

    /// <summary>A whole recorded turn: the conforming init, then the lines of <paramref name="name"/>.</summary>
    public static string[] Turn(string name) => [Init(), .. Lines(name)];
}

/// <summary>Single parts of a recorded fixture, read through the adapter's own parser (feature 0004's project fixtures).</summary>
public static class Fixture
{
    /// <summary>The input of the first complete tool call in <paramref name="file"/> (a <c>*.jsonl</c> name) whose input holds <paramref name="holding"/>.</summary>
    public static string ToolUseInput(string file, string holding = "") =>
        Parsed(file).OfType<AssistantLine>().SelectMany(line => line.ToolUses).First(use => use.InputJson.Contains(holding, StringComparison.Ordinal)).InputJson;

    /// <summary>The text of the first tool result in <paramref name="file"/>.</summary>
    public static string ToolResultText(string file) =>
        Parsed(file).OfType<ToolResultLine>().SelectMany(line => line.Results).First().Text;

    /// <summary>The first tool result in <paramref name="file"/>.</summary>
    public static ToolResultBlock ToolResult(string file) =>
        Parsed(file).OfType<ToolResultLine>().SelectMany(line => line.Results).First();

    private static IEnumerable<StreamLine> Parsed(string file) =>
        Recorded.Lines(Path.GetFileNameWithoutExtension(file)).Select(StreamLineParser.Parse);
}

/// <summary>Captures what the adapter would have started, and hands back a process the test scripts.</summary>
public sealed class FakeProcessLauncher : IProcessLauncher
{
    private readonly Queue<Func<ProcessStart, FakeChildProcess>> _next = new();
    private int _nextPid = 40_000;

    /// <summary>Called with each process the moment it is started, with its pid set, before it is handed back.</summary>
    public Action<FakeChildProcess, ProcessStart>? Started { get; set; }

    public List<ProcessStart> Starts { get; } = [];

    public List<FakeChildProcess> Processes { get; } = [];

    /// <summary>When set, starting fails the way a missing program does.</summary>
    public bool ProgramIsMissing { get; set; }

    /// <summary>Called with each start, before the process is handed back.</summary>
    public Action<ProcessStart>? OnStart { get; set; }

    public FakeChildProcess Enqueue(params string[] output)
    {
        FakeChildProcess process = new();
        foreach (string line in output)
        {
            process.Emit(line);
        }

        _next.Enqueue(_ => process);
        return process;
    }

    /// <summary>The next process is this one, whose output the test writes as it goes.</summary>
    public void EnqueueProcess(FakeChildProcess process) => _next.Enqueue(_ => process);

    /// <summary>The next process writes what <paramref name="output"/> makes of what it was started with (its session id, its folders).</summary>
    public void EnqueueFor(Func<ProcessStart, IEnumerable<string>> output, Action<FakeChildProcess>? configure = null)
    {
        _next.Enqueue(start =>
        {
            FakeChildProcess process = new();
            configure?.Invoke(process);
            foreach (string line in output(start))
            {
                process.Emit(line);
            }

            return process;
        });
    }

    public IChildProcess Start(ProcessStart start)
    {
        Starts.Add(start);
        OnStart?.Invoke(start);
        if (ProgramIsMissing)
        {
            throw new Win32Exception(2, "No such file or directory");
        }

        FakeChildProcess process = _next.Count > 0 ? _next.Dequeue()(start) : new FakeChildProcess();
        process.Id = Interlocked.Increment(ref _nextPid);
        Processes.Add(process);
        Started?.Invoke(process, start);
        return process;
    }
}

/// <summary>A child process made of queues. By default it exits with code 0 when its standard input is closed, as the CLI does (S3).</summary>
public sealed class FakeChildProcess : IChildProcess
{
    private readonly Channel<string?> _output = Channel.CreateUnbounded<string?>();
    private readonly Channel<string?> _errors = Channel.CreateUnbounded<string?>();
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _firstInput = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _inputClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _killed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _interrupted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _gate = new();
    private readonly List<string> _input = [];

    /// <summary>Set to false for a process that ignores its standard input closing.</summary>
    public bool ExitsWhenInputCloses { get; set; } = true;

    /// <summary>
    /// Set to false for a process still alive after its tree is killed (a real one is reaped later), so a request
    /// written after the kill is seen. It then exits when its input closes, as before.
    /// </summary>
    public bool ExitsWhenKilled { get; set; } = true;

    /// <summary>What it writes when it is asked to interrupt. Empty for a process that does not answer.</summary>
    public IReadOnlyList<string> AnswerToInterrupt { get; set; } = [];

    public IReadOnlyList<string> Input
    {
        get
        {
            lock (_gate)
            {
                return [.. _input];
            }
        }
    }

    public Task FirstInput => _firstInput.Task;

    public Task InputClosed => _inputClosed.Task;

    public Task Killed => _killed.Task;

    public Task Interrupted => _interrupted.Task;

    public bool WasKilled => _killed.Task.IsCompleted;

    public bool HasExited => _exit.Task.IsCompleted;

    /// <summary>Its pid, given by the launcher when it is started.</summary>
    public int Id { get; set; }

    public void Emit(string line) => _output.Writer.TryWrite(line);

    public void EmitError(string line) => _errors.Writer.TryWrite(line);

    /// <summary>The process ends: both output streams end, and waiting for its exit completes.</summary>
    public void Exit(int code)
    {
        _output.Writer.TryComplete();
        _errors.Writer.TryComplete();
        _exit.TrySetResult(code);
    }

    public ValueTask WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _input.Add(line);
        }

        _firstInput.TrySetResult();
        if (line.Contains("\"interrupt\"", StringComparison.Ordinal))
        {
            foreach (string answer in AnswerToInterrupt)
            {
                Emit(answer);
            }

            _interrupted.TrySetResult();
        }

        return ValueTask.CompletedTask;
    }

    public void CloseInput()
    {
        _inputClosed.TrySetResult();
        if (ExitsWhenInputCloses)
        {
            Exit(0);
        }
    }

    public async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) =>
        await _output.Reader.WaitToReadAsync(cancellationToken) && _output.Reader.TryRead(out string? line) ? line : null;

    public async ValueTask<string?> ReadErrorLineAsync(CancellationToken cancellationToken) =>
        await _errors.Reader.WaitToReadAsync(cancellationToken) && _errors.Reader.TryRead(out string? line) ? line : null;

    public Task<int> WaitForExitAsync(CancellationToken cancellationToken) => _exit.Task.WaitAsync(cancellationToken);

    public void KillTree()
    {
        if (!HasExited)
        {
            _killed.TrySetResult();
            if (ExitsWhenKilled)
            {
                Exit(137);
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        KillTree();
        return ValueTask.CompletedTask;
    }
}

/// <summary>The turn host of a test: it hands back whatever the test put in it.</summary>
public sealed class StubTurnHost(SecretReadResult credential, Action? onRead = null) : ITurnHost
{
    public const string Token = "seeded-token-c41d2e84b6f07f3a9";

    public StubTurnHost()
        : this(new SecretFound(new SecretText(Token)))
    {
    }

    /// <summary>Hands back the seeded token, after calling <paramref name="onRead"/>.</summary>
    public StubTurnHost(Action onRead)
        : this(new SecretFound(new SecretText(Token)), onRead)
    {
    }

    public int Reads { get; private set; }

    public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken)
    {
        onRead?.Invoke();
        Reads++;
        return ValueTask.FromResult(credential);
    }

    /// <summary>The hub runs are opened on (feature 0003, section 8.3).</summary>
    public FakeBridgeHub Hub { get; init; } = new();

    /// <summary>When set, answers each request, a command's too, in place of <see cref="Decision"/>: a test can hold a request for as long as it likes.</summary>
    public Func<PermissionRequest, CancellationToken, Task<PermissionDecision>>? Decide { get; set; }

    /// <summary>What every permission request is answered with. Denied unless a test says otherwise.</summary>
    public PermissionDecision Decision { get; set; } = new PermissionDenied("This tool is not available in this thread.");

    public List<PermissionRequest> Requests { get; } = [];

    /// <summary>The commands Core was asked to run (slice 2e), with the timeout each asked for.</summary>
    public List<(PermissionRequest Request, double? Timeout)> Commands { get; } = [];

    /// <summary>What every command is answered with; null answers from <see cref="Decision"/>: allowed runs and prints <c>ok</c>, denied is refused.</summary>
    public CommandReply? CommandAnswer { get; set; }

    /// <summary>The files Core was asked to check (feature 0038), with the path each named.</summary>
    public List<(PermissionRequest Request, string Path)> Checks { get; } = [];

    public ValueTask<CommandReply> CheckFileAsync(PermissionRequest request, string path, CancellationToken cancellationToken)
    {
        Checks.Add((request, path));
        return ValueTask.FromResult(CommandAnswer ?? new CommandReply("It loads.", IsError: false, Allowed: request.Verdict == ToolVerdict.Allowed));
    }

    /// <summary>The connection tools Core was asked to call (feature 0039).</summary>
    public List<PermissionRequest> ConnectionCalls { get; } = [];

    /// <summary>The connection tools the adapter said its runtime did not take.</summary>
    public List<string> Dropped { get; } = [];

    /// <summary>The connection tools a run is opened with, as Core's host does.</summary>
    public IReadOnlyList<OfferedTool> Offered { get; set; } = [];

    public ValueTask<CommandReply> CallConnectionToolAsync(PermissionRequest request, CancellationToken cancellationToken)
    {
        ConnectionCalls.Add(request);
        return ValueTask.FromResult(CommandAnswer ?? new CommandReply("refused", IsError: true, Allowed: false));
    }

    public ValueTask DropConnectionToolsAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        Dropped.AddRange(names);
        return ValueTask.CompletedTask;
    }

    public async ValueTask<CommandReply> RunCommandAsync(PermissionRequest request, double? timeout, CancellationToken cancellationToken)
    {
        lock (Commands)
        {
            Commands.Add((request, timeout));
        }

        PermissionDecision decision = Decide is null ? Decision : await Decide(request, cancellationToken);
        return CommandAnswer ?? (decision is PermissionDenied denied ? new CommandReply(denied.Message, IsError: true, Allowed: false) : new CommandReply("ok", IsError: false, Allowed: true));
    }

    /// <summary>Called with the stubs the adapter names (issue #2).</summary>
    public Action<IReadOnlyList<string>>? StubsNoted { get; set; }

    public void NoteRuntimeStubs(IReadOnlyList<string> paths) => StubsNoted?.Invoke(paths);

    public List<ProcessMark> Marks { get; } = [];

    public List<RunId> Forgotten { get; } = [];

    public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(request);
        }

        return Decide is null ? ValueTask.FromResult(Decision) : new ValueTask<PermissionDecision>(Decide(request, cancellationToken));
    }

    /// <summary>When set, opens runs in place of <see cref="Hub"/>: a test can hand back a run no bridge can claim.</summary>
    public IBridgeHub? OpenOn { get; set; }

    public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => (OpenOn ?? Hub).Open(run, handler, Offered);

    public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken)
    {
        Marks.Add(mark);
        return ValueTask.CompletedTask;
    }

    public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken)
    {
        Forgotten.Add(run);
        return ValueTask.CompletedTask;
    }
}

/// <summary>Keeps every log line as it would be written: the rendered message and each named value.</summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];
    private readonly List<(int EventId, TaskCompletionSource<string> Logged)> _waiting = [];

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
            {
                return [.. _lines];
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        string values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(' ', pairs.Select(pair => $"{pair.Key}={pair.Value}")) : string.Empty;
        string line = $"{eventId.Id} {logLevel} {formatter(state, exception)} | {values}";
        List<TaskCompletionSource<string>> answered;
        lock (_gate)
        {
            _lines.Add(line);
            answered = [.. _waiting.Where(waiter => waiter.EventId == eventId.Id).Select(waiter => waiter.Logged)];
            _waiting.RemoveAll(waiter => waiter.EventId == eventId.Id);
        }

        foreach (TaskCompletionSource<string> logged in answered)
        {
            logged.TrySetResult(line);
        }
    }

    /// <summary>
    /// The first line logged with <paramref name="eventId"/>: at once when there is one, otherwise when it is logged (issue
    /// #19: the line is the signal). <paramref name="hangGuard"/> only turns a line never logged into a failure.
    /// </summary>
    public Task<string> LoggedAsync(int eventId, TimeSpan hangGuard, CancellationToken cancellationToken)
    {
        TaskCompletionSource<string> logged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_lines.FirstOrDefault(entry => entry.StartsWith(eventId + " ", StringComparison.Ordinal)) is string line)
            {
                return Task.FromResult(line);
            }

            _waiting.Add((eventId, logged));
        }

        return logged.Task.WaitAsync(hangGuard, cancellationToken);
    }
}

/// <summary>
/// File identities a test sets by hand (feature 0002, AC-1 to AC-3). Paths not set do not exist. Links are set
/// with <see cref="Link"/>, and the adapter reads their targets through <see cref="ReadLink"/>.
/// </summary>
public sealed class FakeFileIdentityReader : IFileIdentityReader
{
    public const uint User = 1000;
    public const uint OtherUser = 1001;
    public const uint UsersGroup = 100;
    public const ulong DeviceNumber = 64512;

    private ulong _nextInode = 4000;

    public Dictionary<string, FileIdentity> Identities { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> Links { get; } = new(StringComparer.Ordinal);

    /// <summary>Groups that count as the user's private group. By default the user's own (gid = uid).</summary>
    public HashSet<uint> PrivateGroups { get; } = [User];

    public bool IsSupported { get; set; } = true;

    public uint CurrentUserId => User;

    public int ReadCount { get; private set; }

    /// <summary>Paths whose identity cannot be read for a reason other than not being there (as statx failing with EACCES).</summary>
    public HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

    public FileIdentity? Read(string path) => Lookup(path).Identity;

    /// <summary>Nothing of this adapter's opens one.</summary>
    public FileOpening OpenWithoutLinks(string root, string relative) => FileOpening.Refused(FileOpenRefusal.NotRegular);

    /// <summary>The fake looks and then opens: no test of it races the open (the Linux reader's tests do).</summary>
    public FileOpening OpenRegularFile(string root, string relative)
    {
        string path = Path.Combine(root, relative);
        switch (Read(path))
        {
            case null:
                return FileOpening.Refused(FileOpenRefusal.Missing);
            case { IsDirectory: true }:
                return FileOpening.Refused(FileOpenRefusal.Folder);
            case not { IsRegularFile: true, IsLink: false }:
                return FileOpening.Refused(FileOpenRefusal.NotRegular);
        }

        try
        {
            return new FileOpening(System.IO.File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        }
        catch (UnauthorizedAccessException)
        {
            return FileOpening.Refused(FileOpenRefusal.NotAllowed);
        }
        catch (IOException)
        {
            return FileOpening.Refused(FileOpenRefusal.NotRegular);
        }
    }

    public FileLookup Lookup(string path)
    {
        ReadCount++;
        return Identities.TryGetValue(path, out FileIdentity? identity) ? new FileLookup(identity, IsAbsent: false) : new FileLookup(null, IsAbsent: !Unreadable.Contains(path));
    }

    public bool IsPrivateGroup(uint groupId) => PrivateGroups.Contains(groupId);

    public string? ReadLink(string path) => Links.GetValueOrDefault(path);

    public void Folder(string path, uint mode = 0x1ED /* 0755 */, uint owner = User, uint group = User) =>
        Identities[path] = new FileIdentity(false, false, true, owner, group, mode, DeviceNumber, _nextInode++, 4096, 1_796_000_000_000);

    public FileIdentity File(string path, uint mode = 0x1ED /* 0755 */, uint owner = User, uint group = User, long size = 251_658_240, long modified = 1_796_000_000_123, long changed = 1_796_000_000_456) =>
        Identities[path] = new FileIdentity(false, true, false, owner, group, mode, DeviceNumber, _nextInode++, size, modified, changed);

    public void Link(string path, string target, uint owner = User)
    {
        Identities[path] = new FileIdentity(true, false, false, owner, owner, 0x1FF /* 0777 */, DeviceNumber, _nextInode++, target.Length, 1_796_000_000_000);
        Links[path] = target;
    }

    /// <summary>Every folder above <paramref name="path"/> up to the root, owned by root with mode 0755, where none is set yet.</summary>
    public void Ancestors(string path)
    {
        for (string? folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (!Identities.ContainsKey(folder))
            {
                Folder(folder, owner: 0, group: 0);
            }
        }
    }

    /// <summary>Replaces one field of an existing identity.</summary>
    public void Change(string path, Func<FileIdentity, FileIdentity> change) => Identities[path] = change(Identities[path]);
}
