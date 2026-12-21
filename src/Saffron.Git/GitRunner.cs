using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Saffron.Git;

/// <summary>
/// What one git call returned. <see cref="ErrorText"/> is read only to pick a fixed code: it holds paths and branch
/// names, so it is never logged, shown or carried past <see cref="GitTool"/>.
/// </summary>
internal sealed record GitRun(int ExitCode, byte[] Output, string ErrorText, bool TimedOut, bool OutputTooLarge)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut && !OutputTooLarge;

    public string Text => Encoding.UTF8.GetString(Output);
}

/// <summary>What a call on a snapshot store adds to a run (feature 0005, D-29).</summary>
/// <param name="Store">The store's pairs and variables; the private index for a command that reads or writes one.</param>
/// <param name="Input">Bytes for standard input, written and then closed: NUL-separated paths cannot go on a command line.</param>
/// <param name="MostOutputBytes">This call's own cap on standard output; null: <see cref="GitOptions.MostOutputBytes"/>.</param>
/// <param name="Isolated">A clone of a skill's repository: no global or system config (feature 0012, section 3).</param>
/// <param name="UserHooks">The user's own commit or push (feature 0020, AC-6; feature 0035, AC-8): the hooks git finds run; <c>core.hooksPath</c> is not overridden.</param>
/// <param name="Network">
/// The user's push (feature 0035, AC-6): the network and credential walls are dropped and the session variables pass through
/// (<see cref="GitEnvironment.Build"/>), and git starts in a session of its own through <see cref="GitOptions.NewSessionProgram"/>, so it
/// has no controlling terminal and a helper or ssh that would ask there fails instead of waiting.
/// </param>
internal sealed record GitCall(StoreCall? Store = null, byte[]? Input = null, int? MostOutputBytes = null, string? IsolatedHome = null, bool UserHooks = false, bool Network = false);

/// <summary>
/// Starts git (feature 0004, section 3.3): the pinned target, an argument list (no shell), the environment of section
/// 3.2 and nothing else, standard input closed (or given the call's bytes, then closed), standard output capped, a
/// timeout after which the process is killed. A command that reads or writes an index is not started without the
/// thread's private index (feature 0005, D-29): were the variable missing, git would use the index of its git folder.
/// </summary>
internal sealed partial class GitRunner(GitOptions options, ILogger logger)
{
    public const string IndexNotNamed = "index_not_named";

    private const int MostErrorBytes = 64 * 1024;

