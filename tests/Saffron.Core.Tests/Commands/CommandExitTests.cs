using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0028, round 5: a command's exit code. .NET's <c>Process.ExitCode</c> once read 0 for a shell whose own EXIT trap saw
/// status 1 (one in 3,311 commands under load), and a check that passes on a wrong 0 is the false pass loops must never make. The
/// wrapper's trap writes the shell's own status on the control stream; a non-zero from either the shell or the process is the
/// command's exit code, so neither a wrong 0 from the runtime nor a status line a command forged can turn a failure into a pass.
/// Issue #58, ADR 0079: a second shell, outside the command's, writes the status however the command's own ended; a 0 no status line
/// confirms is unknown, never a pass.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
public sealed class CommandExitTests : IDisposable
{
    /// <summary>Resolved: a Mac's temporary folder is reached through a link, and the command's shell says where it really is.</summary>
    private readonly string _root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-exit-").FullName)!;
    private const string OwnSignals = "HUP,INT,QUIT,USR1,USR2,ALRM,TERM";

    // Issue #58: whatever this test run was started with. Under nohup it ignores HUP, and so would every command below.
    private readonly FakeCommandSandbox _sandbox = new() { SignalOption = "--default-signal=" + OwnSignals };
    private readonly CommandRunner _runner;

