using Saffron.Core.Diagnostics;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Diagnostics;

/// <summary>
/// The fake the process-tree tests stand on (feature 0003, sections 7.2 and 8.3, Y-3): a command's shell calls
/// <c>setsid()</c>, so its tree is in another session and group; the fake must model that faithfully.
/// </summary>
public sealed class FakeProcessInspectorTests
{
    private const uint User = 1000;

    // The runtime (100, its own session), its bridge (101), a command's shell in a new session (200), the sandbox under it (201).
    private readonly FakeProcessInspector _processes = new();

    public FakeProcessInspectorTests()
    {
        _processes.Add(new ProcessFacts(100, 1, 100, 100, User, 10));
        _processes.Add(new ProcessFacts(101, 100, 100, 100, User, 11));
        _processes.Add(new ProcessFacts(200, 100, 200, 200, User, 12));
        _processes.Add(new ProcessFacts(201, 200, 201, 201, User, 13));
    }

    [Fact]
    public void Descendants_are_found_by_parent_whatever_their_session()
    {
        _processes.Descendants(100).Select(process => process.Pid).ShouldBe([101, 200, 201]);
    }

    [Fact]
    public void Killing_the_runtimes_group_leaves_a_command_in_its_own_session()
    {
        _processes.KillGroup(100);

        _processes.IsAlive(101).ShouldBeFalse();
        _processes.IsAlive(200).ShouldBeTrue();
        _processes.InSession(100, User).ShouldBeEmpty();
        _processes.Kills.ShouldBe(["group:100"]);
    }
}
