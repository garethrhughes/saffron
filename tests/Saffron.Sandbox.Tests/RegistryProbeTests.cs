using System.Net;
using System.Net.Sockets;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Core.Diagnostics;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0025, AC-6, AC-7, AC-9 and AC-12, against the real bwrap and the app's own built binary as the forwarder: loopback is
/// up in a run's own network and the forwarder listens there; the command's exit code and environment come through it; the
/// self-test with registry access passes, with no internet; a run's proxy socket is covered like any other host socket at its
/// own path and reached only at <see cref="RegistryForward.SocketInSandbox"/>; a network run has none of it. With the internet,
/// a listed registry is reached through the proxy and a host not on the list is refused, and a restore of a small project
/// succeeds; each skips, with the reason, when the host itself cannot reach the registry (a definite answer, before any sandbox
/// runs).
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
[Collection(nameof(HostSocketMaking))]
public sealed class RegistryProbeTests : IDisposable
{
    private const string Npm = "registry.npmjs.org";

    private static readonly string[] NpmPlaces = ["/usr/bin/npm", "/usr/local/bin/npm"];

    /// <summary>Only turns a connection that never answers into a skip; nothing is timed against the sandbox.</summary>
    private static readonly TimeSpan HostGuard = TimeSpan.FromSeconds(15);

    // Issue #63: the rig as every command is, with /var/tmp hidden. The app's proxy sockets lie in a folder no command is shown; with
    // /var/tmp shown, each of these runs would see the proxies of every other test process, and start again as each one closed.
    private readonly SandboxRig _rig;

    public RegistryProbeTests()
    {
        Assert.SkipWhen(SandboxRig.BuiltAppForwarder.Value is null, "The app head is not built, so there is no forwarder: build Saffron.slnx first.");

        // After the skip: a test class whose constructor skips is never disposed, and its rig would be left in /var/tmp.
        _rig = new SandboxRig();
    }

    public void Dispose() => _rig.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SandboxPolicy WithRegistries(params string[] entries) => _rig.Policy with { Registries = entries.Length == 0 ? [Npm] : entries };

    /// <summary>The self-test with registry access first, as the engine runs it before every command (a proxy is given only after it passes), then the command.</summary>
    private async Task<CommandResult> RunAsync(SandboxPolicy policy, string command, int seconds = 60)
    {
        SandboxCheck check = await _rig.Runner.CheckedAsync(() => (policy, [_rig.Database]), registries: policy.Registries.Count > 0);
        check.Reason.ShouldBeNull(check.ForUserOnly);
        return await _rig.Runner.RunAsync(policy, command, _rig.Work, TimeSpan.FromSeconds(seconds), live: null, Token);
    }

    [Fact]
    public void The_sandbox_has_the_built_apps_forwarder_for_a_run_in_the_rig()
    {
        _rig.Sandbox.RegistryRefusal(WithRegistries()).ShouldBeNull();
    }

