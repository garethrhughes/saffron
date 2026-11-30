namespace Saffron.Providers.ClaudeCode.Processes;

/// <summary>Everything a child process is started with. The environment is the whole environment: nothing is inherited.</summary>
/// <param name="OwnSession">Started as the leader of a new session, so its pid is its session and its group (feature 0003, section 7.1).</param>
/// <param name="KillOnParentExit">The operating system ends it when the app ends, however the app ends (section 7.1).</param>
public sealed record ProcessStart(
    string FileName, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment, string WorkingDirectory, bool OwnSession = false, bool KillOnParentExit = false);

/// <summary>
/// Starts the child. The adapter never touches <see cref="System.Diagnostics.Process"/> itself, so its tests
/// can capture exactly what would have been started (feature brief 0001, AC-6).
/// </summary>
public interface IProcessLauncher
{
    /// <summary>
    /// Throws <see cref="System.ComponentModel.Win32Exception"/> when the program cannot be started, and
    /// <see cref="PlatformNotSupportedException"/> when it asks for a session or a parent-exit kill the platform cannot give.
    /// </summary>
    IChildProcess Start(ProcessStart start);
}

/// <summary>A running child: its three streams by line, its exit, and a way to end it and everything it started.</summary>
public interface IChildProcess : IAsyncDisposable
{
    /// <summary>Writes one line to standard input and flushes it.</summary>
    ValueTask WriteLineAsync(string line, CancellationToken cancellationToken);

    /// <summary>Closes standard input. Closing it twice is harmless.</summary>
    void CloseInput();

    /// <summary>The next line of standard output, or null at its end.</summary>
    ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken);

    /// <summary>The next line of standard error, or null at its end.</summary>
    ValueTask<string?> ReadErrorLineAsync(CancellationToken cancellationToken);

    /// <summary>Completes with the exit code when the process has ended.</summary>
    Task<int> WaitForExitAsync(CancellationToken cancellationToken);

    bool HasExited { get; }

    /// <summary>Its process id.</summary>
    int Id { get; }

    /// <summary>Kills the process and every descendant that can still be found from it. Harmless when it has already ended.</summary>
    void KillTree();
}
