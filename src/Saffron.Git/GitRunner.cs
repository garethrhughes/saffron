using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Saffron.Git;

/// <summary>
/// What one git call returned. <see cref="ErrorText"/> is read only to pick a fixed code: it holds paths and branch
/// names, so it is never logged, shown or carried past <see cref="GitTool"/>.
/// </summary>
internal sealed partial record GitRun(int ExitCode, byte[] Output, string ErrorText, bool TimedOut, bool OutputTooLarge)
{
    /// <summary>The program could not be started: git, or for the push the program that starts it in a session of its own.</summary>
    public bool NotStarted { get; init; }

    /// <summary>
    /// Standard output did not reach its end within <see cref="GitOptions.StreamsGrace"/> of git's exit (or its kill): a process git
    /// or a hook left running still held it. What was read may not be the whole answer, so the run has not succeeded (re-review of
    /// feature 0035 stream A, N-1). The push reads its porcelain line even so: what git printed before it exited is all there.
    /// </summary>
    public bool OutputIncomplete { get; init; }

    /// <summary>Folders of the user's PATH were left out of this call's (<see cref="SearchPath"/>).</summary>
    public bool PathShortened { get; init; }

    /// <summary>
    /// Git, or a shell it started, said a program was not found while <see cref="PathShortened"/>: that is why. True of a run that succeeded
    /// too, as git goes on without a filter that is not required. What a remote said is not read.
    /// </summary>
    public bool ProgramLeftOut => PathShortened && ErrorText.Split('\n').Any(line => !line.StartsWith("remote:", StringComparison.Ordinal) && ProgramMissing().IsMatch(line));

    [GeneratedRegex(@"cannot (?:run|exec|spawn) |command not found|: not found\s*$|is not a git command", RegexOptions.CultureInvariant)]
    private static partial Regex ProgramMissing();

    public bool Succeeded => ExitCode == 0 && !TimedOut && !OutputTooLarge && !OutputIncomplete;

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
/// <param name="Credential">
/// <c>git credential fill</c> (feature 0036, AC-2): the user's credential helpers apply and the session variables a helper needs pass
/// through (<see cref="GitEnvironment.Build"/>), every protocol wall kept; git starts in a session of its own, as the push does; and the
/// size of what it printed, the credential, is not logged.
/// </param>
/// <param name="Quiet">A credential fill the user did not start: no display variables.</param>
/// <param name="Staging">With <paramref name="UserHooks"/>, a call that stages: filters run in it, and no hook of the commit's (<see cref="GitEnvironment.PythonSafePathVariable"/>).</param>
/// <param name="Trees">Set when the call may run a program of the user's: no folder of the PATH an agent can write is searched for it (<see cref="SearchPath"/>).</param>
/// <param name="WholeHistory">
/// Commits are read from the commits themselves (feature 0057, AC-2): not as <c>.git/shallow</c> or a commit-graph gives their parents, files a command outside the sandbox can write.
/// </param>
/// <param name="WholeStat">
/// A file is taken for unchanged only when all that the system keeps of it is as the index has it (feature 0057, AC-1), its time of change among it, which no program can put back;
/// whatever the user's or the repository's configuration trusts.
/// </param>
internal sealed record GitCall(StoreCall? Store = null, byte[]? Input = null, int? MostOutputBytes = null, string? IsolatedHome = null, bool UserHooks = false, bool Network = false, bool Credential = false, bool Quiet = false, bool Staging = false, AgentTrees? Trees = null, bool WholeHistory = false, bool WholeStat = false)
{
    /// <summary>Git starts through <see cref="GitOptions.NewSessionProgram"/>, with no controlling terminal, and is killed by its process group.</summary>
    public bool OwnSession => Network || Credential;
}

/// <summary>
/// Starts git (feature 0004, section 3.3): the pinned target, an argument list (no shell), the environment of section
/// 3.2 and nothing else, standard input closed (or given the call's bytes, then closed), standard output capped, a
/// timeout after which the process is killed. A command that reads or writes an index is not started without the
/// thread's private index (feature 0005, D-29): were the variable missing, git would use the index of its git folder.
/// </summary>
/// <param name="userConfiguration">False for a repository of Saffron's own that is no thread's (the preflight canary): neither the user's configuration nor the system's is read.</param>
internal sealed partial class GitRunner(GitOptions options, ILogger logger, bool userConfiguration = true)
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
        bool ownSession = call?.OwnSession ?? false;
        ProcessStartInfo start = new(ownSession ? options.NewSessionProgram : executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        if (ownSession)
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
        foreach ((string name, string value) in GitEnvironment.Build(options.PassThroughEnvironment, readOnly, localFilterDrivers, call?.Store, call?.IsolatedHome, call?.UserHooks ?? false, network, call?.Credential ?? false, call?.Quiet ?? false, call?.Staging ?? false, call?.Trees, userConfiguration, call?.WholeHistory ?? false, call?.WholeStat ?? false))
        {
            start.Environment[name] = value;
        }

        foreach ((string name, string value) in options.TestVariables ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        bool shortened = options.PassThroughEnvironment.TryGetValue(SearchPath.Variable, out string? given) && given.Length > 0
            && start.Environment.TryGetValue(SearchPath.Variable, out string? kept) && kept != given;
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
            return new GitRun(-1, [], string.Empty, TimedOut: false, OutputTooLarge: false) { NotStarted = true };
        }

        Task input = WriteAndCloseAsync(process, call?.Input);
        bool credential = call?.Credential ?? false;
        CappedReader output = new(process.StandardOutput.BaseStream, call?.MostOutputBytes ?? options.MostOutputBytes, zeroed: credential);
        CappedReader error = new(process.StandardError.BaseStream, MostErrorBytes);
        Task streams = Task.WhenAll(input, output.Reading, error.Reading);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(process, ownSession);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                // Review R17: the three stream tasks are seen to their end, or past the grace, before the process is disposed under
                // them; a reader that outlives it ends on its own and keeps nothing (CappedReader catches what disposal throws).
                options.ObservingStreams?.Invoke();
                await SettleAsync(streams, options.StreamsGrace).ConfigureAwait(false);
                options.StreamsObserved?.Invoke();
                if (credential)
                {
                    // Review of stream A1: a cancelled fill's output is never taken, so what the reader kept is zeroed here.
                    output.Zero();
                }

                options.OutputKept?.Invoke(output.KeptCount);
                cancellationToken.ThrowIfCancellationRequested();
            }

