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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_command_is_over_only_when_what_it_left_has_ended_or_its_time_is_up(bool endsInTime)
    {
        Assert.SkipUnless(File.Exists("/usr/bin/nsenter"), "nsenter is not installed.");
        string pipe = Path.Combine(_rig.Work, "go");
        using (Process made = Process.Start("mkfifo", [pipe]))
        {
            await made.WaitForExitAsync(Stop);
        }

        HeldSandbox? inside = null;
        ConcurrentQueue<string> told = [];
        CapturingLogger<LinuxCommandSandbox> log = new();
        TaskCompletionSource left = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CommandRunner runner = Runner(new LinuxCommandSandbox(log, TestRunner.Sources(HostSocketSources.System))
        {
            LeftoversWait = endsInTime ? SandboxRig.HangGuard : TimeSpan.Zero,
            LeftBehind = () =>
            {
                told.Enqueue("something left");
                left.TrySetResult();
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
            await (await Task.WhenAny(left.Task, running));
            if (endsInTime)
            {
                running.IsCompleted.ShouldBeFalse();
                told.ShouldBe(["something left"]);
                inside.LetGo();
            }

            (await running).ExitCode.ShouldBe(0);
        }

        told.ShouldBe(["something left", "all ended: " + endsInTime, "told, something left: " + !endsInTime]);
        log.Entries.Count(entry => entry.Id.Id == 7009).ShouldBe(endsInTime ? 0 : 1);
        log.Entries.ShouldNotContain(entry => entry.Id.Id == 7008);
    }

    /// <summary>
    /// Stopped before the program is let go. bwrap must not go first: its first process would wait for it for ever, if bwrap had not named it yet; or no
    /// longer be known as bwrap's, and run the program by itself once the pipe that holds it back closes.
    /// </summary>
    [Theory]
    [InlineData("not named yet")]
    [InlineData("named")]
    [InlineData("held")]
    public async Task A_command_stopped_before_its_program_began_leaves_nothing_that_runs(string when)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        using ManualResetEventSlim asked = new();
        ConcurrentQueue<string> told = [];
        CapturingLogger<LinuxCommandSandbox> log = new();
        string tag = "held-" + Guid.NewGuid().ToString("N");
        void StopNow()
        {
            List<ProcessExitHandle> bwrap = ProcessExit.WatchTagged(tag);
            stop.Cancel();
            asked.Wait(SandboxRig.HangGuard, Stop).ShouldBeTrue();
            if (!told.IsEmpty)
            {
                // Killed already: let it be gone, as it can be when Saffron looks.
                Task.WaitAny([.. bwrap.Select(process => process.EndedAsync(SandboxRig.HangGuard))], Stop);
            }

            bwrap.ForEach(process => process.Dispose());
            told.Enqueue("looked");
        }

        CommandRunner runner = Runner(new LinuxCommandSandbox(log, TestRunner.Sources(HostSocketSources.System))
        {
            LookWait = SandboxRig.HangGuard,
            FirstProcessAwaited = when == "not named yet" ? StopNow : null,
            FirstProcessNamed = when == "named" ? StopNow : null,
            FirstProcessHeld = when == "held" ? StopNow : null,
            EndAsked = asked.Set,
            BwrapKilled = () => told.Enqueue("bwrap killed"),
            AllEnded = ended => told.Enqueue("all ended: " + ended),
        });

        try
        {
            await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync(_rig.Policy, $": {tag}; exec sleep infinity", _rig.Work, SandboxRig.HangGuard, live: null, stop.Token));

            told.Distinct().ShouldBe(["looked", "bwrap killed", "all ended: True"]);
            ProcessExit.WatchTagged(tag).ShouldBeEmpty();
            log.Entries.ShouldNotContain(entry => entry.Id.Id == 7010);
        }
        finally
        {
            ProcessExit.KillTagged(tag);
        }
    }

    /// <summary>bwrap is not waited for without end: past the limit it is killed all the same. What it leaves may go on alone then, so the log says so, once.</summary>
    [Fact]
    public async Task A_bwrap_killed_before_Saffron_has_looked_is_a_warning()
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        using ManualResetEventSlim killed = new();
        CapturingLogger<LinuxCommandSandbox> log = new();
        string tag = "held-" + Guid.NewGuid().ToString("N");
        CommandRunner runner = Runner(new LinuxCommandSandbox(log, TestRunner.Sources(HostSocketSources.System))
        {
            LookWait = TimeSpan.Zero,
            FirstProcessNamed = () =>
            {
                stop.Cancel();
                killed.Wait(SandboxRig.HangGuard, Stop).ShouldBeTrue();
            },
            BwrapKilled = killed.Set,
        });

        try
        {
            await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync(_rig.Policy, $": {tag}; exec sleep infinity", _rig.Work, SandboxRig.HangGuard, live: null, stop.Token));

            log.Entries.Count(entry => entry.Id.Id == 7010).ShouldBe(1);
        }
        finally
        {
            ProcessExit.KillTagged(tag);
        }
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

        (await init.EndedAsync(SandboxRig.HangGuard, left: null)).ShouldBe(LeftOver.Nothing);
        init.Dispose();
        RandomAccess.Read(block, new byte[1], 0).ShouldBe(0);
    }

    /// <summary>With nothing to wait for the answer would be there as the call returns.</summary>
    [Fact]
    public async Task The_end_is_waited_for_as_long_as_the_process_is_there()
    {
        using Process first = Process.Start(new ProcessStartInfo("sleep", ["infinity"]) { KillOnParentExit = true })!;
        using SandboxInit init = new();
        RandomAccess.Write(init.Inherited[0], Encoding.UTF8.GetBytes($"{{ \"child-pid\": {first.Id} }}"), 0);
        init.Started(Environment.ProcessId);
        await init.LookedAsync(SandboxRig.HangGuard);

        Task<LeftOver> ended = init.EndedAsync(SandboxRig.HangGuard, left: null);

        ended.IsCompleted.ShouldBeFalse();
        init.Kill();
        (await ended).ShouldBe(LeftOver.Nothing);
    }

    /// <summary>A bwrap that names nothing is not waited for without end.</summary>
    [Fact]
    public async Task The_look_for_a_process_that_is_never_named_has_a_limit()
    {
        using SandboxInit init = new();
        using SafeFileHandle silent = File.OpenHandle($"/proc/self/fd/{init.Inherited[0].DangerousGetHandle()}", FileMode.Open, FileAccess.Write);
        init.Started(Environment.ProcessId);

        await init.LookedAsync(TimeSpan.Zero);

        (await init.EndedAsync(TimeSpan.Zero, left: null)).ShouldBe(LeftOver.NotKnown);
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
