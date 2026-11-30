using System.ComponentModel;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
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

/// <summary>Captures what the adapter would have started, and hands back a process the test scripts.</summary>
public sealed class FakeProcessLauncher : IProcessLauncher
{
    private readonly Queue<FakeChildProcess> _next = new();

    public List<ProcessStart> Starts { get; } = [];

    public List<FakeChildProcess> Processes { get; } = [];

    /// <summary>When set, starting fails the way a missing program does.</summary>
    public bool ProgramIsMissing { get; set; }

    public FakeChildProcess Enqueue(params string[] output)
    {
        FakeChildProcess process = new();
        foreach (string line in output)
        {
            process.Emit(line);
        }

        _next.Enqueue(process);
        return process;
    }

    public IChildProcess Start(ProcessStart start)
    {
        Starts.Add(start);
        if (ProgramIsMissing)
        {
            throw new Win32Exception(2, "No such file or directory");
        }

        FakeChildProcess process = _next.Count > 0 ? _next.Dequeue() : new FakeChildProcess();
        Processes.Add(process);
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
            Exit(137);
        }
    }

    public ValueTask DisposeAsync()
    {
        KillTree();
        return ValueTask.CompletedTask;
    }
}

/// <summary>The turn host of a test: it hands back whatever the test put in it.</summary>
public sealed class StubTurnHost(SecretReadResult credential) : ITurnHost
{
    public const string Token = "seeded-token-c41d2e84b6f07f3a9";

    public StubTurnHost()
        : this(new SecretFound(new SecretText(Token)))
    {
    }

    public int Reads { get; private set; }

    public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken)
    {
        Reads++;
        return ValueTask.FromResult(credential);
    }
}

/// <summary>Keeps every log line as it would be written: the rendered message and each named value.</summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];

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
        lock (_gate)
        {
            _lines.Add($"{eventId.Id} {logLevel} {formatter(state, exception)} | {values}");
        }
    }
}
