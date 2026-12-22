using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0025, review round 1 (items 1, 4 and 7): the forwarder's guards through the real sandbox, not a stand-in's canned
/// answer. A forwarder a command could write to, or one whose shown files hold or sit inside a folder the sandbox never shows, is
/// not started: the run goes without registries, with no proxy variables, no socket and no listener. A forwarder that fails at
/// run time leaves commands running without registries, never refused. A start that asks for a proxy socket the sandbox will not
/// forward to is refused outright.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
[Collection(nameof(HostSocketMaking))]
public sealed class RegistryForwarderGuardTests : IDisposable
{
    /// <summary>The proxy variables, whether the run's socket is there, and whether anything listens on the forwarder's port.</summary>
    private static readonly string Probe =
        "echo \"P=${HTTPS_PROXY-none}|${npm_config_proxy-none}|${no_proxy-none}\"; test -e " + RegistrySandbox.SocketInSandbox + " && echo SOCKET; " +
        "bash -c 'exec 3<>/dev/tcp/127.0.0.1/" + RegistrySandbox.Port + "' 2>/dev/null && echo LISTENING; true";

    private const string NothingAdded = "P=none|none|none\n";

    private readonly SandboxRig _rig;

    public RegistryForwarderGuardTests()
    {
        Assert.SkipWhen(SandboxRig.BuiltAppForwarder.Value is null, "The app head is not built, so there is no forwarder: build Saffron.slnx first.");

        // After the skip: a test class whose constructor skips is never disposed, and its rig would be left in /var/tmp.
        _rig = new SandboxRig(hideSharedFolders: false);
    }

    public void Dispose() => _rig.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static RegistryForwarder Built => SandboxRig.BuiltAppForwarder.Value!;

    private string RunFolder => Path.Combine(_rig.Root, "guarded");

    private SandboxPolicy Policy => _rig.Policy with { Registries = ["registry.npmjs.org"] };

    private static LinuxCommandSandbox SandboxWith(RegistryForwarder? forwarder) =>
        new(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System with { SharedFolderCandidates = [] }), Landlock.Abi, SandboxRig.BuiltAppWrapper.Value, forwarder);

    private CommandRunner RunnerWith(LinuxCommandSandbox sandbox) =>
        new(sandbox, NullLogger.Instance) { Registries = new RegistryRoutes(RunFolder, new SystemRegistryNetwork(), TimeProvider.System) };

    /// <summary>What the probe saw, and whether a proxy socket was left in the run folder.</summary>
    private async Task<(string? Refusal, string Kept, bool SocketLeft)> ProbeWith(RegistryForwarder forwarder)
    {
        LinuxCommandSandbox sandbox = SandboxWith(forwarder);
        CommandResult result = await RunnerWith(sandbox).RunAsync(Policy, Probe, _rig.Work, TimeSpan.FromSeconds(60), live: null, Token);
        bool left = Directory.Exists(RunFolder) && Directory.EnumerateFileSystemEntries(RunFolder).Any();
        return (sandbox.RegistryRefusal(Policy), result.Kept, left);
    }

    /// <summary>A copy of the built app's files in <paramref name="folder"/>, as a forwarder that loads from there.</summary>
    private static RegistryForwarder CopiedTo(string folder)
    {
        string app = Built.LeadingArguments[0];
        string appFolder = Path.GetDirectoryName(app)!;
        Directory.CreateDirectory(folder);
        foreach (string file in Directory.EnumerateFiles(appFolder, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(folder, Path.GetRelativePath(appFolder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        string Moved(string shown) => shown == appFolder || shown.StartsWith(appFolder + "/", StringComparison.Ordinal) ? folder + shown[appFolder.Length..] : shown;
        return Built with { LeadingArguments = [Path.Combine(folder, Path.GetFileName(app))], Shown = [.. Built.Shown.Select(Moved)] };
    }

    [Fact]
    public async Task A_forwarder_in_the_working_folder_is_not_started_and_the_run_has_no_proxy()
    {
        (string? refusal, string kept, bool left) = await ProbeWith(CopiedTo(Path.Combine(_rig.Work, "app")));

        (refusal, kept, left).ShouldBe((RegistryRefusals.ForwarderWritable, NothingAdded, false));
    }

    [Fact]
    public async Task A_forwarder_whose_shown_folder_holds_a_hidden_folder_is_not_started()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        (string? refusal, string kept, bool left) = await ProbeWith(Built with { Shown = [.. Built.Shown, home] });

        (refusal, kept, left).ShouldBe((RegistryRefusals.ForwarderDenied, NothingAdded, false));
    }

    [Fact]
    public async Task A_forwarder_whose_shown_folder_is_inside_a_hidden_folder_is_not_started()
    {
        string inside = Path.Combine(_rig.Data, "inside");
        Directory.CreateDirectory(inside);

        (string? refusal, string kept, bool left) = await ProbeWith(Built with { Shown = [.. Built.Shown, inside] });

        (refusal, kept, left).ShouldBe((RegistryRefusals.ForwarderDenied, NothingAdded, false));
    }

    [Fact]
    public void A_start_with_a_proxy_socket_and_the_network_is_refused()
    {
        LinuxCommandSandbox sandbox = SandboxWith(Built);

        SandboxStartException refused = Should.Throw<SandboxStartException>(
            () => sandbox.Start(Policy with { Network = true, RegistrySocket = Path.Combine(_rig.Root, "x.sock") }, CommandRunner.Shell, ["-c", "true"]));

        refused.Reason.ShouldBe(SandboxReasons.StartFailed);
    }

    [Fact]
    public void A_start_with_a_proxy_socket_the_sandbox_cannot_forward_to_is_refused()
    {
        LinuxCommandSandbox sandbox = SandboxWith(forwarder: null);

        SandboxStartException refused = Should.Throw<SandboxStartException>(
            () => sandbox.Start(Policy with { RegistrySocket = Path.Combine(_rig.Root, "x.sock") }, CommandRunner.Shell, ["-c", "true"]));

        refused.Reason.ShouldBe(SandboxReasons.StartFailed);
    }

    [Fact]
    public async Task A_forwarder_that_fails_at_run_time_leaves_commands_running_without_registries()
    {
        // Present, not writable, not denied: it passes every guard, then cannot serve.
        LinuxCommandSandbox sandbox = SandboxWith(new RegistryForwarder("/usr/bin/env", ["false"], ["/usr/bin/env"]));
        CommandRunner runner = RunnerWith(sandbox);

        SandboxCheck check = await runner.CheckedAsync(() => (Policy, [_rig.Database]), registries: true);
        CommandResult result = await runner.RunAsync(Policy, "echo \"ran ${HTTPS_PROXY-none}\"", _rig.Work, TimeSpan.FromSeconds(60), live: null, Token);

        (check.Reason, result.SandboxFailure, result.ExitCode, result.Kept).ShouldBe(((string?)null, (string?)null, 0, "ran none\n"), result.ForModel);
    }
}
