using Saffron.Contracts.Shells;
using Saffron.Core.Shells;

namespace Saffron.App.Linux;

/// <summary>
/// Compiled only with SAFFRON_FIDELITY_HOOKS. The shell of the <c>terminal-engine</c> fixture's made-up account: the real program, started as Saffron starts any, but named by the run and not by the
/// account of whoever runs it, and in the run's own home folder, where no settings of theirs are.
/// </summary>
public sealed record FixtureShell(string Program, string Home)
{
    /// <summary>Names the program; bash when it isn't set.</summary>
    public const string ProgramVariable = "SAFFRON_FIXTURE_SHELL";

    public const string Default = "/usr/bin/bash";

    public override string ToString() => nameof(FixtureShell);
}

/// <summary>The real host, but for the account's record.</summary>
public sealed class FixtureShellHost(IShellHost host, FixtureShell shell) : IShellHost
{
    public bool IsSupported => host.IsSupported;

    public ShellAccount? ReadAccount() => new(shell.Home, shell.Program);

    public ShellStartResult Start(ShellStart start) => host.Start(start);

    public bool IsUsed(string folder) => host.IsUsed(folder);
}
