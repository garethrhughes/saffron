using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Issue #63: when a command is started again, and when never. The sandbox said it stopped at a host socket that had closed: a
/// new start looks anew. A command that says so itself has run, and is never run twice. And a self-test that ran out of time is
/// not a sandbox that cannot work, so its answer is not kept. The stand-in sandbox runs bash.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class SandboxStartsTests : IDisposable
{
    private const string Stopped = "bwrap: Can't create file at /a.sock: Read-only file system\n";
    private const string StartedLine = "\n" + CommandRunner.StartMarker + "\n";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-starts-").FullName;
    private readonly FakeCommandSandbox _sandbox = new();

    public SandboxStartsTests()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The stand-in sandbox runs bash.");
        Directory.CreateDirectory(Work);
    }

    private string Work => Path.Combine(_root, "work");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private CommandRunner Runner(TimeSpan? selfTestLimit = null) => new(_sandbox, NullLogger.Instance)
    {
        SelfTestLimit = selfTestLimit ?? TimeSpan.FromSeconds(20),
        Registries = new RegistryRoutes(Path.Combine(_root, "run"), new SystemRegistryNetwork(), TimeProvider.System),
    };

    private SandboxPolicy Policy(params string[] registries) =>
        new(Work, [], [], new Dictionary<string, string>(StringComparer.Ordinal) { ["PATH"] = CommandPolicy.SearchPath }) { Registries = registries };

    private Task<CommandResult> RunAsync(string command) => Runner().RunAsync(Policy(), command, Work, TimeSpan.FromSeconds(30), live: null, Token);

    /// <summary>Each start's control stream says the sandbox stopped at the next of <paramref name="paths"/>; past the last, the command's own is read.</summary>
    private void StopsAt(params string[] paths)
    {
        Queue<string> left = new(paths);
        _sandbox.Control = stream => left.Count > 0 ? new MemoryStream(System.Text.Encoding.UTF8.GetBytes(left.Dequeue() + "\n")) : stream;
        _sandbox.StoppedAtCover = text => text.StartsWith('/') ? text.Trim() : null;
    }

    [Fact]
    public async Task A_start_that_stopped_at_a_closed_socket_is_made_again()
    {
        StopsAt("/a.sock", "/b.sock");

        CommandResult result = await RunAsync("true");

        (result.ExitCode, _sandbox.Started.Count).ShouldBe((0, 3));
    }

    [Fact]
    public async Task A_socket_named_at_two_starts_together_is_a_sandbox_that_failed_to_start()
    {
        StopsAt("/a.sock", "/a.sock", "/a.sock");
        _sandbox.ControlReason = SandboxReasons.StartFailed;

        CommandResult result = await RunAsync("true");

        (result.SandboxFailure, _sandbox.Started.Count).ShouldBe((SandboxReasons.StartFailed, 2));
    }

    [Theory]
    [InlineData("kill -KILL $PPID; exit 1")]
    [InlineData("kill -KILL $PPID $$")]
    public async Task A_command_that_writes_the_sandboxs_words_and_ends_its_shells_is_run_once_and_has_run(string end)
    {
        // Infosec, issue #58: such a command read as refused, although it ran. Started again, it would run ten times on one approval.
        _sandbox.StoppedAtCover = text => text.Contains(Stopped, StringComparison.Ordinal) ? "/a.sock" : null;
        _sandbox.ControlReason = SandboxReasons.StartFailed;

        CommandResult result = await RunAsync($"echo ran >> ran.txt; printf \"{Stopped.TrimEnd()}\\n\" > /proc/$PPID/fd/3; {end}");

        (File.ReadAllText(Path.Combine(Work, "ran.txt")), _sandbox.Started.Count, result.SandboxFailure, result.ExitCode).ShouldBe(("ran\n", 1, null, 137));
    }

    [Fact]
    public async Task A_start_with_saffrons_first_line_is_never_made_again()
    {
        _sandbox.Control = _ => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(StartedLine + Stopped));
        _sandbox.StoppedAtCover = _ => "/a.sock";

        await RunAsync("true");

        _sandbox.Started.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_start_with_output_is_never_made_again()
    {
        _sandbox.Control = _ => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Stopped));
        _sandbox.StoppedAtCover = _ => "/a.sock";

        await RunAsync("echo out");

        _sandbox.Started.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Sockets_that_close_at_every_start_refuse_the_command_after_a_bounded_number()
    {
        StopsAt([.. Enumerable.Range(0, 100).Select(index => $"/{index}.sock")]);

        CommandResult result = await RunAsync("true");

        (result.SandboxFailure, _sandbox.Started.Count).ShouldBe((SandboxReasons.HostSocketsClosing, CommandRunner.MostStarts));
    }

    // --- the self-test's answer

    [Fact]
    public async Task A_self_test_out_of_time_with_no_probe_failed_is_a_slow_computer_and_is_run_again()
    {
        // The script never ends by itself, so no speed of the machine decides this.
        _sandbox.SelfTestOutput = "saffron-sandbox-ok; exec sleep infinity";
        CommandRunner runner = Runner(selfTestLimit: TimeSpan.Zero);

        string? first = await runner.CheckAsync(Policy(), []);
        _sandbox.SelfTestOutput = null;
        string? second = await runner.CheckAsync(Policy(), []);

        (first, _sandbox.SelfTests).ShouldBe((SandboxReasons.SelfTestTimedOut, 2));
        second.ShouldBe(SandboxReasons.SelfTestTimedOut, "the limit is still nothing, but it was run again");
    }

    [Theory]
    [InlineData(null, "saffron-sandbox-ok\n", true)]
    [InlineData(null, "", true)]
    [InlineData(null, "saffron-sandbox-ok\nFAIL:network\n", false)]
    [InlineData(0, "saffron-sandbox-ok\n", false)]
    [InlineData(1, "", false)]
    public void Only_a_self_test_that_never_ended_and_failed_no_probe_ran_out_of_time(int? exit, string output, bool outOfTime)
    {
        CommandRunner.RanOutOfTime(exit, output).ShouldBe(outOfTime);
    }

    [Fact]
    public async Task A_self_test_refused_for_closing_sockets_is_run_again()
    {
        _sandbox.FailNextSelfTest = SandboxReasons.HostSocketsClosing;
        CommandRunner runner = Runner();

        string? first = await runner.CheckAsync(Policy(), []);

        (first, await runner.CheckAsync(Policy(), [])).ShouldBe((SandboxReasons.HostSocketsClosing, null));
    }

    [Fact]
    public async Task A_registries_self_test_out_of_time_leaves_commands_running_and_is_waited_out_twice_a_session()
    {
        _sandbox.FailRegistrySelfTest = SandboxReasons.SelfTestTimedOut;
        CommandRunner runner = Runner();
        int asked = 0;
        for (int run = 0; run < 4; run++)
        {
            (await runner.CheckedAsync(() => (Policy("pypi.org"), Asked()), registries: true)).Reason.ShouldBeNull();
        }

        // Two of the registries' own, and the ordinary one, once.
        asked.ShouldBe(3);

        string[] Asked()
        {
            asked++;
            return [];
        }
    }
}
