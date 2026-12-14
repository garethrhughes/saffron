using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>Feature 0023, AC-13: the probes' rig, inside Saffron's own sandbox, says the test needs [HostOnly].</summary>
public sealed class InSandboxGuardTests
{
    [Fact]
    public void A_probe_rig_inside_the_sandbox_refuses_and_says_the_test_needs_host_only()
    {
        Should.Throw<InvalidOperationException>(() => new SandboxRig(inSandbox: true)).Message.ShouldBe(InSandbox.Message);
    }
}
