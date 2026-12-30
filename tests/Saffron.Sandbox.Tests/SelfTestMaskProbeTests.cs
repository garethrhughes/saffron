using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0059 review, C-4: the self-test checks the masks as well as the hidden paths. Each masked path a command's policy
/// lays over that holds something on the host is passed to the self-test, which fails when one shows anything. The home
/// folder here is one made for the test under the rig's root, never the user's. Skipped where there is no bwrap.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
[Collection(nameof(HostSocketMaking))]
public sealed class SelfTestMaskProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new();

    public SelfTestMaskProbeTests()
    {
        Home = Path.Combine(_rig.Root, "home");
        Directory.CreateDirectory(Path.Combine(Home, ".cargo", "bin"));
        Directory.CreateDirectory(Path.Combine(Home, ".dotnet", "corefx", "cryptography"));
        File.WriteAllText(Path.Combine(Home, ".cargo", "credentials.toml"), "cargocanary\n");
        File.WriteAllText(Path.Combine(Home, ".cargo", ".crates.toml"), "not masked\n");
    }

    private string Home { get; }

    private string In(string relative) => Path.Combine(Home, relative);

    public void Dispose() => _rig.Dispose();

    private SandboxPolicy Listing(params string[] toolchains) =>
        CommandPolicy.For(_rig.Work, [Path.Combine(_rig.Work, ".git")], Home, _rig.Data, Path.Combine(_rig.Work, ".git"), _rig.Work, toolchains);

    [Fact]
    public void The_masked_paths_the_self_test_checks_are_those_under_a_listed_folder_that_hold_something()
    {
        Directory.CreateDirectory(In(".m2"));
        File.WriteAllText(In(".m2/settings.xml"), string.Empty);

        IReadOnlyList<string> masked = _rig.Sandbox.SelfTestMasked(Listing(In(".cargo"), In(".dotnet"), In(".m2")));

        masked.ShouldBe([In(".cargo/credentials.toml"), In(".dotnet/corefx")], ignoreOrder: true);
    }

    [Fact]
    public async Task The_self_test_passes_with_a_listed_folder_whose_masks_hold()
    {
        string? reason = await _rig.Runner.CheckAsync(Listing(In(".cargo"), In(".dotnet")), [_rig.Database]);

        reason.ShouldBeNull();
    }

    [Fact]
    public async Task The_self_test_fails_when_a_masked_path_shows_what_it_holds()
    {
        // A sandbox that names a mask it never lays: the self-test must see the file's content and fail.
        string shown = Path.Combine(_rig.Work, "shown.txt");
        File.WriteAllText(shown, "visible\n");
        CommandRunner runner = new(new NamingAMaskItNeverLays(_rig.Sandbox, shown), NullLogger.Instance);

        string? reason = await runner.CheckAsync(_rig.Policy, [_rig.Database]);

        reason.ShouldBe(SandboxReasons.SelfTestFailed);
    }

    [Fact]
    public async Task The_self_tests_mask_probe_fails_on_a_file_or_folder_that_holds_something_and_passes_on_empty_ones()
    {
        string full = Path.Combine(_rig.Root, "full.txt");
        string empty = Path.Combine(_rig.Root, "empty.txt");
        string folder = Path.Combine(_rig.Root, "folder");
        string emptyFolder = Path.Combine(_rig.Root, "empty-folder");
        File.WriteAllText(full, "x");
        File.WriteAllText(empty, string.Empty);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "x"), "x");
        Directory.CreateDirectory(emptyFolder);

        string failing = await HostBashAsync(_rig.Sandbox.SelfTestScript, CommandRunner.SelfTestMaskedMark, full, folder);
        string passing = await HostBashAsync(_rig.Sandbox.SelfTestScript, CommandRunner.SelfTestMaskedMark, empty, emptyFolder);

        // Outside the sandbox the other probes fail as they should there (the network is reachable): only the masks count.
        (failing.Split("FAIL:masked").Length - 1, passing.Contains("FAIL:masked", StringComparison.Ordinal), passing.Contains("FAIL:hidden", StringComparison.Ordinal))
            .ShouldBe((2, false, false));
    }

    /// <summary>The self-test's script run by the host's bash, outside any sandbox, with <paramref name="arguments"/>.</summary>
    private static async Task<string> HostBashAsync(string script, params string[] arguments)
    {
        ProcessStartInfo info = new("bash") { UseShellExecute = false, RedirectStandardOutput = true };
        foreach (string argument in (string[])["-c", script, "saffron-check", .. arguments])
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info)!;
        string output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return output;
    }

    private sealed class NamingAMaskItNeverLays(ICommandSandbox inner, string path) : ICommandSandbox
    {
        public CommandPlatform Platform => inner.Platform;

        public string SelfTestScript => inner.SelfTestScript;

        public string? Unavailable() => inner.Unavailable();

        public bool NetworkRunsScopeAbstractSockets => inner.NetworkRunsScopeAbstractSockets;

        public ISandboxProcess Start(SandboxPolicy policy, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default) => inner.Start(policy, program, arguments, cancellationToken);

        public string? ReasonFor(string controlText) => inner.ReasonFor(controlText);

        public ToolchainRefusal? CheckToolchain(string folder, ToolchainRequest around) => inner.CheckToolchain(folder, around);

        public IReadOnlyList<string> SelfTestMasked(SandboxPolicy policy) => [path];

        public IReadOnlyList<string> NeverShownAround(string homeDirectory, IReadOnlyList<string> runtimeFolders) => inner.NeverShownAround(homeDirectory, runtimeFolders);

        public IReadOnlyList<string> NotInsideAround(string homeDirectory) => inner.NotInsideAround(homeDirectory);
    }
}
