using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0028, round 5: a command's exit code. .NET's <c>Process.ExitCode</c> once read 0 for a shell whose own EXIT trap saw
/// status 1 (one in 3,311 commands under load), and a check that passes on a wrong 0 is the false pass loops must never make. The
/// wrapper's trap writes the shell's own status on the control stream; a non-zero from either the shell or the process is the
/// command's exit code, so neither a wrong 0 from the runtime nor a status line a command forged can turn a failure into a pass.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class CommandExitTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-exit-").FullName;
    private readonly FakeCommandSandbox _sandbox = new();
    private readonly CommandRunner _runner;

    public CommandExitTests()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The stand-in sandbox runs bash.");
        Directory.CreateDirectory(Work);
        _runner = new CommandRunner(_sandbox, NullLogger.Instance);
    }

    private string Work => Path.Combine(_root, "work");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_failing_command_fails_when_the_process_is_reported_to_have_exited_0()
    {
        _sandbox.ReportsExitZero = true;

        CommandResult result = await RunAsync("exit 1");

        (result.ExitCode, result.IsError).ShouldBe((1, true));
    }

    [Fact]
    public async Task A_passing_command_passes_when_the_process_is_reported_to_have_exited_0()
    {
        _sandbox.ReportsExitZero = true;

        CommandResult result = await RunAsync("true");

        result.ExitCode.ShouldBe(0);
    }

    [Theory]
    [InlineData("f() { exit 1; }; f", 1)]
    [InlineData("kill -TERM $$", 143)]
    [InlineData("kill -INT $$", 130)]
    public async Task A_command_that_exits_from_inside_its_own_shell_still_says_its_status(string command, int status)
    {
        // Review of round 5: an exit inside the wrapper's group ran the trap with the control stream closed.
        _sandbox.ReportsExitZero = true;

        CommandResult result = await RunAsync(command);

        result.ExitCode.ShouldBe(status);
    }

    [Theory]
    [InlineData("f() { exit 1; }; f")]
    [InlineData("kill -TERM $$")]
    public async Task A_command_that_exits_from_inside_its_own_shell_leaves_its_folder_and_no_error_text(string command)
    {
        CommandResult result = await RunAsync("cd /usr; " + command);

        (result.Directory, result.Kept.Contains("Bad file descriptor", StringComparison.Ordinal)).ShouldBe(("/usr", false));
    }

    [Theory]
    [InlineData(0, "\nSAFFRON-CWD:/w\n", 0)]
    [InlineData(0, "\nSAFFRON-EXIT:1\nSAFFRON-CWD:/w\n", 1)]
    [InlineData(3, "\nSAFFRON-EXIT:0\nSAFFRON-CWD:/w\n", 3)]
    [InlineData(3, "\nSAFFRON-EXIT:5\n", 3)]
    [InlineData(0, "\nSAFFRON-EXIT:0\n", 0)]
    [InlineData(0, "", 0)]
    [InlineData(0, "\nSAFFRON-EXIT:x\n", 0)]
    [InlineData(0, "\nSAFFRON-EXIT:0\nSAFFRON-EXIT:2\n", 2)]
    [InlineData(0, "\nSAFFRON-EXIT:1\nSAFFRON-CWD:/w\nSAFFRON-EXIT:0\n", 1)]
    public void The_exit_code_is_the_process_s_unless_it_is_0_and_the_shell_said_otherwise(int process, string control, int expected)
    {
        CommandRunner.ExitOf(process, control).ShouldBe(expected);
    }

    [Fact]
    public void A_command_that_timed_out_has_no_exit_code_whatever_the_shell_said()
    {
        CommandRunner.ExitOf(null, "\nSAFFRON-EXIT:1\n").ShouldBeNull();
    }

    private Task<CommandResult> RunAsync(string command) =>
        _runner.RunAsync(CommandPolicy.For(Work, [], "/home/u", Path.Combine(_root, "data"), null, null), command, Work, TimeSpan.FromSeconds(30), live: null, Token);
}
