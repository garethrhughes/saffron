using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Diagnostics;

/// <summary>Feature 0003, section 7.4: at start, what is left in a recorded runtime session is killed, and nothing else.</summary>
public sealed class ProcessSweepTests
{
    private const uint User = 1000;
    private const int Cli = 4000;

    private readonly FakeProcessInspector _processes = new() { BootId = "boot-a" };

    [Fact]
    public void What_is_left_in_a_recorded_session_is_killed()
    {
        _processes.Add(new ProcessFacts(4001, 1, Cli, Cli, User, 510));
        _processes.Add(new ProcessFacts(4002, 1, Cli, Cli, User, 520));

        ProcessSweepResult result = ProcessSweep.Run([Mark(startTicks: 500)], _processes, User);

        result.ShouldBe(new ProcessSweepResult(Rows: 1, Killed: 2));
        _processes.IsAlive(4001).ShouldBeFalse();
        _processes.IsAlive(4002).ShouldBeFalse();
    }

    [Fact]
    public void A_process_older_than_the_recorded_runtime_is_spared()
    {
        _processes.Add(new ProcessFacts(4001, 1, Cli, Cli, User, 400));

        ProcessSweep.Run([Mark(startTicks: 500)], _processes, User).Killed.ShouldBe(0);

        _processes.IsAlive(4001).ShouldBeTrue();
    }

    [Fact]
    public void Another_users_process_in_the_session_is_spared()
    {
        _processes.Add(new ProcessFacts(4001, 1, Cli, Cli, User + 1, 510));

        ProcessSweep.Run([Mark(startTicks: 500)], _processes, User).Killed.ShouldBe(0);

        _processes.IsAlive(4001).ShouldBeTrue();
    }

    [Fact]
    public void Another_session_is_spared()
    {
        _processes.Add(new ProcessFacts(5001, 1, 5000, 5000, User, 510));

        ProcessSweep.Run([Mark(startTicks: 500)], _processes, User).Killed.ShouldBe(0);

        _processes.IsAlive(5001).ShouldBeTrue();
    }

    [Fact]
    public void A_mark_from_another_boot_is_not_read()
    {
        _processes.Add(new ProcessFacts(4001, 1, Cli, Cli, User, 510));

        ProcessSweepResult result = ProcessSweep.Run([Mark(startTicks: 500, bootId: "boot-old")], _processes, User);

        result.ShouldBe(new ProcessSweepResult(Rows: 1, Killed: 0));
        _processes.IsAlive(4001).ShouldBeTrue();
    }

    [Fact]
    public void A_session_whose_leader_is_a_newer_process_with_the_same_pid_is_spared()
    {
        _processes.Add(new ProcessFacts(Cli, 1, Cli, Cli, User, 900));
        _processes.Add(new ProcessFacts(4001, Cli, Cli, Cli, User, 910));

        ProcessSweep.Run([Mark(startTicks: 500)], _processes, User).Killed.ShouldBe(0);

        _processes.IsAlive(Cli).ShouldBeTrue();
        _processes.IsAlive(4001).ShouldBeTrue();
    }

    [Fact]
    public void The_recorded_leader_still_alive_is_killed_with_its_session()
    {
        _processes.Add(new ProcessFacts(Cli, 1, Cli, Cli, User, 500));
        _processes.Add(new ProcessFacts(4001, Cli, Cli, Cli, User, 510));

        ProcessSweep.Run([Mark(startTicks: 500)], _processes, User).Killed.ShouldBe(2);
    }

    [Fact]
    public void Nothing_is_killed_when_the_boot_id_cannot_be_read()
    {
        FakeProcessInspector unknown = new() { BootId = null };
        unknown.Add(new ProcessFacts(4001, 1, Cli, Cli, User, 510));

        ProcessSweep.Run([Mark(startTicks: 500)], unknown, User).Killed.ShouldBe(0);
    }

    private static ProcessMark Mark(ulong startTicks, string bootId = "boot-a") => new(new RunId("run-1"), Cli, Cli, startTicks, bootId);
}
