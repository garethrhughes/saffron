using Saffron.Sandbox.Tests;
using Saffron.Testing;
using Xunit;

[assembly: AssemblyFixture(typeof(OneRunAtATime))]

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Issue #63, code review: some of these tests leave a host socket that refuses every command on the computer while it is
/// open (R-077), so another run of them at once, in another worktree say, failed for no fault of its own. Runs of this program
/// wait for each other on <see cref="MachineLock"/>. <see cref="Shared"/> set lets a run go beside another: the child run that
/// <c>Two_commands_with_registry_access_run_at_once_in_two_processes</c> starts, and a load run of the registry probes.
/// </summary>
public sealed class OneRunAtATime : IDisposable
{
    public const string Shared = "SAFFRON_SANDBOX_TESTS_SHARED";

    private readonly MachineLock? _held = OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable(Shared) is null ? new MachineLock("saffron-sandbox-tests") : null;

    public void Dispose() => _held?.Dispose();
}
