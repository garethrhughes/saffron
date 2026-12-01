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

/// <summary>
/// Starts git (feature 0004, section 3.3): the pinned target, an argument list (no shell), the environment of section
/// 3.2 and nothing else, standard input closed, standard output capped, a timeout after which the process is killed.
/// </summary>
internal sealed partial class GitRunner(GitOptions options, ILogger logger)
{
    private const int MostErrorBytes = 64 * 1024;

    /// <param name="verb">Saffron's fixed name for the command, for the log (6001, 6002).</param>
    public async Task<GitRun> RunAsync(string executable, string verb, IReadOnlyList<string> arguments, bool readOnly, IReadOnlyList<string> localFilterDrivers, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ProcessStartInfo start = new(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // From nothing: the inherited environment is dropped before the fixed one is set.
        start.Environment.Clear();
        foreach ((string name, string value) in GitEnvironment.Build(options.PassThroughEnvironment, readOnly, localFilterDrivers))
        {
            start.Environment[name] = value;
        }

        foreach ((string name, string value) in options.TestVariables ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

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

        process.StandardInput.Close();
        Task<(byte[] Bytes, bool TooLarge)> output = ReadCappedAsync(process.StandardOutput.BaseStream, options.MostOutputBytes);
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
            cancellationToken.ThrowIfCancellationRequested();
            timedOut = true;
        }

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