    /// <param name="verb">Saffron's fixed name for the command, for the log (6001, 6002).</param>
    public async Task<GitRun> RunAsync(
        string executable, string verb, IReadOnlyList<string> arguments, bool readOnly, IReadOnlyList<string> localFilterDrivers, TimeSpan timeout,
        CancellationToken cancellationToken, GitCall? call = null)
    {
        if (GitCommands.Subcommand(arguments) is string subcommand && GitCommands.IndexCommands.Contains(subcommand) && string.IsNullOrEmpty(call?.Store?.IndexFile))
        {
            Failed(logger, verb, IndexNotNamed);
            return new GitRun(-1, [], string.Empty, TimedOut: false, OutputTooLarge: false);
        }

        bool network = call?.Network ?? false;
        ProcessStartInfo start = new(network ? options.NewSessionProgram : executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        if (network)
        {
            // setsid(1) makes git a session leader with no controlling terminal; --wait keeps it the process Saffron waits on and kills
            // should it have to fork. Its own options end at "--": git's path and arguments are never read as setsid's.
            start.ArgumentList.Add("--wait");
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(executable);
        }

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // From nothing: the inherited environment is dropped before the fixed one is set.
        start.Environment.Clear();
        foreach ((string name, string value) in GitEnvironment.Build(options.PassThroughEnvironment, readOnly, localFilterDrivers, call?.Store, call?.IsolatedHome, call?.UserHooks ?? false, network))
        {
            start.Environment[name] = value;
        }

        foreach ((string name, string value) in options.TestVariables ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        options.Starting?.Invoke(arguments, start.Environment.ToDictionary(pair => pair.Key, pair => pair.Value ?? string.Empty, StringComparer.Ordinal));
        Stopwatch watch = Stopwatch.StartNew();
        using Process process = new() { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            Failed(logger, verb, "git_not_started");
            return new GitRun(-1, [], string.Empty, TimedOut: false, OutputTooLarge: false);
        }

        Task input = WriteAndCloseAsync(process, call?.Input);
        Task<(byte[] Bytes, bool TooLarge)> output = ReadCappedAsync(process.StandardOutput.BaseStream, call?.MostOutputBytes ?? options.MostOutputBytes);
        Task<(byte[] Bytes, bool TooLarge)> error = ReadCappedAsync(process.StandardError.BaseStream, MostErrorBytes);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                // Review R17: the three stream tasks are seen to their end before the process is disposed under them.
                await ObserveAsync(options.ObservingStreams, input, output, error).ConfigureAwait(false);
                options.StreamsObserved?.Invoke();
                cancellationToken.ThrowIfCancellationRequested();
            }

            timedOut = true;
        }

        await input.ConfigureAwait(false);
        (byte[] bytes, bool tooLarge) = await output.ConfigureAwait(false);
        (byte[] errorBytes, _) = await error.ConfigureAwait(false);
        GitRun run = new(timedOut ? -1 : process.ExitCode, bytes, Encoding.UTF8.GetString(errorBytes), timedOut, tooLarge);
        Ran(logger, verb, run.ExitCode, watch.ElapsedMilliseconds, bytes.Length);
        if (timedOut)
        {
            Failed(logger, verb, "timed_out");
        }
        else if (tooLarge)
        {
            Failed(logger, verb, "output_too_large");
        }

        return run;
    }

    /// <summary>Standard input: the call's bytes, then closed. A git that ended before reading them all is not an error here; its exit is.</summary>
    private static async Task WriteAndCloseAsync(Process process, byte[]? input)
    {
        try
        {
            if (input is { Length: > 0 })
            {
                await process.StandardInput.BaseStream.WriteAsync(input).ConfigureAwait(false);
                await process.StandardInput.BaseStream.FlushAsync().ConfigureAwait(false);
            }

            process.StandardInput.Close();
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The pipe broke: git has gone.
        }
    }

    /// <summary>Waits for the stream tasks of a run that is being abandoned. What one of them failed with is of no use to the caller: the run was cancelled.</summary>
    private static async Task ObserveAsync(Action? observing, params Task[] streams)
    {
        observing?.Invoke();
        try
        {
            await Task.WhenAll(streams).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The pipe broke: the process has gone.
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }

    /// <summary>Reads to the end, keeping at most <paramref name="most"/> bytes, so a chatty process never blocks on a full pipe.</summary>
    private static async Task<(byte[] Bytes, bool TooLarge)> ReadCappedAsync(Stream stream, int most)
    {
        using MemoryStream kept = new();
        byte[] buffer = new byte[16 * 1024];
        bool tooLarge = false;
        int read;
        while ((read = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            int room = most - (int)kept.Length;
            if (read > room)
            {
                tooLarge = true;
            }

            if (room > 0)
            {
                kept.Write(buffer, 0, Math.Min(read, room));
            }
        }

        return (kept.ToArray(), tooLarge);
    }

    [LoggerMessage(EventId = 6001, Level = LogLevel.Debug, Message = "Git {Verb}: exit {ExitCode} in {ElapsedMilliseconds} ms, {OutputBytes} bytes out")]
    private static partial void Ran(ILogger logger, string verb, int exitCode, long elapsedMilliseconds, int outputBytes);

    [LoggerMessage(EventId = 6002, Level = LogLevel.Warning, Message = "Git {Verb} failed: {Code}")]
    public static partial void Failed(ILogger logger, string verb, string code);
}