            timedOut = true;
        }

        // Review of feature 0035 stream A, M-1: a hook's background process may hold git's pipes open long after git exited. Git 2.53
        // hands a pre-push hook its own standard output, not its standard error, so a process the hook leaves can hold either. The
        // pipes get the grace; standard output that did not reach its end within it makes the run fail (OutputIncomplete), never a
        // partial answer that reads as success (re-review, N-1). Everything git wrote before it exited is in the pipe, and read.
        await SettleAsync(streams, options.StreamsGrace).ConfigureAwait(false);
        // On completion and on the limit alike: the fill's output is taken and the reader's copy zeroed.
        (byte[] bytes, bool tooLarge) = credential ? output.TakenAndZeroed() : output.Taken();
        options.OutputKept?.Invoke(output.KeptCount);
        (byte[] errorBytes, _) = error.Taken();
        GitRun run = new(timedOut ? -1 : process.ExitCode, bytes, Encoding.UTF8.GetString(errorBytes), timedOut, tooLarge) { OutputIncomplete = !output.Ended, PathShortened = shortened };
        if (credential)
        {
            // Feature 0036, AC-2: what the fill printed is the credential; not even its size is logged.
            RanQuietly(logger, verb, run.ExitCode, watch.ElapsedMilliseconds);
        }
        else
        {
            Ran(logger, verb, run.ExitCode, watch.ElapsedMilliseconds, bytes.Length);
        }

        if (timedOut)
        {
            Failed(logger, verb, "timed_out");
        }
        else if (tooLarge)
        {
            Failed(logger, verb, "output_too_large");
        }
        else if (run.OutputIncomplete)
        {
            Failed(logger, verb, "output_incomplete");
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

    /// <summary>
    /// Waits for standard input to be written and the two output pipes to close, at most <paramref name="grace"/>. A reader still
    /// waiting after it is left to end on its own; what it read so far is what the run keeps.
    /// </summary>
    private static async Task SettleAsync(Task streams, TimeSpan grace)
    {
        using CancellationTokenSource stop = new();
        Task done = await Task.WhenAny(streams, Task.Delay(grace, stop.Token)).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        if (done != streams)
        {
            return;
        }

        try
        {
            await streams.ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The pipe broke: the process has gone.
        }
    }

    /// <summary>
    /// Kills git and every process it started. For the push, which setsid made the leader of its own process group, the whole group
    /// first: a hook's background process is in it, and once its parent has gone it is no longer in git's process tree (review of
    /// feature 0035 stream A, M-1). Never Saffron's own group: only a run started in a session of its own is killed by group.
    /// </summary>
    private static void Kill(Process process, bool ownGroup)
    {
        try
        {
            if (ownGroup && !process.HasExited)
            {
                ProcessGroups.KillGroupLedBy(process.Id);
            }

            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }

    /// <summary>
    /// Reads a pipe to its end, keeping at most the bound, so a chatty process never blocks on a full pipe. What it kept can be taken
    /// at any time, the read still going: a pipe a background process holds open may never end.
    /// <para>
    /// <c>zeroed</c> (the credential fill's output, review of stream A1, Minor 3): what it kept is held in one array of the bound's size,
    /// never grown (a grown buffer leaves its old array behind, unzeroed). It is zeroed when the run takes it (on completion and on the
    /// limit) or lets it go (on cancel), and nothing read after that is kept. The read buffer is zeroed when the read ends. Only the copy
    /// handed back remains, which its reader zeroes.
    /// </para>
    /// </summary>
    private sealed class CappedReader
    {
        private readonly Lock _gate = new();
        private readonly System.Buffers.ArrayBufferWriter<byte> _kept;
        private readonly bool _zeroed;
        private bool _tooLarge;
        private bool _let;
        private volatile bool _ended;

        public CappedReader(Stream stream, int most, bool zeroed = false)
        {
            _zeroed = zeroed;
            _kept = zeroed ? new System.Buffers.ArrayBufferWriter<byte>(Math.Max(most, 1)) : new System.Buffers.ArrayBufferWriter<byte>();
            Reading = ReadAsync(stream, most);
        }

        public Task Reading { get; }

        /// <summary>The pipe reached its end: every writer closed it. False while it is read, and when the read broke or was abandoned.</summary>
        public bool Ended => _ended;

        public (byte[] Bytes, bool TooLarge) Taken()
        {
            lock (_gate)
            {
                return (_kept.WrittenSpan.ToArray(), _tooLarge);
            }
        }

        /// <summary>How many bytes the reader keeps now.</summary>
        public int KeptCount
        {
            get
            {
                lock (_gate)
                {
                    return _kept.WrittenCount;
                }
            }
        }

        /// <summary>
        /// As <see cref="Taken"/>, then what was kept is zeroed (<see cref="System.Buffers.ArrayBufferWriter{T}.Clear"/> zeroes it), and nothing
        /// the pipe gives later is kept.
        /// </summary>
        public (byte[] Bytes, bool TooLarge) TakenAndZeroed()
        {
            lock (_gate)
            {
                (byte[] Bytes, bool TooLarge) taken = (_kept.WrittenSpan.ToArray(), _tooLarge);
                Zero();
                return taken;
            }
        }

        /// <summary>Zeroes what was kept, and keeps nothing the pipe gives later: the run is done with this output.</summary>
        public void Zero()
        {
            lock (_gate)
            {
                _kept.Clear();
                _let = true;
            }
        }

        private async Task ReadAsync(Stream stream, int most)
        {
            byte[] buffer = new byte[16 * 1024];
            try
            {
                int read;
                while ((read = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    lock (_gate)
                    {
                        int room = most - _kept.WrittenCount;
                        _tooLarge |= read > room;
                        if (room > 0 && !_let)
                        {
                            System.Buffers.BuffersExtensions.Write(_kept, buffer.AsSpan(0, Math.Min(read, room)));
                        }
                    }
                }

                _ended = true;
            }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                // The pipe broke, or the run went on without it and disposed the process: what was read is kept.
            }
            finally
            {
                if (_zeroed)
                {
                    Array.Clear(buffer);
                }
            }
        }
    }

    [LoggerMessage(EventId = 6001, Level = LogLevel.Debug, Message = "Git {Verb}: exit {ExitCode} in {ElapsedMilliseconds} ms, {OutputBytes} bytes out")]
    private static partial void Ran(ILogger logger, string verb, int exitCode, long elapsedMilliseconds, int outputBytes);

    [LoggerMessage(EventId = 6019, Level = LogLevel.Debug, Message = "Git {Verb}: exit {ExitCode} in {ElapsedMilliseconds} ms")]
    private static partial void RanQuietly(ILogger logger, string verb, int exitCode, long elapsedMilliseconds);

    [LoggerMessage(EventId = 6002, Level = LogLevel.Warning, Message = "Git {Verb} failed: {Code}")]
    public static partial void Failed(ILogger logger, string verb, string code);
}
