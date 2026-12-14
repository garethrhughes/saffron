using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// What bwrap's own messages on its control stream are read as (feature 0006, section 3.2). The lines are bwrap 0.9.0's
/// and 0.11.1's, as printed on Ubuntu 24.04 with its default AppArmor restriction and no profile for bwrap (CI run
/// 47000338274; and here with a copy of bwrap that no profile names).
/// </summary>
public sealed class SandboxReasonTests
{
    private readonly LinuxCommandSandbox _sandbox = new(NullLogger<LinuxCommandSandbox>.Instance);

    [Theory]
    [InlineData("saffron: scoped exec: Landlock refused the scope (-2147024809)\n")]
    [InlineData("saffron: scoped exec: bwrap could not be started (2)\n")]
    public void The_scoped_starts_own_refusal_is_read_as_the_scope_unavailable(string control)
    {
        // Infosec R2-2: the wrapper's line (it exits 126 with it) is a sandbox refusal, never an ordinary result.
        _sandbox.ReasonFor(control).ShouldBe(SandboxReasons.ScopeUnavailable);
    }

    [Theory]
    [InlineData("bwrap: setting up uid map: Permission denied\n")]
    [InlineData("bwrap: loopback: Failed RTM_NEWADDR: Operation not permitted\n")]
    [InlineData("bwrap: Creating new namespace failed: Operation not permitted\n")]
    public void A_user_namespace_without_its_privileges_is_user_namespaces_off(string control)
    {
        _sandbox.ReasonFor(control).ShouldBe(SandboxReasons.NamespacesOff);
    }

    [Fact]
    public void An_option_bwrap_does_not_know_is_bwrap_too_old()
    {
        _sandbox.ReasonFor("bwrap: Unknown option --clearenv\n").ShouldBe(SandboxReasons.BwrapTooOld);
    }

    [Fact]
    public void Any_other_message_of_bwrap_is_a_start_failure()
    {
        _sandbox.ReasonFor("bwrap: Can't mount proc on /newroot/proc: Device or resource busy\n").ShouldBe(SandboxReasons.StartFailed);
    }

    [Fact]
    public void A_control_stream_without_a_message_of_bwrap_names_no_reason()
    {
        _sandbox.ReasonFor("saffron-dir /work\n").ShouldBeNull();
    }
}