    public CommandExitTests()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The stand-in sandbox runs bash.");
        Directory.CreateDirectory(Work);
        _runner = new CommandRunner(_sandbox, NullLogger.Instance);
    }

    private string Work => Path.Combine(_root, "work");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_failing_command_fails_when_the_process_is_reported_to_have_exited_0()
    {
        _sandbox.ReportsExit = 0;

        CommandResult result = await RunAsync("exit 1");

        (result.ExitCode, result.IsError).ShouldBe((1, true));
    }

    [Fact]
    public async Task A_passing_command_passes_when_the_process_is_reported_to_have_exited_0()
    {
        _sandbox.ReportsExit = 0;

        CommandResult result = await RunAsync("true");

        result.ExitCode.ShouldBe(0);
    }

    [Theory]
    [InlineData("f() { exit 1; }; f", 1)]
    [InlineData("kill -TERM $$", 143)]
    [InlineData("kill -INT $$", 130)]
    [InlineData("kill -HUP $$", 129)]
    [InlineData("kill -QUIT $$", 131)]
    [InlineData("kill -USR1 $$", 138)]
    [InlineData("kill -USR2 $$", 140)]
    [InlineData("kill -ALRM $$", 142)]
    public async Task A_command_that_exits_from_inside_its_own_shell_still_says_its_status(string command, int status)
    {
        // Review of round 5: an exit inside the wrapper's group ran the trap with the control stream closed.
        _sandbox.ReportsExit = 0;

        CommandResult result = await RunAsync(command);

        result.ExitCode.ShouldBe(status);
    }

    [Fact]
    public async Task A_command_has_every_signal_as_a_terminal_gives_it_whatever_saffron_was_started_with()
    {
        // Issue #34: .NET's runtime ignores SIGPIPE, and nohup SIGHUP; what a shell starts with ignored, it can neither trap nor
        // die of (issue #58), and every program it starts ignores it too.
        _sandbox.SignalOption = "--ignore-signal=HUP,PIPE,TSTP,XFSZ";
        _sandbox.ReportsExit = 0;

        (await RunAsync(SignalsNotAtTheirDefault)).Kept.ShouldBe(NoneIgnoredOrBlocked);
        (await RunAsync("kill -HUP $$; echo not reached")).ExitCode.ShouldBe(129);
    }

    /// <summary>Linux's own record of the process. A Mac has no <c>/proc</c>: perl reads the same there from inside, but for SIGFPE, which it ignores for itself.</summary>
    private static string SignalsNotAtTheirDefault => OperatingSystem.IsMacOS()
        ? "/usr/bin/perl -MPOSIX -e '$b = POSIX::SigSet->new; sigprocmask(SIG_BLOCK, POSIX::SigSet->new, $b); "
            + "print \"ignored:\", (map { \" $_\" } sort grep { $_ ne \"FPE\" && ($SIG{$_} // \"\") eq \"IGNORE\" } keys %SIG), \"\\n\"; "
            + "print \"blocked:\", (map { \" $_\" } grep { $b->ismember($_) } 1..31), \"\\n\"'"
        : "grep -E '^Sig(Blk|Ign):' /proc/self/status";

    private static string NoneIgnoredOrBlocked => OperatingSystem.IsMacOS() ? "ignored:\nblocked:\n" : "SigBlk:\t0000000000000000\nSigIgn:\t0000000000000000\n";

    [Fact]
    public async Task A_signal_that_is_ignored_is_seen_as_ignored()
    {
        // The guard on the test above: what it reads does show an ignored signal.
        (string program, IReadOnlyList<string> arguments) = FakeCommandSandbox.WithSignals("--ignore-signal=HUP,XFSZ", CommandRunner.Shell, ["-c", SignalsNotAtTheirDefault]);
        using Process process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
        string seen = await process.StandardOutput.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);

        // Not compared whole: what started the tests may have more ignored.
        seen.ShouldMatch(OperatingSystem.IsMacOS() ? "^ignored: HUP .*XFSZ\\n" : "SigIgn:\\t0000000001[0-9a-f]{5}[13579bdf]\\n");
    }

    [Fact]
    public async Task What_puts_the_signals_back_leaves_nothing_in_the_commands_environment()
    {
        // Issue #34: uutils' env, asked for the default signals, says so to what it starts in RUST_SIGPIPE; GNU's does not, so it
        // is set here, and the test holds under either.
        ProcessStartInfo info = new(CommandRunner.Shell, CommandRunner.Arguments(_sandbox.Platform, Work, Work, "env"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment["RUST_SIGPIPE"] = "default";
        info.Environment["KEPT"] = "yes";

        using Process process = Process.Start(info)!;
        Task<string> error = process.StandardError.ReadToEndAsync(Token);
        string output = await process.StandardOutput.ReadToEndAsync(Token);
        await error;
        await process.WaitForExitAsync(Token);

        output.ShouldContain("KEPT=yes");
        output.ShouldNotContain("RUST_SIGPIPE");
    }

    [Theory]
    [InlineData("kill -PIPE $$; exit 0")]
    [InlineData("set -o pipefail; yes | head -1")]
    public async Task A_broken_pipe_that_ends_the_command_is_its_status(string command)
    {
        _sandbox.ReportsExit = 0;

        (await RunAsync(command)).ExitCode.ShouldBe(141);
    }

    [Fact]
    public async Task A_command_ends_with_its_own_status_when_no_one_reads_the_control_stream_any_more()
    {
        // Issue #34: the outer shell goes on ignoring SIGPIPE, and the command's shell does while it writes its folder.
        (string program, IReadOnlyList<string> arguments) = FakeCommandSandbox.WithSignals(
            "--default-signal=PIPE", CommandRunner.Shell, CommandRunner.Arguments(_sandbox.Platform, Work, Work, "echo started; read -r _; exit 7"));
        ProcessStartInfo info = new(program)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info)!;
        (await process.StandardOutput.ReadLineAsync(Token)).ShouldBe("started");
        process.StandardError.Close();
        await process.StandardInput.WriteLineAsync("go".AsMemory(), Token);
        process.StandardInput.Close();
        await process.WaitForExitAsync(Token);

        process.ExitCode.ShouldBe(7);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_command_runs_with_the_signals_as_they_came_where_they_cannot_be_put_back(bool there)
    {
        // An env from before coreutils 8.31 refuses the option: a program that always fails stands in for it. A Mac may have no perl: one that is not there.
        string reset = !there ? Path.Combine(_root, "no-such-program") : File.Exists("/usr/bin/false") ? "/usr/bin/false" : "/bin/false";
        CommandPlatform platform = _sandbox.Platform with { SignalReset = [reset, "--default-signal"] };

        (int exit, string said, string control) = await StartedAsync(CommandRunner.Arguments(platform, Work, Work, "echo ran; exit 7"));

        (exit, said).ShouldBe((7, "ran\n"));
        control.ShouldContain("\n" + CommandRunner.ExitMarker + "7\n");
    }

    // --- feature 0054, AC-6

    [Fact]
    public async Task A_shell_that_cannot_be_started_after_the_signals_are_put_back_is_not_success()
    {
        // The trial has passed, so what puts them back is there. On a Mac perl ends with 0 when it cannot start a program, unless told otherwise.
        string[] arguments = [.. CommandRunner.Arguments(_sandbox.Platform, Work, Work, "echo ran")];
        string start = "\"${d[@]}\" " + CommandRunner.Shell + " ";
        arguments[1].ShouldContain(start);
        arguments[1] = arguments[1].Replace(start, "\"${d[@]}\" /no/such/shell ", StringComparison.Ordinal);

        (int exit, string said, string control) = await StartedAsync(arguments);

        // GNU's env says why on the control stream, perl nothing.
        (exit, said).ShouldBe((127, string.Empty));
        control.ShouldEndWith("\nSAFFRON-EXIT:127\n");
    }

    [Fact]
    public async Task The_control_stream_holds_only_saffrons_own_lines_in_a_commands_cleared_environment()
    {
        await using ISandboxProcess process = _sandbox.Start(Policy(), CommandRunner.Shell, CommandRunner.Arguments(_sandbox.Platform, Work, Work, "env >&2"), Token);
        using StreamReader output = new(process.Output);
        using StreamReader control = new(process.Control);
        Task<string> controlled = control.ReadToEndAsync(Token);

        (await output.ReadToEndAsync(Token)).ShouldContain("LANG=C.UTF-8\n");
        (await controlled).ShouldBe($"\nSAFFRON-START\n\nSAFFRON-CWD:{Work}\n\nSAFFRON-EXIT:0\n");
    }

    [Fact]
    public async Task A_word_of_what_puts_the_signals_back_reaches_it_whatever_is_in_it()
    {
        const string script = """W='it'"'"'s $HOME `id` "x" \\'; export W; exec "$@" """;
        CommandPlatform platform = _sandbox.Platform with { SignalReset = ["/bin/sh", "-c", script, "sh"] };

        (int exit, string said, _) = await StartedAsync(CommandRunner.Arguments(platform, Work, Work, "printf '%s' \"$W\""));

        (exit, said).ShouldBe((0, """it's $HOME `id` "x" \\"""));
    }

    private static async Task<(int Exit, string Output, string Control)> StartedAsync(IReadOnlyList<string> arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo(CommandRunner.Shell, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        Task<string> control = process.StandardError.ReadToEndAsync(Token);
        string said = await process.StandardOutput.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        return (process.ExitCode, said, await control);
    }

    [Fact]
    public void The_runner_has_its_sandboxs_own_values()
    {
        _runner.Platform.ShouldBeSameAs(_sandbox.Platform);
    }

    /// <summary>AC-7: a platform with no sandbox, as the Mac app is composed.</summary>
    [Fact]
    public async Task With_no_sandbox_every_command_is_refused_as_an_unsupported_platform()
    {
        CommandRunner none = new(sandbox: null, NullLogger.Instance);

        CommandResult result = await none.RunAsync(Policy(), "touch ran", Work, TimeSpan.FromSeconds(30), live: null, Token);

        (result.SandboxFailure, none.Platform, File.Exists(Path.Combine(Work, "ran"))).ShouldBe(("unsupported_platform", null, false));
        (await none.CheckAsync(Policy(), [])).ShouldBe("unsupported_platform");
    }

    [Theory]
    [InlineData("kill -KILL $$", 137)]
    [InlineData("kill -SEGV $$", 139)]
    [InlineData("kill -FPE $$", 136)]
    [InlineData("exec bash -c 'exit 3'", 3)]
    [InlineData("exec bash -c 'kill -KILL $$'", 137)]
    [InlineData("trap 'echo bye' EXIT; exit 4", 4)]
    [InlineData("trap - TERM; kill -TERM $$", 143)]
    [InlineData("exec 10>&-; f() { exit 6; }; f", 6)]
    [InlineData("exec 0>&- 1>&- 2>&- 3>&- 10>&-; false", 1)]
    public async Task A_command_whose_shell_never_writes_its_status_still_fails(string command, int status)
    {
        // Issue #58: the shell's own trap wrote the status, so a shell killed outright, replaced or with its own trap wrote none.
        _sandbox.ReportsExit = 0;

        CommandResult result = await RunAsync(command);

        (result.ExitCode, result.IsError).ShouldBe((status, true));
    }

    [Theory]
    [InlineData("exec true")]
    [InlineData("trap 'echo bye' EXIT; true")]
    [InlineData("exec 0>&- 1>&- 2>&- 3>&- 10>&-; f() { exit 0; }; f")]
    [InlineData("head -c 200000 /dev/zero | tr '\\0' x >&10; true")]
    public async Task A_command_that_ends_normally_without_its_shells_own_lines_passes(string command)
    {
        CommandResult result = await RunAsync(command);

        (result.ExitCode, result.IsError).ShouldBe((0, false));
    }

    [Fact]
    public async Task A_status_that_never_comes_is_not_success()
    {
        _sandbox.ReportsExit = 0;
        _sandbox.Control = _ => Stream.Null;

        CommandResult result = await RunAsync("echo out");

        (result.ExitCode, result.TimedOut, result.StatusUnknown, result.IsError).ShouldBe((null, false, true, true));
        result.ForModel.ShouldBe(CommandRunner.StatusUnknownNote + "\nout");
    }

    // --- the lines read as the control stream arrives, whatever a command floods it with

    /// <summary>More than any part of the control stream that is kept.</summary>
    private static readonly string Flood = string.Concat(Enumerable.Repeat("abc\n", 100_000));

    private const string Lines = "\nSAFFRON-CWD:/usr\n\nSAFFRON-EXIT:0\n";

    [Fact]
    public async Task A_status_with_a_flood_on_both_sides_is_read()
    {
        // Review of issue #58: a command's background subshells still writing on fd 10 pushed the line out of the kept text.
        CommandResult result = await ControlledAsync(Flood + Lines + Flood);

        (result.ExitCode, result.Directory).ShouldBe((0, "/usr"));
    }

    [Fact]
    public async Task A_failure_deep_in_a_flood_wins_over_a_zero_before_and_after_it()
    {
        CommandResult result = await ControlledAsync(Lines + Flood + "\nSAFFRON-EXIT:3\n" + Flood + Lines);

        result.ExitCode.ShouldBe(3);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData(null)]
    public async Task A_status_whose_line_another_writer_began_is_read(string? begun)
    {
        // Bash writes the newline before its line and the line itself in two writes, so a flood can come between them; null: a
        // flood with no newline of its own.
        string before = begun ?? new string('x', 300_000);

        CommandResult result = await ControlledAsync("\n" + before + "SAFFRON-CWD:/usr\n\n" + before + "SAFFRON-EXIT:0\n");

        (result.ExitCode, result.Directory).ShouldBe((0, "/usr"));
    }

    [Fact]
    public async Task A_status_split_just_where_a_line_that_never_ended_is_cut_is_read()
    {
        // The cut keeps the end of the line, which is where the marker's first part is.
        byte[] endless = Encoding.UTF8.GetBytes(new string('x', (2 * ControlText.Kept) - 5));

        CommandResult result = await ControlledAsync([endless, "SAFFRON-EX"u8.ToArray(), "IT:0\n"u8.ToArray()]);

        result.ExitCode.ShouldBe(0);
    }

    [Fact]
    public async Task A_line_split_anywhere_between_two_reads_is_read()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(Lines.Replace("/usr", "/usr/é", StringComparison.Ordinal));
        for (int at = 1; at < bytes.Length; at++)
        {
            CommandResult result = await ControlledAsync([bytes[..at], bytes[at..]]);

            (result.ExitCode, result.Directory).ShouldBe((0, "/usr/é"), $"split at byte {at}");
        }
    }

    [Fact]
    public async Task Bytes_that_are_not_utf_8_before_a_line_do_not_hide_it()
    {
        CommandResult result = await ControlledAsync([[0xFF, 0xE2, 0x82], "\nSAFFRON-CWD:/usr\n\n"u8.ToArray(), [0xF0, 0x9F], "SAFFRON-EXIT:0\n"u8.ToArray(), [0xC3]]);

        (result.ExitCode, result.Directory).ShouldBe((0, "/usr"));
    }

    [Theory]
    [InlineData("SAFFRON-EXIT:0 and more\n")]
    [InlineData("SAFFRON-EXIT:-1\n")]
    [InlineData("SAFFRON-EXIT 0\n")]
    [InlineData("SAFFRON-EXI\nT:0\n")]
    public async Task Words_that_are_not_a_status_line_confirm_nothing(string control)
    {
        CommandResult result = await ControlledAsync(control);

        result.StatusUnknown.ShouldBeTrue();
    }

    [Fact]
    public async Task A_folder_line_cut_off_before_its_end_is_not_a_folder()
    {
        CommandResult result = await ControlledAsync("\nSAFFRON-EXIT:0\n\nSAFFRON-CWD:/us");

        (result.ExitCode, result.Directory).ShouldBe((0, null));
    }

    [Fact]
    public async Task The_sandboxs_own_words_and_no_status_line_are_a_refusal()
    {
        _sandbox.ControlReason = SandboxReasons.StartFailed;

        CommandResult result = await ControlledAsync("bwrap: Can't make the namespace\n");

        (result.SandboxFailure, result.StatusUnknown).ShouldBe((SandboxReasons.StartFailed, false));
        _sandbox.ReasonAskedOf.ShouldBe("bwrap: Can't make the namespace\n");
    }

    [Fact]
    public async Task Only_the_start_of_a_flooded_control_stream_is_kept_for_the_sandboxs_reason()
    {
        _sandbox.ControlReason = SandboxReasons.StartFailed;

        await ControlledAsync("bwrap: first\n" + Flood);

        (_sandbox.ReasonAskedOf!.StartsWith("bwrap: first\n", StringComparison.Ordinal), _sandbox.ReasonAskedOf.Length <= 64 * 1024).ShouldBe((true, true));
    }

    [Fact]
    public void A_line_that_never_ends_is_not_kept_whole()
    {
        // Its start is given up once the line is past the bound, so a folder line begun there is not one when it ends at last.
        ControlText control = new();
        control.Append(CommandRunner.DirectoryMarker + "/" + new string('x', ControlText.Kept));
        control.Append(new string('x', ControlText.Kept));
        control.Append("\n");
        control.Directory.ShouldBeNull();
    }

    private Task<CommandResult> ControlledAsync(string control) => ControlledAsync([Encoding.UTF8.GetBytes(control)]);

    /// <summary>A command that says nothing, its process reported to have exited 0, and whose control stream is exactly <paramref name="pieces"/>.</summary>
    private Task<CommandResult> ControlledAsync(byte[][] pieces)
    {
        _sandbox.ReportsExit = 0;
        _sandbox.Control = _ => new PiecesStream(pieces);
        return RunAsync("true");
    }

    [Fact]
    public async Task A_failure_the_process_tells_needs_no_status_line()
    {
        // A fixed code: the runtime's own is what cannot be trusted (ADR 0079, wrong 9 times in 19,200 under load).
        _sandbox.Control = _ => Stream.Null;
        _sandbox.ReportsExit = 7;

        CommandResult result = await RunAsync("exit 7");

        (result.ExitCode, result.StatusUnknown).ShouldBe((7, false));
    }

    [Fact]
    public async Task A_status_that_comes_after_the_process_has_ended_is_waited_for()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Task<int>> program = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _sandbox.ReportsExit = 0;
        _sandbox.NextProgram = program;
        _sandbox.Control = stream => new HeldStream(stream, release.Task);

        Task<CommandResult> running = RunAsync("kill -HUP $$");
        await (await program.Task.WaitAsync(Token)).WaitAsync(Token);
        running.IsCompleted.ShouldBeFalse();
        release.SetResult();

        (await running).ExitCode.ShouldBe(129);
    }

    [Theory]
    [InlineData("f() { exit 1; }; f")]
    [InlineData("kill -TERM $$")]
    public async Task A_command_that_exits_from_inside_its_own_shell_leaves_its_folder_and_no_error_text(string command)
    {
        CommandResult result = await RunAsync("cd /usr; " + command);

        (result.Directory, result.Kept.Contains("Bad file descriptor", StringComparison.Ordinal)).ShouldBe(("/usr", false));
    }

    [Fact]
    public async Task A_command_s_own_fd_3_never_gets_saffron_s_lines()
    {
        // Review of the follow-up: on an exit inside the group, the trap wrote to the fd 3 the command had opened.
        _sandbox.ReportsExit = 0;

        CommandResult result = await RunAsync("exec 3>mine.txt; f() { exit 1; }; f");

        (result.ExitCode, result.Directory, File.ReadAllText(Path.Combine(Work, "mine.txt"))).ShouldBe((1, Work, string.Empty));
    }

    [Fact]
    public async Task A_command_cannot_take_fd_10_for_itself()
    {
        // Bash keeps its copy of the control stream at fd 10 while the command runs: the command's own "exec 10>file" does
        // nothing, and what it writes on fd 10 goes to the control stream, never to its file or its output.
        CommandResult result = await RunAsync("exec 10>mine.txt; echo written >&10; true");

        (result.Kept, File.ReadAllText(Path.Combine(Work, "mine.txt")), result.Directory).ShouldBe((string.Empty, string.Empty, Work));
    }

    [Fact]
    public async Task A_pipeline_whose_reader_stops_early_ends_as_in_a_terminal()
    {
        // Issue #34: "yes" is ended by SIGPIPE and says nothing, where it ended with 1 and "Broken pipe".
        CommandResult result = await RunAsync("yes | head -1; echo \"${PIPESTATUS[@]}\"");

        (result.ExitCode, result.Kept).ShouldBe((0, "y\n141 0\n"));
    }

    [Theory]
    [InlineData(0, "\nSAFFRON-CWD:/w\n", null)]
    [InlineData(0, "\nSAFFRON-EXIT:1\nSAFFRON-CWD:/w\n", 1)]
    [InlineData(3, "\nSAFFRON-EXIT:0\nSAFFRON-CWD:/w\n", 3)]
    [InlineData(3, "\nSAFFRON-EXIT:5\n", 3)]
    [InlineData(0, "\nSAFFRON-EXIT:0\n", 0)]
    [InlineData(0, "", null)]
    [InlineData(0, "\nSAFFRON-EXIT:", null)]
    [InlineData(0, "\nSAFFRON-EXIT:x\n", null)]
    [InlineData(0, "\nSAFFRON-EXIT:0\nSAFFRON-EXIT:2\n", 2)]
    [InlineData(0, "\nSAFFRON-EXIT:1\nSAFFRON-CWD:/w\nSAFFRON-EXIT:0\n", 1)]
    public void The_exit_code_is_the_process_s_unless_it_is_0_which_a_status_line_must_confirm(int process, string control, int? expected)
    {
        ControlText read = new();
        read.Append(control);
        read.End();

        CommandRunner.ExitOf(process, read.Status).ShouldBe(expected);
    }

    [Fact]
    public void A_command_that_timed_out_has_no_exit_code_whatever_the_shell_said()
    {
        CommandRunner.ExitOf(null, 1).ShouldBeNull();
    }

    private SandboxPolicy Policy() => CommandPolicy.For(Work, [], "/home/u", Path.Combine(_root, "data"), null, null);

    private Task<CommandResult> RunAsync(string command) =>
        _runner.RunAsync(Policy(), command, Work, TimeSpan.FromSeconds(30), live: null, Token);
}
