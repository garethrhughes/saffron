using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Commands.Registry;

namespace Saffron.Core.Commands;

/// <summary>What one command did (proposal 0002, section 2).</summary>
/// <param name="ForModel">What the agent is sent: <c>Exit code N</c> first when it is not 0, the output with its middle cut past 30,000 characters, a note on a timeout.</param>
/// <param name="Kept">The output for the thread's record, up to <see cref="CommandOutput.KeptCharacters"/>.</param>
/// <param name="KeptTruncated">More arrived than was kept.</param>
/// <param name="ExitCode">Null when the command did not finish (timed out, or the sandbox failed), or its status was lost (<see cref="StatusUnknown"/>).</param>
/// <param name="Directory">The folder the command ended in, for the thread's next command; null when it did not say.</param>
/// <param name="SandboxFailure">One of <see cref="SandboxReasons"/> when the sandbox itself failed and the command never ran.</param>
public sealed record CommandResult(string ForModel, string Kept, bool KeptTruncated, int? ExitCode, bool TimedOut, string? Directory, string? SandboxFailure = null)
{
    /// <summary>The agent is told the call failed: a non-zero exit, a timeout or a sandbox that did not start.</summary>
    public bool IsError => TimedOut || SandboxFailure is not null || ExitCode != 0;

    /// <summary>
    /// The command ended, and nothing says how (ADR 0079): the process was reported to have exited 0, but the status line that
    /// must confirm it never came. Never success.
    /// </summary>
    public bool StatusUnknown => ExitCode is null && !TimedOut && SandboxFailure is null && !FolderGone;

    /// <summary>
    /// Feature 0051, AC-12: the folder of the project it was to start in is gone, or a link stands in for a step to it, so nothing of the command ran. Only for a command
    /// that starts strictly (<see cref="CommandRunner.RunInFolderAsync"/>).
    /// </summary>
    public bool FolderGone { get; init; }

    /// <summary>For a refusal: what only the user's row says of it (the host socket and its program, a git folder's place); never in <see cref="ForModel"/>.</summary>
    public RefusalDetail? Detail { get; init; }

    /// <summary>The program holding the host socket, or the git folder's place; null when not known.</summary>
    public string? HeldBy => Detail?.HeldBy;

    /// <summary>For a refusal with a <see cref="Detail"/>: the row's words; null when it says no more than <see cref="ForModel"/>.</summary>
    public string? ForUserOnly => SandboxFailure is null || Detail is null ? null : SandboxMessages.For(SandboxFailure, Detail);

    /// <summary>Every character the command wrote, kept or not: the record's length (review m2).</summary>
    public long TotalCharacters { get; init; }

    /// <summary>
    /// Feature 0025, AC-10: what the run's registry proxy did, for the user's row only; never in <see cref="ForModel"/>. Null when
    /// the run had no proxy.
    /// </summary>
    public RegistryTally? Registry { get; init; }

    /// <summary>Feature 0056, AC-20a: how many files it was shown empty (<see cref="SandboxPolicy.SecretFiles"/>). The agent is told in <see cref="ForModel"/>.</summary>
    public int SecretFilesHidden { get; init; }

    /// <summary>Feature 0056, AC-20a: how many other worktrees of the repository it was shown as an empty folder; told likewise.</summary>
    public int WorktreesHidden { get; init; }

    /// <summary>Feature 0051, AC-26: what Saffron's row and a run step's summary say of a program that seems not to have started; never in <see cref="ForModel"/>.</summary>
    public string? Note { get; init; }

    /// <summary>Feature 0051, AC-20: for a check of a repository's projects, what it covered and what it didn't, for its row; never in <see cref="ForModel"/>.</summary>
    public Contracts.Threads.CheckCovered? Covered { get; init; }
}

/// <summary>What follows one command while it runs (feature 0044).</summary>
/// <param name="Output">Where its output is kept: the caller's, so that it still has what a stopped command had printed.</param>
/// <param name="Live">Given the output as it arrives.</param>
/// <param name="Began">
/// Called once, when the command has its folder's turn and Saffron's shell runs in the sandbox, before <paramref name="Live"/> is given anything. Never for
/// a command that was refused, or stopped while it waited. It is given the folder the command starts in, below its working folder; empty for that one itself.
/// </param>
public sealed record CommandWatch(CommandOutput Output, Action<string>? Live, Action<string>? Began);

