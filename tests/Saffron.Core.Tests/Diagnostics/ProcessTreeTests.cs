using Saffron.Core.Diagnostics;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Diagnostics;

/// <summary>The turn-end sweep of the CLI's tree (feature 0003, section 7.2; review fixes D: a reused pid is spared).</summary>
public sealed class ProcessTreeTests
{
    private const uint User = 1001;
    private const int Cli = 4000;
    private const ulong CliStarted = 500;

    private readonly FakeProcessInspector _processes = new();

    [Fact]
    public void After_the_cli_exits_what_is_left_in_its_session_is_killed()
    {
        _processes.Add(new ProcessFacts(4001, 1, 4001, Cli, User, CliStarted + 10));
        ProcessTree tree = new(_processes, Cli, User, CliStarted);

        tree.Sweep().ShouldBe(1);

        _processes.IsAlive(4001).ShouldBeFalse();
    }

    /// <summary>Review fixes D (reviewer 7, infosec F5): the CLI's pid now leads another session; neither it nor its group is touched.</summary>
    [Fact]
    public void A_session_whose_leader_pid_was_reused_is_spared()
    {
        _processes.Add(new ProcessFacts(Cli, 1, Cli, Cli, User, CliStarted + 900));
        _processes.Add(new ProcessFacts(4002, Cli, Cli, Cli, User, CliStarted + 901));
        ProcessTree tree = new(_processes, Cli, User, CliStarted);

        tree.Sweep().ShouldBe(0);

        (_processes.IsAlive(Cli), _processes.IsAlive(4002), _processes.Kills.Count).ShouldBe((true, true, 0));
    }

    /// <summary>Feature 0039: a connection's server lives for hours, and is looked at after it may have ended.</summary>
    [Fact]
    public void What_a_reused_pid_started_is_never_taken_for_the_trees()
    {
        ProcessTree tree = new(_processes, Cli, User, CliStarted);
        _processes.Add(new ProcessFacts(Cli, 1, Cli, Cli, User, CliStarted + 900));
        _processes.Add(new ProcessFacts(4003, Cli, 4003, 4003, User, CliStarted + 901));

        tree.Remember();

        (tree.Sweep(), _processes.IsAlive(4003), _processes.Kills.Count).ShouldBe((0, true, 0));
    }

    /// <summary>Review fixes D: a process in the session that started before the CLI is not the CLI's.</summary>
    [Fact]
    public void A_process_in_the_session_older_than_the_cli_is_spared()
    {
        _processes.Add(new ProcessFacts(3999, 1, 3999, Cli, User, CliStarted - 1));
        ProcessTree tree = new(_processes, Cli, User, CliStarted);

        tree.Sweep().ShouldBe(0);

        _processes.IsAlive(3999).ShouldBeTrue();
    }
}