    [Fact]
    public async Task Loopback_is_up_and_the_forwarder_listens_on_its_port_in_the_runs_own_network()
    {
        CommandResult result = await RunAsync(WithRegistries(), $"bash -c 'exec 3<>/dev/tcp/127.0.0.1/{RegistrySandbox.Port}' && echo LISTENING");

        (result.SandboxFailure, result.Kept).ShouldBe((null, "LISTENING\n"), result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task The_commands_exit_code_comes_through_the_forwarder()
    {
        CommandResult result = await RunAsync(WithRegistries(), "echo out; exit 7");

        (result.SandboxFailure, result.ExitCode, result.Kept).ShouldBe((null, 7, "out\n"), result.ForUserOnly ?? result.ForModel);
    }

    [Theory]
    [InlineData("kill -KILL $PPID", 137)]
    [InlineData("exec false", 1)]
    public async Task A_command_that_leaves_its_shell_no_last_word_still_fails_through_the_forwarder(string command, int status)
    {
        // Issue #58: the outer shell killed, and the command's shell replaced, with Saffron's forwarder between them and bwrap.
        CommandResult result = await RunAsync(WithRegistries(), command);

        (result.SandboxFailure, result.ExitCode, result.IsError).ShouldBe((null, status, true), result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task A_command_started_by_the_forwarder_has_every_signal_as_a_terminal_gives_it()
    {
        // Issue #34: the forwarder is .NET as well.
        CommandResult result = await RunAsync(WithRegistries(), SandboxProbeTests.TerminalSignals);

        result.Kept.ShouldBe(SandboxProbeTests.SignalsOfATerminal, result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task The_command_has_the_proxy_variables_and_its_own_and_the_forwarder_none_of_its_own()
    {
        CommandResult result = await RunAsync(WithRegistries(), "echo \"$HTTPS_PROXY|$no_proxy|$npm_config_https_proxy|$HOME|${DOTNET_EnableDiagnostics-unset}\"");

        result.Kept.ShouldBe($"{RegistrySandbox.ProxyAddress}|{RegistrySandbox.NoProxy}|{RegistrySandbox.ProxyAddress}|{_rig.Policy.Environment["HOME"]}|unset\n", result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task A_host_not_on_the_list_and_a_private_address_are_refused_through_the_forwarder_without_the_internet()
    {
        string ask(string target) =>
            $"exec 4<>/dev/tcp/127.0.0.1/{RegistrySandbox.Port}; printf 'CONNECT {target}:443 HTTP/1.1\\r\\n\\r\\n' >&4; IFS= read -r -t 10 line <&4; printf '%s\\n' \"${{line%$'\\r'}}\"";

        CommandResult result = await RunAsync(WithRegistries(), $"({ask("saffron-self-test.invalid")}); ({ask("10.0.0.1")})");

        result.Kept.ShouldBe("HTTP/1.1 403 Forbidden\nHTTP/1.1 403 Forbidden\n", result.ForUserOnly ?? result.ForModel);
        (string.Join(",", result.Registry!.Refused), result.Registry.Opened).ShouldBe(("saffron-self-test.invalid,10.0.0.1", 0));
    }

    [Fact]
    public async Task The_self_test_with_registry_access_passes()
    {
        SandboxCheck check = await _rig.Runner.CheckedAsync(() => (WithRegistries(), [_rig.Database]), registries: true);

        (check.Reason, check.Message).ShouldBe((null, null), check.ForUserOnly);
    }

    [Fact]
    public async Task A_run_without_registries_has_no_forwarder_and_no_variable()
    {
        CommandResult result = await RunAsync(_rig.Policy, $"echo \"${{HTTPS_PROXY-none}}\"; bash -c 'exec 3<>/dev/tcp/127.0.0.1/{RegistrySandbox.Port}' 2>/dev/null || echo CLOSED; test -e {RegistryForward.SocketInSandbox} || echo NO-SOCKET");

        (result.Kept, result.Registry).ShouldBe(("none\nCLOSED\nNO-SOCKET\n", null), result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task The_runs_socket_is_covered_at_its_own_path_and_reached_only_in_run()
    {
        // The run's socket folder shown, as it never is in the app: the cover alone keeps the socket out of reach there.
        // Shown alone, as a toolchain folder listed in a home folder at the root is, so no other test process's sockets are.
        string socketFolder = Path.Combine(_rig.Root, "run");
        PrivateFiles.CreateDirectory(socketFolder);
        SandboxPolicy policy = WithRegistries() with { Toolchains = new ToolchainRequest(_rig.Root, _rig.Data, [socketFolder]) };

        CommandResult result = await RunAsync(policy, $"ls {socketFolder} | grep -c '\\.sock$'; for s in {socketFolder}/*.sock; do test -S \"$s\" && echo SOCKET-SEEN; done; test -S {RegistryForward.SocketInSandbox} && echo PROXY");

        result.Kept.ShouldBe("1\nPROXY\n", result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task The_runs_socket_is_gone_when_the_run_ends()
    {
        await RunAsync(WithRegistries(), "true");

        Directory.EnumerateFileSystemEntries(Path.Combine(_rig.Root, "run")).ShouldBeEmpty();
    }

    /// <summary>The newest npm asdf installed (its shims need the home folder's settings, which no command sees); null for none.</summary>
    private static string? AsdfNpm(string home)
    {
        string installs = Path.Combine(home, ".asdf", "installs", "nodejs");
        return Directory.Exists(installs)
            ? Directory.EnumerateDirectories(installs).Select(folder => Path.Combine(folder, "bin", "npm")).Where(File.Exists)
                .OrderByDescending(path => Version.TryParse(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))), out Version? version) ? version : new Version())
                .FirstOrDefault()
            : null;
    }

    // --- with the internet

    /// <summary>The host's own answer: it resolves and connects to the registry itself; else the test skips, saying why.</summary>
    private static async Task HostReachesAsync(string host)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, Token).WaitAsync(HostGuard, Token);
        }
        catch (Exception failure) when (failure is SocketException or TimeoutException)
        {
            Assert.Skip("This machine cannot resolve " + host + " itself (" + failure.GetType().Name + "): no network to test with.");
            throw;
        }

        Assert.SkipWhen(addresses.Length == 0, "This machine has no address for " + host + ": no network to test with.");
        using Socket probe = new(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await probe.ConnectAsync(addresses, 443, Token).AsTask().WaitAsync(HostGuard, Token);
        }
        catch (Exception failure) when (failure is SocketException or TimeoutException)
        {
            Assert.Skip("This machine cannot connect to " + host + " itself (" + failure.GetType().Name + "): no network to test with.");
        }
    }

    [Fact]
    public async Task Curl_reaches_a_listed_registry_and_is_refused_a_host_not_on_the_list()
    {
        Assert.SkipUnless(File.Exists("/usr/bin/curl"), "curl is not installed at /usr/bin/curl.");
        await HostReachesAsync(Npm);

        CommandResult result = await RunAsync(
            WithRegistries(),
            $"curl -sS -o /dev/null -w '%{{http_code}}\\n' --max-time 30 https://{Npm}/ ; curl -sS -o /dev/null --max-time 30 https://example.com/ 2>/dev/null || echo REFUSED");

        result.Kept.ShouldBe("200\nREFUSED\n", result.ForUserOnly ?? result.ForModel);
        (string.Join(",", result.Registry!.Reached), string.Join(",", result.Registry.Refused)).ShouldBe((Npm, "example.com"));
    }

    [Fact]
    public async Task A_restore_of_a_small_project_with_an_empty_package_folder_succeeds()
    {
        string dotnet = Path.Combine(Path.GetDirectoryName(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory().TrimEnd('/'))!, "..", "..", "dotnet");
        dotnet = Path.GetFullPath(dotnet);
        Assert.SkipUnless(File.Exists(dotnet), "No dotnet host beside this runtime.");
        await HostReachesAsync("api.nuget.org");
        string root = Path.GetDirectoryName(dotnet)!;
        File.WriteAllText(Path.Combine(_rig.Work, "tiny.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup>
              <ItemGroup><PackageReference Include="Newtonsoft.Json" Version="13.0.3" /></ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_rig.Work, "nuget.config"), """
            <configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>
            """);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        SandboxPolicy policy = WithRegistries("api.nuget.org", "globalcdn.nuget.org") with
        {
            // A runtime in the home folder is listed as the user would list it; one elsewhere is seen as the rest of / is.
            Toolchains = root.StartsWith(home + "/", StringComparison.Ordinal) ? new ToolchainRequest(home, _rig.Data, [root]) : null,
        };
        policy = policy with { Environment = new Dictionary<string, string>(policy.Environment, StringComparer.Ordinal) { ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1", ["DOTNET_NOLOGO"] = "1" } };

        CommandResult result = await RunAsync(
            policy, $"NUGET_PACKAGES=/tmp/packages DOTNET_CLI_HOME=${{DOTNET_CLI_HOME:-/tmp/cli}} {dotnet} restore tiny.csproj -v q >/dev/null && ls /tmp/packages | grep -x newtonsoft.json", seconds: 300);

        (result.SandboxFailure, result.ExitCode, result.Kept).ShouldBe((null, 0, "newtonsoft.json\n"), result.ForUserOnly ?? result.ForModel);
        result.Registry!.Reached.ShouldContain("api.nuget.org");
    }

    /// <summary>
    /// Infosec round 1, item 12: cargo's sparse index and its downloads need only index.crates.io and static.crates.io, so
    /// crates.io itself (the publishing API) is not on the default list.
    /// </summary>
    [Fact]
    public async Task Cargo_fetch_of_a_tiny_crate_succeeds_without_crates_io_itself()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? cargo = RustupCargo(home);
        Assert.SkipWhen(cargo is null, "cargo is not installed by rustup under ~/.rustup/toolchains.");
        await HostReachesAsync("index.crates.io");
        Directory.CreateDirectory(Path.Combine(_rig.Work, "src"));
        File.WriteAllText(Path.Combine(_rig.Work, "src", "lib.rs"), string.Empty);
        File.WriteAllText(Path.Combine(_rig.Work, "Cargo.toml"), """
            [package]
            name = "tiny"
            version = "0.1.0"
            edition = "2021"

            [dependencies]
            itoa = "=1.0.11"
            """);
        SandboxPolicy policy = WithRegistries("index.crates.io", "static.crates.io") with
        {
            Toolchains = new ToolchainRequest(home, _rig.Data, [Path.Combine(home, ".rustup")]),
        };

        CommandResult result = await RunAsync(
            policy, $"PATH={Path.GetDirectoryName(cargo)}:$PATH CARGO_HOME=/tmp/cargo {cargo} fetch -q >/dev/null 2>&1 && ls /tmp/cargo/registry/cache/*/ | grep -x itoa-1.0.11.crate", seconds: 300);

        (result.ExitCode, result.Kept, result.Registry!.Reached.Contains("crates.io")).ShouldBe((0, "itoa-1.0.11.crate\n", false), result.ForUserOnly ?? result.ForModel);
    }

    /// <summary>The stable toolchain's own cargo (not rustup's proxy, which writes to its home); null for none.</summary>
    private static string? RustupCargo(string home)
    {
        string toolchains = Path.Combine(home, ".rustup", "toolchains");
        return Directory.Exists(toolchains)
            ? Directory.EnumerateDirectories(toolchains, "stable-*").Select(folder => Path.Combine(folder, "bin", "cargo")).FirstOrDefault(File.Exists)
            : null;
    }

    [Fact]
    public async Task Npm_ci_of_a_tiny_package_succeeds()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? npm = NpmPlaces.FirstOrDefault(File.Exists) ?? AsdfNpm(home);
        Assert.SkipWhen(npm is null, "npm is not installed at /usr/bin/npm, /usr/local/bin/npm or under ~/.asdf/installs/nodejs.");
        await HostReachesAsync(Npm);
        File.WriteAllText(Path.Combine(_rig.Work, "package.json"), """{"name":"tiny","version":"1.0.0","dependencies":{"is-number":"7.0.0"}}""");
        File.WriteAllText(Path.Combine(_rig.Work, "package-lock.json"), """
            {"name":"tiny","version":"1.0.0","lockfileVersion":3,"requires":true,"packages":{"":{"name":"tiny","version":"1.0.0","dependencies":{"is-number":"7.0.0"}},
            "node_modules/is-number":{"version":"7.0.0","resolved":"https://registry.npmjs.org/is-number/-/is-number-7.0.0.tgz","integrity":"sha512-41Cifkg6e8TylSpdtTpeLVMqvSBEVzTttHvERD741+pnZ8ANv0004MRL43QKPDlK9cGvNp6NZWZUBlbGXYxxng=="}}}
            """);

        // npm's own folder first on the path, so its node is found; one in the home folder is listed as the user would list it.
        string bin = Path.GetDirectoryName(npm)!;
        SandboxPolicy policy = WithRegistries() with
        {
            Toolchains = bin.StartsWith(home + "/", StringComparison.Ordinal) ? new ToolchainRequest(home, _rig.Data, [Path.Combine(home, ".asdf")]) : null,
        };

        CommandResult result = await RunAsync(
            policy, $"PATH={bin}:$PATH HOME=/tmp npm_config_cache=/tmp/npm npm ci --ignore-scripts --no-audit --no-fund --no-update-notifier >/dev/null 2>&1 && ls node_modules | grep -x is-number", seconds: 300);

        (result.ExitCode, result.Kept).ShouldBe((0, "is-number\n"), result.ForUserOnly ?? result.ForModel);
    }
}