/// <summary>
/// Runs agent commands in the platform's <see cref="ICommandSandbox"/> (proposal 0002, sections 2 and 4; feature 0006,
/// section 3). The command is bash's, run as <c>bash -c</c>: it starts in the thread's remembered folder (or the working
/// folder when that is gone), its standard error is merged into its standard output, and the folder it ended in is
/// written on the sandbox's control stream, which is closed for the command: no stray write reaches it, but a command that sets
/// out to can write there (feature 0006, infosec F-6; <see cref="Wrapper"/>). Nothing else carries over: no variable, function or process. Before the first command of an app session, the self-test.
/// Never logs a command, its output or a path.
/// </summary>
public sealed partial class CommandRunner
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan LongestTimeout = TimeSpan.FromMinutes(10);

    /// <summary>The shell. Its rc files are never read: it is not interactive, <c>BASH_ENV</c> is never set and the home folder is empty.</summary>
    public const string Shell = "/bin/bash";

    /// <summary>What the last-directory line starts with on the control stream.</summary>
    public const string DirectoryMarker = "SAFFRON-CWD:";

    /// <summary>What the exit status line starts with on the control stream (feature 0028, round 5; ADR 0079).</summary>
    public const string ExitMarker = "SAFFRON-EXIT:";

    /// <summary>
    /// The first line on the control stream (issue #63): Saffron's outer shell started. It is written before anything of the
    /// command's, which cannot take it back, so a command that writes the sandbox's own words there is never started again.
    /// </summary>
    public const string StartMarker = "SAFFRON-START";

    /// <summary>The line on the control stream of a shell that must start in its folder and couldn't (feature 0051, AC-12): it ends then, and nothing of the command runs.</summary>
    public const string FolderGoneMarker = "SAFFRON-FOLDER-GONE";

    /// <summary>
    /// The wrapper (feature 0006, section 3.4): <c>$1</c> the folder to start in, <c>$2</c> the working folder to fall back
    /// to, <c>$3</c> the command. Passed as arguments, never pasted into the script, so no folder name or command text can
    /// change it. Fd 3 is the control stream; the command runs with it closed, which stops a stray write, not a command
    /// that sets out to forge the line (feature 0006, infosec F-6): the line is only a hint of where the next command starts. The trap writes
    /// that folder; the shell's exit status is written outside it, by <see cref="Wrapper"/>.
    /// <para>
    /// A command can end the shell from inside the group that closes fd 3 (an <c>exit</c> in a function, a signal it sends
    /// itself); the trap then runs inside the group. There fd 3 is closed, or is a file the command opened itself, and
    /// <see cref="SavedControl"/> is bash's own copy of the control stream, kept to restore fd 3 after the group. So the trap
    /// writes on fd 10 when it is open, and on fd 3 otherwise: after the group, fd 10 is closed and fd 3 is the control stream
    /// again (review of the follow-up: on bash 5.2 and 5.3 the other order wrote Saffron's lines into a command's own fd 3).
    /// The question is asked with <c>test -e /dev/fd/10</c>, which bash answers from its own descriptors, and with no
    /// redirection around it: bash saves a redirected descriptor at the lowest free one from 10, so a <c>2&gt;/dev/null</c>
    /// around the question would itself open fd 10 at top level. Each write redirects standard error first, so a write that
    /// fails says nothing. The copy is close-on-exec, so no program the command starts inherits it; the shell's own code
    /// can write to it, and any program of the command's can open the outer shell's fd 3 through <c>/proc</c> (feature 0006, infosec
    /// F-6; ADR 0079). A signal the shell gets is turned into an exit with
    /// its usual status (128 and the signal's number), so the trap sees that status and not the last command's 0; the
    /// programs the command starts have each at its default (<see cref="Wrapper"/>). SIGPIPE has no trap, so a shell whose own
    /// output is no longer read ends at once and says nothing, as in a terminal; only the folder's line is then not written.
    /// While the EXIT trap writes that line SIGPIPE is ignored, so a control stream no one reads does not change the status.
    /// Review of round 5 and of its follow-up.
    /// </para>
    /// </summary>
    private const string CommandShell = ShellStart + "cd -- \"$1\" 2>/dev/null || cd -- \"$2\" || exit 125\n" + ShellRun;

    /// <summary>
    /// As <see cref="CommandShell"/> for a command that starts in its folder or nowhere (feature 0051, AC-12): <c>$1</c> must be where the shell is once it went there, with
    /// every link followed; <c>$2</c> isn't read. Otherwise it says so on the control stream and ends, and nothing of the command runs. A folder's name can end in a line
    /// break, which <c>$(…)</c> would drop, so each side has a letter after its own.
    /// </summary>
    private const string StrictShell =
        ShellStart
        + "cd -- \"$1\" 2>/dev/null && [ \"$(pwd -P; printf x)\" = \"$1\"$'\\n'x ] || { trap - EXIT; printf \"\\n" + FolderGoneMarker + "\\n\" >&3; exit 125; }\n"
        + ShellRun;

    private const string ShellStart =
        "exec 3>&2 2>&1; unset RUST_SIGPIPE\n"
        + "trap 'trap \"\" PIPE; if [ -e /dev/fd/" + SavedControl + " ]; then " + ControlLines + " 2>/dev/null >&" + SavedControl + "; else "
        + ControlLines + " 2>/dev/null >&3; fi' EXIT\n"
        + "trap 'exit 129' HUP; trap 'exit 130' INT; trap 'exit 131' QUIT; trap 'exit 138' USR1; trap 'exit 140' USR2; "
        + "trap 'exit 142' ALRM; trap 'exit 143' TERM\n";

    private const string ShellRun = "{ eval \"$3\"; } 3>&-\n";

    /// <summary>
    /// What the sandbox starts (ADR 0079; issue #58): a small shell of Saffron's own that runs <see cref="CommandShell"/> in a second
    /// one and writes that one's exit status on the control stream, however it ended. A status written by the command's own shell is
    /// lost whenever that shell is killed outright, is replaced (<c>exec</c>) or has its EXIT trap or its copy of the control stream
    /// taken by the command; this one is lost only when this shell is itself killed, and <see cref="ExitOf"/> then never says 0.
    /// Its <c>$1</c> is <see cref="CommandShell"/>, and the rest that shell's own arguments (<see cref="Arguments"/>).
    /// The control stream is at fd 3 here and in the command's shell, which closes it for the command; bash's own notes on how a program
    /// died ("Killed") go nowhere. The signals the command's shell traps are caught here too, so one sent to the whole process group
    /// ends the command and not this shell; a caught signal is back at its default in the shell it starts, where an ignored one
    /// would stay ignored.
    /// Issue #34: .NET's runtime ignores SIGPIPE, and Saffron may be started with more ignored (<c>nohup</c>'s SIGHUP). Bash cannot
    /// undo that, so the command's shell is started by the platform's <see cref="CommandPlatform.SignalReset"/>, which puts every
    /// signal back at its default, as a terminal has it, and becomes that shell. It is tried first on <see cref="CommandPlatform.TrialProgram"/>, before
    /// anything of the command's runs: where it cannot (an old <c>env</c>, no <c>perl</c>), the signals are left as they came. The <c>env</c> of
    /// uutils (Ubuntu 25.10 on) adds <c>RUST_SIGPIPE</c> to the environment, which the command's shell removes. This shell goes on ignoring
    /// SIGPIPE, so it writes the status, and exits with it, whoever still reads. The command runs as the same user, so on purpose it can write on the control stream through
    /// <c>/proc/&lt;this shell's pid&gt;/fd/3</c>, or kill this shell: what is read there is never taken as proof against a command.
    /// </summary>
    private static string Wrapper(CommandPlatform platform) =>
        "exec 3>&2 2>/dev/null\n"
        + "printf \"\\n" + StartMarker + "\\n\" >&3\n"
        + "trap : HUP INT QUIT USR1 USR2 ALRM TERM\n"
        + "trap \"\" PIPE\n"
        + "d=(" + string.Join(' ', platform.SignalReset.Select(Word)) + ")\n"
        + "\"${d[@]}\" " + Word(platform.TrialProgram) + " || d=()\n"
        + "\"${d[@]}\" " + Shell + " -c \"$1\" \"$0\" \"${@:2}\" 2>&3\n"
        + "s=$?\n"
        + "printf \"\\n" + ExitMarker + "%s\\n\" \"$s\" >&3\n"
        + "exit \"$s\"\n";

    /// <summary><paramref name="text"/> as one word of a bash script: as it is when plain, else in single quotes.</summary>
    private static string Word(string text) =>
        text.Length > 0 && text.All(character => char.IsAsciiLetterOrDigit(character) || character is '/' or '-' or '_' or '.')
            ? text
            : "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>What <see cref="Shell"/> is started with on <paramref name="platform"/> to run <paramref name="command"/> in <paramref name="start"/>, or in <paramref name="fallback"/> when that is gone.</summary>
    public static IReadOnlyList<string> Arguments(CommandPlatform platform, string start, string fallback, string command)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return ["-c", Wrapper(platform), "saffron", CommandShell, start, fallback, command];
    }

    private static IReadOnlyList<string> StrictArguments(CommandPlatform platform, string folder, string command) =>
        ["-c", Wrapper(platform), "saffron", StrictShell, folder, folder, command];

    /// <summary>
    /// Where bash keeps fd 3 while the command's group runs: it copies it to the lowest free descriptor from 10, close-on-exec,
    /// and the wrapper holds none from 10 when the group starts. So commands cannot use fd 10: a command's own
    /// <c>exec 10&gt;file</c> silently does nothing, and what it writes on fd 10 goes to Saffron's control stream, never to its
    /// file or its output. A command that closes fd 10 loses its own folder line when it exits inside the group.
    /// </summary>
    private const string SavedControl = "10";

    /// <summary>The trap's line: the folder the command's shell ended in.</summary>
    private const string ControlLines = "printf \"\\n" + DirectoryMarker + "%s\\n\" \"$PWD\"";

    /// <summary>What a command's result begins with when the last one ended outside the working folder (feature 0022, AC-11).</summary>
    public const string StartedOverNote = "Started in the project folder; the last command ended outside it.";

    /// <summary>What the agent and the user's row are told when a command's status was lost.</summary>
    public const string StatusUnknownNote = "Saffron couldn't read how this command ended, so it doesn't count as passed. Run it again.";

    /// <summary>
    /// ADR 0081, provisional words: what the agent is told when its command asks for a reflog or a stash and a repository's
    /// reflogs are shown empty, being more than Saffron looks through: an empty answer is not that there is none.
    /// </summary>
    public const string HistoryHiddenNote =
        "Saffron hid a repository's history log (reflog) from this command, as it couldn't check all of it for passwords. git reflog and git stash list may print nothing, but a stash may still exist.";

    /// <summary>The run error's code for a workflow's command whose status was lost (ADR 0079).</summary>
    public const string StatusUnknownCode = "exit_status_unknown";

    /// <summary>The self-test's first line: the script ran, so what follows is a probe's failure and not a sandbox that never started.</summary>
    private const string SelfTestOk = "saffron-sandbox-ok";

    /// <summary>
    /// The self-test's last line (issue #58): every probe was gone through. Without it a script that died after its first line, its
    /// process wrongly reported to have exited 0, would pass for the whole session.
    /// </summary>
    public const string SelfTestEnd = "saffron-sandbox-checked";

    private const string SelfTestFail = "FAIL:";

    /// <summary>
    /// In the self-test's arguments, the mark after the hidden paths before the masked ones (ADR 0059 review, C-4): a full
    /// path never reads so, so it cannot be taken for one.
    /// </summary>
    public const string SelfTestMaskedMark = "--masked";

    /// <summary>
    /// Feature 0024, AC-7: the self-test's first argument when it runs with the network, so its script does not claim the
    /// network is out of reach. A full path never reads so.
    /// </summary>
    public const string SelfTestNetworkMark = "--network";

    /// <summary>Feature 0024, AC-3: what a command's result begins with when it asked for the network and the user ran it without.</summary>
    public const string RanWithoutNetworkNote = "Ran without the network: the user chose to run this command without it.";

    /// <summary>
    /// Feature 0025, AC-12: the self-test's first argument when it runs with registry access, so its script proves, through the
    /// forwarder, that a host not on the list and a literal private address are refused. A full path never reads so.
    /// </summary>
    public const string SelfTestRegistryMark = "--registry";

    /// <summary>In the self-test's arguments, the mark before the host sockets it must fail to connect to (ADR 0067, point 2).</summary>
    public const string SelfTestUnreachableMark = "--unreachable";

    /// <summary>
    /// Issue #63: how many times one command is started when each start stops at a host socket that closed meanwhile. Each start
    /// lists the host's sockets anew, so one is enough unless sockets close all the time.
    /// </summary>
    public const int MostStarts = 10;

    /// <summary>How long the self-test may take; past it, with no probe failed, <see cref="SandboxReasons.SelfTestTimedOut"/>.</summary>
    internal TimeSpan SelfTestLimit { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How often <see cref="SelfTestLimit"/> is waited out for each of the self-tests before it is
    /// <see cref="SandboxReasons.SelfTestNeverEnds"/>: commands are then refused at once, not each held up by it (issue #63, code
    /// review), and it is run again after <see cref="SelfTestPause"/>. Each timeout after that starts another pause.
    /// </summary>
    public const int MostSelfTestTimeouts = 2;

    /// <summary>How long a self-test that has run out of its time <see cref="MostSelfTestTimeouts"/> times is not run again.</summary>
    public static readonly TimeSpan SelfTestPause = TimeSpan.FromMinutes(5);

    /// <summary>The clock a command's timeout and the self-test's limit run on; a test turns its own.</summary>
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>How often each self-test has run out of its time this session, by its key.</summary>
    private readonly int[] _timeouts = new int[3];

    /// <summary>When each self-test last ran out of its time, on <see cref="Time"/>, by its key.</summary>
    private readonly long[] _timedOutAt = new long[3];

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly ICommandSandbox? _sandbox;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly FolderGate _folders;

    /// <summary>
    /// The self-test's answer for ordinary runs, for network runs (feature 0024, AC-7) and for runs with registry access (feature
    /// 0025, AC-12): none stands in for another.
    /// </summary>
    private readonly Task<SandboxCheck>?[] _checks = new Task<SandboxCheck>?[3];

    /// <param name="sandbox">Null on a platform with none: every command is refused (<see cref="SandboxReasons.UnsupportedPlatform"/>).</param>
    public CommandRunner(ICommandSandbox? sandbox, ILogger logger)
        : this(sandbox, logger, signals: null)
    {
    }

    /// <summary>As the engine makes it, with its test signals (feature 0014); internal, so no other assembly can pass them.</summary>
    /// <param name="sandbox">Null on a platform with none: every command is refused (<see cref="SandboxReasons.UnsupportedPlatform"/>).</param>
    /// <param name="signals">Where a caller that waits for a folder says so, for tests; none: nobody is told.</param>
    internal CommandRunner(ICommandSandbox? sandbox, ILogger logger, Hosting.EngineSignals? signals)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _sandbox = sandbox;
        _logger = logger;
        _folders = new FolderGate(signals);
    }

    /// <summary>
    /// Feature 0025, AC-2: where each run's registry proxy socket is made, and how the proxy reaches the internet; null when the
    /// head gives none, and no run gets registry access.
    /// </summary>
    public RegistryRoutes? Registries { get; init; }

    /// <summary>The sandbox's values for commands; null without one.</summary>
    public CommandPlatform? Platform => _sandbox?.Platform;

    /// <summary>The folders commands work in now (feature 0045, AC-21).</summary>
    internal FolderGate Folders => _folders;

    /// <summary>
    /// Holds <paramref name="folder"/> as a running command does: until the lease is disposed, no command runs in it or in
    /// a folder inside or around it, so none can swap a folder there for a link while Saffron checks and writes a project's
    /// own files (infosec 3e, M-1 (a)). Waits for a command running there to end.
    /// </summary>
    public Task<IDisposable> HoldFolderAsync(string folder, CancellationToken cancellationToken) => _folders.EnterAsync(folder, cancellationToken);

    /// <summary>A new thread's memory of the repositories its commands make (<see cref="SandboxPolicy.Repositories"/>); null without a sandbox that keeps one.</summary>
    public ThreadRepositories? NewRepositories() => _sandbox?.NewRepositories();

    /// <summary>A thread's kept temporary folder (<see cref="ICommandSandbox.NewTemporary"/>); null without a sandbox that keeps one.</summary>
    public ThreadTemporary? NewTemporary(string folder) => _sandbox?.NewTemporary(folder);

    /// <summary><see cref="ICommandSandbox.SweepTemporaries"/>.</summary>
    public Task SweepTemporaries(string root) => _sandbox?.SweepTemporaries(root) ?? Task.CompletedTask;

    /// <summary><see cref="ICommandSandbox.DeleteTemporaryAsync"/>.</summary>
    public Task<bool> DeleteTemporaryAsync(string folder) => _sandbox?.DeleteTemporaryAsync(folder) ?? Task.FromResult(true);

    /// <summary>The timeout a call asked for, in milliseconds: the default when absent or not positive, at most <see cref="LongestTimeout"/>.</summary>
    public static TimeSpan TimeoutFrom(double? milliseconds) =>
        milliseconds is double asked && asked >= 1 && !double.IsNaN(asked)
            ? TimeSpan.FromMilliseconds(Math.Min(asked, LongestTimeout.TotalMilliseconds))
            : DefaultTimeout;

    /// <summary>The sandbox's folders the rest of a work tree may not be, hold or sit inside (<see cref="ICommandSandbox.NeverShownAround"/>); none without a sandbox.</summary>
    public IReadOnlyList<string> NeverShownAround(string homeDirectory, IReadOnlyList<string> runtimeFolders) =>
        _sandbox?.NeverShownAround(homeDirectory, runtimeFolders) ?? [];

    /// <summary>The sandbox's folders the rest of a work tree may hold but not be or sit inside (<see cref="ICommandSandbox.NotInsideAround"/>); none without a sandbox.</summary>
    public IReadOnlyList<string> NotInsideAround(string homeDirectory) => _sandbox?.NotInsideAround(homeDirectory) ?? [];

    /// <summary>
    /// The self-test, once per app session (the first caller runs it; every later one gets its answer): null when commands
    /// may run, else one of <see cref="SandboxReasons"/>. A refusal for a host socket (<see cref="SandboxReasons.HostSocketUnsafe"/>)
    /// is not kept: the socket may be gone, so the next caller runs the self-test again. Nor is one that says nothing of this machine
    /// (issue #63: <see cref="SandboxReasons.HostSocketsClosing"/>, and <see cref="SandboxReasons.SelfTestTimedOut"/> until it is
    /// <see cref="SandboxReasons.SelfTestNeverEnds"/>, which is kept for <see cref="SelfTestPause"/>). <paramref name="probe"/> is a policy whose working folder exists
    /// and may be written; <paramref name="hiddenPaths"/> paths that exist and that it must not be able to see.
    /// </summary>
    public Task<string?> CheckAsync(SandboxPolicy probe, IReadOnlyList<string> hiddenPaths)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(hiddenPaths);
        return CheckAsync(() => (probe, hiddenPaths));
    }

    /// <summary>As above, with the probe made only by the first caller (it may make a folder and read the home folder).</summary>
    public async Task<string?> CheckAsync(Func<(SandboxPolicy Probe, IReadOnlyList<string> HiddenPaths)> probe) =>
        (await CheckedAsync(probe).ConfigureAwait(false)).Reason;

    /// <summary>ADR 0068, point 10: whether a network run is kept from abstract sockets made outside it (the sandbox's answer).</summary>
    public bool NetworkRunsScopeAbstractSockets => _sandbox?.NetworkRunsScopeAbstractSockets ?? false;

    /// <summary>
    /// As <see cref="CheckAsync(Func{ValueTuple{SandboxPolicy, IReadOnlyList{string}}})"/>, with the words for the agent and the row.
    /// <paramref name="network"/> (feature 0024, AC-7): the self-test of a network run, its probe's policy with the network; its
    /// answer is kept apart from the ordinary one's, so a pass of either never stands in for the other.
    /// </summary>
    /// <param name="registries">
    /// Feature 0025, AC-12: the self-test of a run with registry access, its probe's policy carrying the list; kept apart from the
    /// others. Never with <paramref name="network"/>, which has no proxy (AC-9).
    /// </param>
    public async Task<SandboxCheck> CheckedAsync(Func<(SandboxPolicy Probe, IReadOnlyList<string> HiddenPaths)> probe, bool network = false, bool registries = false)
    {
        ArgumentNullException.ThrowIfNull(probe);
        // Without routes no run gets a proxy, so a self-test "with registries" would be the ordinary one under another key.
        registries = registries && !network && Registries is not null;
        if (!registries)
        {
            return await CachedCheckAsync(probe, network ? NetworkCheck : OrdinaryCheck).ConfigureAwait(false);
        }

        // Review round 1, item 4: a forwarder that fails its own self-test takes registry access away, never commands. The ordinary
        // self-test is then the gate, and every run goes without registries (WithRegistry reads this check's result).
        SandboxCheck withRegistries = await CachedCheckAsync(probe, RegistriesCheck).ConfigureAwait(false);
        return IsForwarderFailure(withRegistries.Reason) ? await CachedCheckAsync(probe, OrdinaryCheck).ConfigureAwait(false) : withRegistries;
    }

    /// <summary>
    /// A self-test with registries that the forwarder may have failed: its probe failed, or the sandbox read a start failure (the
    /// forwarder's refusal). Any other reason (a host socket, the platform) is the sandbox's own, and refuses commands as ever.
    /// </summary>
    private static bool IsForwarderFailure(string? reason) =>
        reason is SandboxReasons.SelfTestFailed or SandboxReasons.SelfTestTimedOut or SandboxReasons.SelfTestNeverEnds or SandboxReasons.StartFailed or RegistryRefusals.ProxyFailed;

    /// <summary>A self-test's reason that may be gone by the next command, which then runs the self-test again.</summary>
    private bool MayPass(int key, string? reason) =>
        reason is SandboxReasons.HostSocketUnsafe or SandboxReasons.HostSocketsClosing or SandboxReasons.SelfTestTimedOut
        || (reason is SandboxReasons.SelfTestNeverEnds or SandboxReasons.NetworkSelfTestNeverEnds && Time.GetElapsedTime(_timedOutAt[key]) >= SelfTestPause);

    /// <summary>The log code for a registries self-test that failed with <paramref name="reason"/>: the proxy's, or the forwarder's.</summary>
    private static string RegistriesFailure(string? reason) => reason == RegistryRefusals.ProxyFailed ? RegistryRefusals.ProxyFailed : RegistryRefusals.ForwarderFailed;

    private const int OrdinaryCheck = 0;
    private const int NetworkCheck = 1;
    private const int RegistriesCheck = 2;

    /// <summary>
    /// Why a run may not be given a proxy, from the self-test with registry access (review round 2, item 3): null once it has
    /// passed; the forwarder's or the proxy's code when it failed; <see cref="RegistryRefusals.Unchecked"/> while it has not run or
    /// is still running, so a run never has a forwarder no self-test proved.
    /// </summary>
    private string? RegistriesUnproven()
    {
        lock (_gate)
        {
            return _checks[RegistriesCheck] is { IsCompletedSuccessfully: true } done
                ? done.Result.Reason is null ? null : RegistriesFailure(done.Result.Reason)
                : RegistryRefusals.Unchecked;
        }
    }

    private Task<SandboxCheck> CachedCheckAsync(Func<(SandboxPolicy Probe, IReadOnlyList<string> HiddenPaths)> probe, int key)
    {
        bool network = key == NetworkCheck;
        bool registries = key == RegistriesCheck;
        lock (_gate)
        {
            if (_checks[key] is { IsCompletedSuccessfully: true } done && MayPass(key, done.Result.Reason))
            {
                _checks[key] = null;
            }

            return _checks[key] ??= Task.Run(() =>
            {
                (SandboxPolicy policy, IReadOnlyList<string> hidden) = probe();
                return SelfTestAsync(key, policy with { SecretFiles = null, Network = network, Registries = registries ? policy.Registries : [], NamedHosts = registries ? policy.NamedHosts : [] }, hidden);
            });
        }
    }

    private async Task<SandboxCheck> SelfTestAsync(int key, SandboxPolicy probe, IReadOnlyList<string> hiddenFile)
    {
        long started = Stopwatch.GetTimestamp();
        string? reason = _sandbox is null ? SandboxReasons.UnsupportedPlatform : _sandbox.Unavailable();
        RefusalDetail? detail = null;
        if (reason is null)
        {
            (reason, detail) = await ProbeAsync(_sandbox!, probe, hiddenFile).ConfigureAwait(false);
        }

        // One self-test of a key runs at a time, and its count and time are read only once it is done, so neither needs a lock.
        if (reason == SandboxReasons.SelfTestTimedOut)
        {
            _timedOutAt[key] = Time.GetTimestamp();
            if (++_timeouts[key] >= MostSelfTestTimeouts)
            {
                reason = key == NetworkCheck ? SandboxReasons.NetworkSelfTestNeverEnds : SandboxReasons.SelfTestNeverEnds;
            }
        }

        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (reason is null)
        {
            SelfTestPassed(_logger, milliseconds);
        }
        else if (probe.WantsProxy && IsForwarderFailure(reason))
        {
            // Review round 1, item 4: not a refusal of commands; the ordinary self-test decides that.
            RegistriesOff(_logger, RegistriesFailure(reason));
        }
        else
        {
            SelfTestFailedWith(_logger, reason, milliseconds);
        }

        return new SandboxCheck(reason, detail);
    }

    private async Task<(string? Reason, RefusalDetail? Detail)> ProbeAsync(ICommandSandbox sandbox, SandboxPolicy probe, IReadOnlyList<string> hiddenPaths)
    {
        // Feature 0025, AC-12: a self-test with registry access runs through its own proxy and forwarder, as a command would.
        (probe, RegistryProxy? proxy) = WithRegistry(probe, isSelfTest: true);
        try
        {
            return await ProbedAsync(sandbox, probe, hiddenPaths).ConfigureAwait(false);
        }
        finally
        {
            await Closed(proxy).ConfigureAwait(false);
        }
    }

    /// <summary>Issue #63: out of time with no probe failed says that the computer is slow, not that the sandbox cannot work.</summary>
    internal static bool RanOutOfTime(int? exit, string output) => exit is null && !output.Contains(SelfTestFail, StringComparison.Ordinal);

    private async Task<(string? Reason, RefusalDetail? Detail)> ProbedAsync(ICommandSandbox sandbox, SandboxPolicy probe, IReadOnlyList<string> hiddenPaths)
    {
        // Host sockets, made first so the probe's mounts cover them, that it must fail to reach (ADR 0067, point 2).
        SelfTestListeners listeners;
        try
        {
            listeners = sandbox.ListenForSelfTest(probe);
        }
        catch (Exception notListening) when (notListening is IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException)
        {
            return (SandboxReasons.SelfTestFailed, null);
        }

        using SelfTestListeners held = listeners;

        // The masks the probe's policy lays that hold something on the host, after their mark: each must show nothing (C-4).
        IReadOnlyList<string> masked = sandbox.SelfTestMasked(probe);
        IReadOnlyList<string> unreachable = held.Addresses.Count == 0 ? [] : [SelfTestUnreachableMark, .. held.Addresses];
        IReadOnlyList<string> probes = masked.Count == 0 ? [.. hiddenPaths, .. unreachable] : [.. hiddenPaths, .. unreachable, SelfTestMaskedMark, .. masked];
        if (probe.Network)
        {
            // Feature 0024, AC-7: the script then does not claim the network is out of reach.
            probes = [SelfTestNetworkMark, .. probes];
        }
        else if (probe.RegistrySocket is not null)
        {
            // Feature 0025, AC-12: the script then proves the forwarder's refusals.
            probes = [SelfTestRegistryMark, .. probes];
        }

        (string output, ControlText control, int? exit, string? failure, RefusalDetail? detail) = await StartAndReadAsync(
            sandbox, probe, ["-c", sandbox.SelfTestScript, "saffron-check", .. probes], SelfTestLimit, live: null, CancellationToken.None).ConfigureAwait(false);
        if (failure is not null)
        {
            return (failure, detail);
        }

        if (exit == 0 && output.Contains(SelfTestOk, StringComparison.Ordinal) && output.EndsWith("\n" + SelfTestEnd + "\n", StringComparison.Ordinal)
            && !output.Contains(SelfTestFail, StringComparison.Ordinal))
        {
            return (null, null);
        }

        // Infosec round 2, Info: the forwarder ran and the proxy let a request through it should have refused.
        if (probe.RegistrySocket is not null && output.Contains(RegistrySandbox.SelfTestRefusalFailed, StringComparison.Ordinal))
        {
            return (RegistryRefusals.ProxyFailed, null);
        }

        if (RanOutOfTime(exit, output))
        {
            return (SandboxReasons.SelfTestTimedOut, null);
        }

        // The program never ran (the sandbox said why on its control stream), or a probe did not hold or was not reached.
        return (output.Contains(SelfTestOk, StringComparison.Ordinal) ? SandboxReasons.SelfTestFailed : sandbox.ReasonFor(control.Start) ?? SandboxReasons.SelfTestFailed, null);
    }

    /// <summary>
    /// Runs <paramref name="command"/> in the sandbox, starting in <paramref name="startDirectory"/> (or the working folder
    /// when that is gone). <paramref name="live"/> is given the output as it arrives. Cancelling kills the sandbox and throws.
    /// </summary>
    public Task<CommandResult> RunAsync(SandboxPolicy policy, string command, string startDirectory, TimeSpan timeout, Action<string>? live, CancellationToken cancellationToken) =>
        RunWatchedAsync(policy, command, startDirectory, timeout, new CommandWatch(new CommandOutput(), live, Began: null), cancellationToken);

    /// <summary>
    /// As <see cref="RunWatchedAsync"/>, started in <paramref name="folder"/> or not at all (feature 0051, AC-12; ADR 0089, point 2). With the lease held, each step below the
    /// working folder must be a real folder and no link, and the shell must be in that very folder before it runs the line; otherwise nothing runs
    /// (<see cref="CommandResult.FolderGone"/>). The policy is the thread's own: only where the command starts is another.
    /// </summary>
    /// <param name="folder">Below the working folder, '/' between names; empty for that one itself, which is started in as any command is.</param>
    public Task<CommandResult> RunInFolderAsync(SandboxPolicy policy, string command, string folder, TimeSpan timeout, CommandWatch watch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(folder);
        return RunFromAsync(policy, command, policy.WorkingDirectory, folder.Length == 0 ? null : folder, timeout, watch, cancellationToken);
    }

    /// <summary>As <see cref="RunAsync"/>, followed by <paramref name="watch"/>.</summary>
    public Task<CommandResult> RunWatchedAsync(SandboxPolicy policy, string command, string startDirectory, TimeSpan timeout, CommandWatch watch, CancellationToken cancellationToken) =>
        RunFromAsync(policy, command, startDirectory, folder: null, timeout, watch, cancellationToken);

    private async Task<CommandResult> RunFromAsync(
        SandboxPolicy policy, string command, string startDirectory, string? folder, TimeSpan timeout, CommandWatch watch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(startDirectory);
        if (_sandbox is null)
        {
            return Refused(SandboxReasons.UnsupportedPlatform);
        }

        if (policy.Refusal is string refusal)
        {
            CommandFailedToStart(_logger, refusal, milliseconds: 0);
            return Refused(refusal);
        }

        if (!CommandPolicy.SaysWhoAllowedItsHosts(policy))
        {
            // Feature 0056, AC-20a: a mistake of Saffron's own. A self-test, which sends nothing and is shown nothing of the user's, doesn't come here.
            CommandFailedToStart(_logger, SandboxReasons.StartFailed, milliseconds: 0);
            return Refused(SandboxReasons.StartFailed);
        }

        // One command at a time in a folder (infosec F-3): no other command can change a protected path between the
        // sandbox's check of it and bwrap's mount, because only a command in an overlapping folder can write there.
        // The wait has no limit of its own (a held turn's Stop or Pause cancels it); the command's timeout starts after it.
        // Feature 0023, infosec F-3: a command that sees the rest of its work tree holds the whole tree, so no other thread's
        // command in another subfolder of it runs at the same time (each would see, and could reach, the other's folder).
        using IDisposable lease = await _folders.EnterAsync(LeasedFolder(policy), cancellationToken).ConfigureAwait(false);
        using IDisposable working = _folders.Working(policy.WorkingDirectory);
        // The sandbox mounts the folder at its resolved path: a name through a link (a data folder on another disk, under the
        // hidden home folder) is not there inside it.
        string fallback = Diagnostics.FolderPaths.Resolved(policy.WorkingDirectory) ?? policy.WorkingDirectory;

        // Feature 0022, AC-11: a remembered folder outside the working folder is never started in; the agent is told.
        (string start, bool startedOver) = NextFolder.StartOf(fallback, startDirectory);

        if (folder is not null)
        {
            if (!IsRealFolder(fallback, folder))
            {
                FolderWasGone(_logger);
                return NoFolder();
            }

            start = fallback + "/" + folder;
        }

        string below = Path.GetRelativePath(fallback, start) is var relative and not "." ? relative : string.Empty;
        long started = Stopwatch.GetTimestamp();
        CommandOutput output = watch.Output;

        // Feature 0055, AC-8: here, where every command starts, so that no way to run one leaves it out.
        if (Permissions.GitGuard.IsPlain(command))
        {
            policy = CommandPolicy.WithoutUserGitSettings(policy);
        }

        if (policy.SecretFiles is SecretFiles secrets)
        {
            // Feature 0056, AC-20a: with the folder held, and before anything of the run is made. No list, or a sandbox that can't use one, is no run.
            IReadOnlyList<LinkedWorktree> startedIn = secrets.CommonDirectory is string common ? _sandbox.WorktreesAround(common, fallback, start) : [];
            IReadOnlySet<string>? committed = _sandbox.HidesSecretFiles ? await secrets.CommittedAsync(startedIn, cancellationToken).ConfigureAwait(false) : null;
            if (committed is null)
            {
                CommandFailedToStart(_logger, SandboxReasons.SecretFilesUnlisted, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return Refused(SandboxReasons.SecretFilesUnlisted);
            }

            policy = policy with { CommittedFiles = committed, WorktreesShown = [.. startedIn.Select(worktree => worktree.Folder)] };
        }

        // Feature 0025, AC-2 and AC-5: the run's own proxy, closed with every tunnel when the run ends or is cancelled.
        (policy, RegistryProxy? proxy) = WithRegistry(policy, isSelfTest: false);
        ControlText control;
        int? exit;
        string? failure;
        RefusalDetail? detail;
        bool byItself = false;
        bool mayHaveRun = true;
        try
        {
            (_, control, exit, failure, detail) = await StartAndReadAsync(
                _sandbox, policy, folder is null ? Arguments(_sandbox.Platform, start, fallback, command) : StrictArguments(_sandbox.Platform, start, command), timeout,
                chunk =>
                {
                    output.Append(chunk);
                    watch.Live?.Invoke(chunk);
                },
                cancellationToken, () => watch.Began?.Invoke(below)).ConfigureAwait(false);
            byItself = failure is null && exit is not null && control.Status is not null;
            mayHaveRun = failure is null && (exit is null || control.Started || control.Status is not null || control.Directory is not null || output.TotalCharacters > 0
                || _sandbox.ReasonFor(control.Start) is null);
        }
        finally
        {
            try
            {
                await Closed(proxy).ConfigureAwait(false);

                // ADR 0081: while the folder is held, so nothing of another command is taken for this one's.
                policy.Repositories?.Ended(byItself);
            }
            finally
            {
                // Feature 0055, AC-15: likewise, so the next command finds it clean, however this one ended and whatever failed above.
                policy.Temporary?.Ended(mayHaveRun);
            }
        }

        RegistryTally? registry = proxy?.Tally();
        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (failure is not null)
        {
            CommandFailedToStart(_logger, failure, milliseconds);
            return Refused(failure, detail);
        }

        if (folder is not null && control.FolderGone && output.TotalCharacters == 0)
        {
            FolderWasGone(_logger);
            return NoFolder();
        }

        bool timedOut = exit is null;
        exit = ExitOf(exit, control.Status);
        string? directory = control.Directory;
        if (!timedOut && directory is null && control.Status is null && !control.Started)
        {
            // The sandbox's own words mean a command that never ran only when no line of the outer shell's says one did (infosec,
            // issue #58; issue #63): a command can write them on the control stream.
            if (_sandbox.ReasonFor(control.Start) is string reason && output.TotalCharacters == 0)
            {
                CommandFailedToStart(_logger, reason, milliseconds);
                return Refused(reason);
            }
        }

        bool statusUnknown = !timedOut && exit is null;
        StringBuilder model = new();
        if (startedOver)
        {
            model.Append(StartedOverNote).Append('\n');
        }

        if (control.SecretFilesHidden > 0)
        {
            model.Append(FilesHiddenNote(control.SecretFilesHidden)).Append('\n');
        }

        if (control.WorktreesHidden > 0)
        {
            model.Append(WorktreesHiddenNote(control.WorktreesHidden)).Append('\n');
        }

        int notes = model.Length;
        if (exit is int code && code != 0)
        {
            model.Append("Exit code ").Append(code.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        if (statusUnknown)
        {
            StatusLost(_logger);
            model.Append(StatusUnknownNote).Append('\n');
        }

        if (control.HidesReflogs && AsksForReflog(command))
        {
            model.Append(HistoryHiddenNote).Append('\n');
        }

        model.Append(output.ForModel());
        if (timedOut)
        {
            model.Append("\nCommand timed out after ").Append(((long)timeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)).Append(" ms");
        }

        if (model.Length == notes)
        {
            model.Append("(no output)");
        }

        string text = model.ToString();
        CommandRan(_logger, exit ?? -1, timedOut, output.TotalCharacters, milliseconds);
        if (policy.Network)
        {
            // Feature 0024, AC-9: that it had the network; never the command or a host.
            CommandHadNetwork(_logger);
        }

        return new CommandResult(text, output.Kept(), output.Truncated, exit, timedOut, directory) { TotalCharacters = output.TotalCharacters, Registry = registry, SecretFilesHidden = control.SecretFilesHidden, WorktreesHidden = control.WorktreesHidden };
    }

    /// <summary>PLACEHOLDER wording (feature 0056, AC-20a): why a file read as empty, and why it couldn't be changed. Never which.</summary>
    internal static string FilesHiddenNote(int files) => files == 1
        ? "1 file that may hold secrets was empty for this command. It was read-only, and couldn't be replaced or removed in this run."
        : files.ToString(CultureInfo.InvariantCulture) + " files that may hold secrets were empty for this command. They were read-only, and couldn't be replaced or removed in this run.";

    /// <summary>PLACEHOLDER wording (feature 0056, AC-20a), as <see cref="FilesHiddenNote"/>: why a folder read as empty, and why a write to it failed. Never which.</summary>
    internal static string WorktreesHiddenNote(int worktrees) => worktrees == 1
        ? "1 other worktree of this repository in the folder was shown empty and read-only for this command."
        : worktrees.ToString(CultureInfo.InvariantCulture) + " other worktrees of this repository in the folder were shown empty and read-only for this command.";

    /// <summary>Whether a command, as written, asks git for a reflog or a stash.</summary>
    private static bool AsksForReflog(string command) =>
        command.Contains("reflog", StringComparison.Ordinal) || command.Contains("stash", StringComparison.Ordinal) || command.Contains("@{", StringComparison.Ordinal);

    /// <summary>The run's proxy closed, with every tunnel, and its socket removed; nothing without one.</summary>
    private static ValueTask Closed(RegistryProxy? proxy) => proxy?.DisposeAsync() ?? ValueTask.CompletedTask;

    /// <summary>Whether a run under <paramref name="policy"/> gets a proxy of its own, as <see cref="WithRegistry"/> decides it; asked before the checker is (feature 0046, AC-6a).</summary>
    internal bool CanGiveProxy(SandboxPolicy policy) => policy.WantsProxy && Registries is not null && _sandbox is not null && _sandbox.RegistryRefusal(policy) is null && RegistriesUnproven() is null;

    /// <summary>
    /// Feature 0025, AC-2, AC-8 and AC-9: <paramref name="policy"/> with its own proxy's socket and the proxy variables, when it has
    /// registry access, no network, and the sandbox can forward; otherwise as it is, with no proxy. A proxy that cannot be made
    /// leaves the run as without access, as does a sandbox that cannot forward; each is logged by its code.
    /// </summary>
    private (SandboxPolicy Policy, RegistryProxy? Proxy) WithRegistry(SandboxPolicy policy, bool isSelfTest)
    {
        if (!policy.WantsProxy || Registries is null || _sandbox is null)
        {
            return (policy, null);
        }

        if (_sandbox.RegistryRefusal(policy) is string refusal)
        {
            RegistriesOff(_logger, refusal);
            return (policy, null);
        }

        // A self-test's own probe goes through its proxy; a command's only once that self-test has passed.
        if (!isSelfTest && RegistriesUnproven() is string unproven)
        {
            RegistriesOff(_logger, unproven);
            return (policy, null);
        }

        try
        {
            RegistryProxy proxy = Registries.Open(policy.Registries, policy.NamedHosts, policy.MostSentToNamedSite, _logger);
            return (RegistrySandbox.WithProxy(policy, proxy.SocketPath), proxy);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException)
        {
            RegistriesOff(_logger, RegistryRefusals.SocketFailed);
            return (policy, null);
        }
    }

    /// <summary>The folder a command holds while it runs: the outermost folder it is shown around its working folder, else that.</summary>
    private static string LeasedFolder(SandboxPolicy policy) =>
        policy.ReadOnlyAround
            .Where(around => Diagnostics.FolderPaths.IsInside(policy.WorkingDirectory, around))
            .OrderBy(around => around.Length)
            .FirstOrDefault() ?? policy.WorkingDirectory;

    /// <summary>A refusal: what the agent is told is plain; the detail (a host socket and its program) is kept apart, for the user's row.</summary>
    private static CommandResult Refused(string reason, RefusalDetail? detail = null) =>
        new(SandboxMessages.For(reason), string.Empty, KeptTruncated: false, ExitCode: null, TimedOut: false, Directory: null, SandboxFailure: reason) { Detail = detail };

    private static CommandResult NoFolder() =>
        new(string.Empty, string.Empty, KeptTruncated: false, ExitCode: null, TimedOut: false, Directory: null) { FolderGone = true };

    /// <summary>Whether each step from <paramref name="working"/> to <paramref name="folder"/> below it is a real folder and no link. Only plain names are steps.</summary>
    private static bool IsRealFolder(string working, string folder)
    {
        string at = working;
        foreach (string step in folder.Split('/'))
        {
            if (step is "" or "." or "..")
            {
                return false;
            }

            at = at + "/" + step;
            if (new DirectoryInfo(at) is not { Exists: true, LinkTarget: null })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The command's exit code (feature 0028, round 5; ADR 0079): the process's, unless it is 0, which a status line on the control
    /// stream must confirm. .NET's <c>Process.ExitCode</c> once read 0 for a shell whose EXIT trap saw 1;
    /// a non-zero from either is taken, so neither that nor a status line a command forged turns a failure into a pass. A 0 with no
    /// status line is none: how the command ended is not known. No exit code (a timeout) stays none.
    /// </summary>
    /// <param name="told">What the control stream's status lines tell (<see cref="ControlText.Status"/>).</param>
    internal static int? ExitOf(int? process, int? told) => process is 0 ? told : process;

    /// <summary>
    /// As <see cref="StartedOnceAsync"/>, started again when the sandbox stopped at the cover of a host socket that had closed since
    /// Saffron looked (issue #63). Each start looks at the host's sockets anew and covers every one of them, so none has a looser
    /// sandbox than the first would have. Never when the program may have run: its first line, or any output, says it did. A
    /// socket named at two starts together is there and cannot be covered: that is the sandbox's own failure, as any other.
    /// <paramref name="timeout"/> runs from the first start's end: the time Saffron takes to look at the host for it is not the
    /// command's. That of any start after it is, so starting again is bounded by it, and a stop or its end makes no other start.
    /// </summary>
    private async Task<(string Output, ControlText Control, int? Exit, string? Failure, RefusalDetail? Detail)> StartAndReadAsync(
        ICommandSandbox sandbox, SandboxPolicy policy, IReadOnlyList<string> arguments, TimeSpan timeout, Action<string>? live, CancellationToken cancellationToken, Action? began = null)
    {
        using CancellationTokenSource clock = new(Timeout.InfiniteTimeSpan, Time);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, clock.Token);
        string? before = null;
        for (int start = 1; ; start++)
        {
            (string output, ControlText control, int? exit, string? failure, RefusalDetail? detail, string? stoppedAt) =
                await StartedOnceAsync(sandbox, policy, arguments, live, limit, start == 1 ? () => clock.CancelAfter(timeout) : null, began, cancellationToken).ConfigureAwait(false);
            if (stoppedAt is null || string.Equals(stoppedAt, before, StringComparison.Ordinal))
            {
                return (output, control, exit, failure, detail);
            }

            if (start == MostStarts)
            {
                return (output, control, null, SandboxReasons.HostSocketsClosing, null);
            }

            before = stoppedAt;
            StartedAgain(_logger, start);
        }
    }

    /// <summary>Starts the shell, reads both streams to their end, and waits; on the timeout or a cancel the sandbox is killed.</summary>
    /// <returns>The output (when no <paramref name="live"/> reader took it), the control text, the exit code (null on a timeout) a sandbox failure, what only the user is told of it, and the closed host socket it stopped at before the program ran.</returns>
    private static async Task<(string Output, ControlText Control, int? Exit, string? Failure, RefusalDetail? Detail, string? StoppedAt)> StartedOnceAsync(
        ICommandSandbox sandbox, SandboxPolicy policy, IReadOnlyList<string> arguments, Action<string>? live, CancellationTokenSource limit, Action? started, Action? began, CancellationToken cancellationToken)
    {
        ISandboxProcess process;
        try
        {
            limit.Token.ThrowIfCancellationRequested();
            process = sandbox.Start(policy, Shell, arguments, limit.Token);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            // Stopped, or out of time, before anything of this start ran.
            cancellationToken.ThrowIfCancellationRequested();
            return (string.Empty, new ControlText(), null, null, null, null);
        }
        catch (SandboxStartException problem)
        {
            return (string.Empty, new ControlText(), null, problem.Reason, problem.Detail, null);
        }

        started?.Invoke();
        await using (process.ConfigureAwait(false))
        {
            StringBuilder collected = new();
            bool said = false;
            Lock beginning = new();

            // Its first line on the control stream, or any output: the two streams are read side by side.
            void Began()
            {
                lock (beginning)
                {
                    began?.Invoke();
                    began = null;
                }
            }

            Task reading = ReadTextAsync(process.Output, chunk =>
            {
                said = true;
                Began();
                (live ?? (text => collected.Append(text)))(chunk);
            });
            ControlText controlText = new() { HidesReflogs = process.HidesReflogs, SecretFilesHidden = process.SecretFilesHidden, WorktreesHidden = process.WorktreesHidden };
            Task control = ReadTextAsync(process.Control, chunk =>
            {
                controlText.Append(chunk);
                if (controlText.Started)
                {
                    Began();
                }
            });
            int? exit;
            try
            {
                exit = await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                await Task.WhenAll(reading, control).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested)
            {
                process.Kill();
                await Observe(reading, control).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                exit = null;
            }

            if (control.IsCompleted)
            {
                // Not so only after a timeout, with a stray still writing: nothing more is read of it then.
                controlText.End();
            }

            string? stoppedAt = exit is null || said || controlText.Started ? null : process.StoppedAtCover(controlText.Start);
            return (collected.ToString(), controlText, exit, null, null, stoppedAt);
        }
    }

    private static async Task ReadTextAsync(Stream stream, Action<string> chunk)
    {
        Decoder decoder = Utf8.GetDecoder();
        byte[] bytes = new byte[16 * 1024];
        char[] chars = new char[Utf8.GetMaxCharCount(bytes.Length)];
        int read;
        try
        {
            while ((read = await stream.ReadAsync(bytes).ConfigureAwait(false)) > 0)
            {
                int count = decoder.GetChars(bytes, 0, read, chars, 0, flush: false);
                if (count > 0)
                {
                    chunk(new string(chars, 0, count));
                }
            }
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException)
        {
            // The sandbox was killed and took the pipe with it.
        }

        int last = decoder.GetChars(bytes, 0, 0, chars, 0, flush: true);
        if (last > 0)
        {
            chunk(new string(chars, 0, last));
        }
    }

    private static async Task Observe(params Task[] tasks)
    {
        try
        {
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException or TimeoutException)
        {
            // A pipe still held by a stray is not waited for: the pid namespace ends it with the sandbox.
        }
    }

    // Codes, counts and times only: never a command, its output or a folder.
    [LoggerMessage(EventId = 1090, Level = LogLevel.Information, Message = "Sandbox self-test passed in {Milliseconds} ms")]
    private static partial void SelfTestPassed(ILogger logger, long milliseconds);

    [LoggerMessage(EventId = 1091, Level = LogLevel.Warning, Message = "Sandbox self-test failed: {Reason}, after {Milliseconds} ms; commands are refused")]
    private static partial void SelfTestFailedWith(ILogger logger, string reason, long milliseconds);

    [LoggerMessage(EventId = 1092, Level = LogLevel.Information, Message = "Command ran: exit {ExitCode}, timed out {TimedOut}, {Characters} characters out, {Milliseconds} ms")]
    private static partial void CommandRan(ILogger logger, int exitCode, bool timedOut, long characters, long milliseconds);

    [LoggerMessage(EventId = 1144, Level = LogLevel.Warning, Message = "A part's command didn't start: its folder is gone, or a link stands in for it")]
    private static partial void FolderWasGone(ILogger logger);

    [LoggerMessage(EventId = 1140, Level = LogLevel.Warning, Message = "Command ended with its exit status unknown: the process said 0 and no status line came")]
    private static partial void StatusLost(ILogger logger);

    // Issue #63: a count only, never a path.
    [LoggerMessage(EventId = 1141, Level = LogLevel.Information, Message = "A host socket closed as a command started; started again after start {Start}")]
    private static partial void StartedAgain(ILogger logger, int start);

    [LoggerMessage(EventId = 1093, Level = LogLevel.Warning, Message = "Command sandbox failed to start: {Reason}, after {Milliseconds} ms")]
    private static partial void CommandFailedToStart(ILogger logger, string reason, long milliseconds);

    [LoggerMessage(EventId = 1108, Level = LogLevel.Information, Message = "Command ran with the network, as the user allowed for this run")]
    private static partial void CommandHadNetwork(ILogger logger);

    // Feature 0025: a code only, never a path or a host.
    [LoggerMessage(EventId = 1131, Level = LogLevel.Warning, Message = "A command ran without registry access: {Reason}")]
    private static partial void RegistriesOff(ILogger logger, string reason);
}
