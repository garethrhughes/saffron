using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32.SafeHandles;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Issue #91, against the real bwrap: a command is over only when everything it started has ended. bwrap ends with its program, and
/// what that left in the background a little later. Here a process entered from outside holds the sandbox's end back until told.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class LeftBehindProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_command_is_over_only_when_what_it_left_has_ended()
    {
        Assert.SkipUnless(File.Exists("/usr/bin/nsenter"), "nsenter is not installed.");
        string pipe = Path.Combine(_rig.Work, "go");
        using (Process made = Process.Start("mkfifo", [pipe]))
        {
            await made.WaitForExitAsync(Stop);
        }

        HeldSandbox? inside = null;
        ConcurrentQueue<string> told = [];
        CommandRunner runner = Runner(new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System))
        {
            LeftBehind = () =>
            {
                told.Enqueue("something left");
                inside!.LetGo();
            },
            AllEnded = ended => told.Enqueue("all ended: " + ended),
        });
        SandboxPolicy policy = _rig.Policy with { Repositories = new Memory(() => told.Enqueue("told, something left: " + inside!.IsThere)) };
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string tag = "held-" + Guid.NewGuid().ToString("N");

        Task<CommandResult> running = runner.RunAsync(policy, $": {tag}; echo started; read -r _ < go; echo over", _rig.Work, SandboxRig.HangGuard, _ => started.TrySetResult(), Stop);
        await (await Task.WhenAny(started.Task, running));
        using (inside = await HeldSandbox.EnterAsync(tag, Stop))
        {
            await File.WriteAllTextAsync(pipe, "go\n", Stop);
            (await running).ExitCode.ShouldBe(0);
        }

        told.ShouldBe(["something left", "all ended: True", "told, something left: False"]);
    }

    /// <summary>bwrap ends while its program is still held back: nothing has asked to die with it yet, and what it made would go on by itself.</summary>
    [Fact]
    public async Task A_command_stopped_before_its_program_began_leaves_nothing_that_runs()
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        ConcurrentQueue<bool> ended = [];
        string tag = "held-" + Guid.NewGuid().ToString("N");
        CommandRunner runner = Runner(new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System))
        {
            FirstProcessHeld = () =>
            {
                List<ProcessExitHandle> bwrap = ProcessExit.WatchTagged(tag);
                stop.Cancel();
                Task.WaitAny([.. bwrap.Select(process => process.EndedAsync(SandboxRig.HangGuard))], Stop);
                bwrap.ForEach(process => process.Dispose());
            },
            AllEnded = ended.Enqueue,
        });

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync(_rig.Policy, $": {tag}; exec sleep infinity", _rig.Work, SandboxRig.HangGuard, live: null, stop.Token));

        ended.ShouldBe([true]);
    }

    [Theory]
    [InlineData("{\n    \"child-pid\": 4711,\n    \"cgroup-namespace\": 4026534464\n}\n", 4711)]
    [InlineData("{ \"child-pid\": 4711 }", 4711)]
    [InlineData("", null)]
    [InlineData("{\n    \"child-pid\": 47", null)]
    [InlineData("{ \"child-pid\": 1 }", null)]
    [InlineData("{ \"child-pid\": 99999999999 }", null)]
    [InlineData("{ \"child-pid\": -1 }", null)]
    public void The_first_process_is_the_one_bwrap_names_and_only_when_it_wrote_it_whole(string info, int? pid) => SandboxInit.ProcessIn(info).ShouldBe(pid);

    [Fact]
    public async Task One_told_to_end_before_its_process_is_held_ends_it_and_never_lets_the_program_go()
    {
        using Process first = Process.Start(new ProcessStartInfo("sleep", ["infinity"]) { KillOnParentExit = true })!;
        using SandboxInit init = new();
        using SafeFileHandle block = File.OpenHandle($"/proc/self/fd/{init.Inherited[1].DangerousGetHandle()}");
        RandomAccess.Write(init.Inherited[0], Encoding.UTF8.GetBytes($"{{ \"child-pid\": {first.Id} }}"), 0);

        init.Kill();
        init.Started(Environment.ProcessId);

        (await init.EndedAsync(SandboxRig.HangGuard, left: null)).ShouldBeTrue();
        init.Dispose();
        RandomAccess.Read(block, new byte[1], 0).ShouldBe(0);
    }

    [Fact]
    public void A_process_is_held_only_as_a_child_of_the_bwrap_that_named_it()
    {
        // bwrap can fail once it has named its child, and the number be another process's when Saffron looks.
        using Process other = Process.Start(new ProcessStartInfo("sleep", ["infinity"]) { KillOnParentExit = true })!;
        try
        {
            using SafeFileHandle? held = SandboxInit.ChildOf(Environment.ProcessId, other.Id);
            using SafeFileHandle? notHeld = SandboxInit.ChildOf(other.Id, other.Id);

            (held is null, notHeld is null).ShouldBe((false, true));
        }
        finally
        {
            other.Kill();
        }
    }

    private static CommandRunner Runner(LinuxCommandSandbox sandbox) => new(sandbox, NullLogger.Instance);

    private sealed class Memory(Action ended) : ThreadRepositories
    {
        public override void Ended(bool byItself) => ended();
    }
}
