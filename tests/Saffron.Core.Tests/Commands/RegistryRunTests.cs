using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0025, AC-2, AC-7 to AC-10 and AC-12: what the command runner adds to a run with registry access, against the stand-in
/// sandbox (what the real one binds and starts is tested in <c>Saffron.Sandbox.Tests</c>). Each run gets its own proxy socket,
/// removed when the run ends; the proxy variables point at the forwarder; nothing is added when access is off, the list is empty,
/// the run has the network or the sandbox cannot forward; the agent is told only the command's output.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class RegistryRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-regrun-").FullName;
    private readonly FakeCommandSandbox _sandbox = new();
    private readonly CommandRunner _runner;

    public RegistryRunTests()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The proxy's socket is a Linux one (ADR 0068, point 5).");
        Directory.CreateDirectory(Work);
        _runner = new CommandRunner(_sandbox, NullLogger.Instance)
        {
            Registries = new RegistryRoutes(Path.Combine(_root, "run"), new NoNetwork(), TimeProvider.System),
        };
    }

    private string Work => Path.Combine(_root, "work");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private SandboxPolicy Policy(params string[] registries) =>
        CommandPolicy.For(Work, [], "/home/u", Path.Combine(_root, "data"), null, null) with { Registries = registries };

    /// <summary>The self-test with registry access first, as the engine runs it before every command, then the command.</summary>
    private async Task<CommandResult> RunAsync(SandboxPolicy policy, string command = "echo ran")
    {
        await _runner.CheckedAsync(() => (policy, []), registries: true);
        return await _runner.RunAsync(policy, command, Work, TimeSpan.FromSeconds(30), live: null, Token);
    }

    private SandboxPolicy Started => _sandbox.Started[^1];

    [Fact]
    public void The_proxy_variables_point_every_tool_at_the_forwarder()
    {
        SandboxPolicy policy = RegistrySandbox.WithProxy(Policy("pypi.org"), "/run/user/1/saffron/registry-x.sock");

        (policy.RegistrySocket, policy.Environment.Where(pair => pair.Key.Contains("proxy", StringComparison.OrdinalIgnoreCase)).OrderBy(pair => pair.Key, StringComparer.Ordinal))
            .ShouldBe(("/run/user/1/saffron/registry-x.sock", (IEnumerable<KeyValuePair<string, string>>)
            [
                new("HTTPS_PROXY", "http://127.0.0.1:39119"), new("HTTP_PROXY", "http://127.0.0.1:39119"), new("NO_PROXY", "localhost,127.0.0.1,::1"),
                new("http_proxy", "http://127.0.0.1:39119"), new("https_proxy", "http://127.0.0.1:39119"), new("no_proxy", "localhost,127.0.0.1,::1"),
                new("npm_config_https_proxy", "http://127.0.0.1:39119"), new("npm_config_proxy", "http://127.0.0.1:39119"),
            ]), new TupleComparer());
    }

    [Fact]
    public void The_proxy_variables_replace_any_the_policy_had()
    {
        SandboxPolicy policy = Policy("pypi.org") with { Environment = new Dictionary<string, string> { ["https_proxy"] = "http://elsewhere:1" } };

        RegistrySandbox.WithProxy(policy, "/s").Environment["https_proxy"].ShouldBe("http://127.0.0.1:39119");
    }

    [Fact]
    public async Task A_run_with_registry_access_gets_a_socket_of_its_own_in_saffrons_run_folder()
    {
        await RunAsync(Policy("pypi.org"));
        string first = Started.RegistrySocket!;
        await RunAsync(Policy("pypi.org"));

        (Path.GetDirectoryName(first), string.Equals(first, Started.RegistrySocket, StringComparison.Ordinal), Started.Environment["HTTPS_PROXY"]).ShouldBe((Path.Combine(_root, "run"), false, RegistrySandbox.ProxyAddress));
    }

    [Fact]
    public async Task The_socket_is_there_mode_0600_while_the_command_runs_and_gone_after()
    {
        UnixFileMode? whileRunning = null;
        _sandbox.OnStart = policy => whileRunning = policy.RegistrySocket is string socket ? File.GetUnixFileMode(socket) : null;

        await RunAsync(Policy("pypi.org"));

        (whileRunning, File.Exists(Started.RegistrySocket!)).ShouldBe((UnixFileMode.UserRead | UnixFileMode.UserWrite, false));
    }

    [Fact]
    public async Task The_run_folder_is_only_saffrons()
    {
        await RunAsync(Policy("pypi.org"));

        File.GetUnixFileMode(Path.Combine(_root, "run")).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>Feature 0046, AC-6a: with the user's registries off, a command the checker let through still has its sites, and the policy keeps them apart from the list.</summary>
    [Fact]
    public async Task A_run_with_named_hosts_alone_gets_a_proxy()
    {
        await RunAsync(CommandPolicy.ReachingNamedHosts(Policy(), ["docs.example.com"], NamedHostsAllowedBy.User, new SecretFiles(new FakeGitTool(), null)));

        (Started.RegistrySocket is not null, Started.Registries.Count, Started.Network).ShouldBe((true, 0, false));
    }

    /// <summary>Feature 0056, AC-20a: the caller's limit reaches the run's own proxy; without one there is none.</summary>
    [Theory]
    [InlineData(3L, "docs.example.com=0!")]
    [InlineData(null, "docs.example.com=5")]
    public async Task The_policys_limit_on_what_a_named_site_gets_is_its_proxys(long? most, string sent)
    {
        using Socket upstream = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        string place = Path.Combine(_root, "up.sock");
        upstream.Bind(new UnixDomainSocketEndPoint(place));
        upstream.Listen(8);
        CommandRunner runner = new(_sandbox, NullLogger.Instance) { Registries = new RegistryRoutes(Path.Combine(_root, "run"), new OneUpstream(place), TimeProvider.System) };
        SandboxPolicy policy = Policy() with
        {
            NamedHosts = ["docs.example.com"],
            AllowedBy = most is null ? NamedHostsAllowedBy.User : NamedHostsAllowedBy.ApprovingAgent,
            MostSentToNamedSite = most,
            SecretFiles = most is null ? null : new SecretFiles(new FakeGitTool(), null),
        };
        await runner.CheckedAsync(() => (policy, []), registries: true);
        _sandbox.OnStart = started => Ask(started.RegistrySocket!, "CONNECT docs.example.com:443 HTTP/1.1\r\n\r\nEARLY", toItsEnd: true);

        CommandResult result = await runner.RunAsync(policy, "echo ran", Work, TimeSpan.FromSeconds(30), live: null, Token);

        string.Join(' ', result.Registry!.Named.Select(site => $"{site.Site}={site.Bytes}{(site.Capped ? "!" : "")}")).ShouldBe(sent);
    }

    [Fact]
    public async Task With_registry_access_off_nothing_is_added()
    {
        SandboxPolicy policy = Policy();

        await RunAsync(policy);

        (Started.RegistrySocket, Started.Environment.Count).ShouldBe((null, policy.Environment.Count));
    }

    [Fact]
    public async Task A_network_run_gets_no_proxy()
    {
        SandboxPolicy policy = Policy("pypi.org") with { Network = true };

        await RunAsync(policy);

        (Started.RegistrySocket, Started.Environment.ContainsKey("HTTPS_PROXY")).ShouldBe((null, false));
    }

    [Fact]
    public async Task When_the_sandbox_cannot_forward_the_run_goes_on_as_without_access()
    {
        _sandbox.RegistryRefusalAnswer = RegistryRefusals.ForwarderWritable;

        CommandResult result = await RunAsync(Policy("pypi.org"));

        (result.ExitCode, Started.RegistrySocket, Started.Environment.ContainsKey("HTTPS_PROXY"), result.Registry).ShouldBe((0, null, false, null));
    }

    [Fact]
    public async Task Without_a_run_folder_the_run_goes_on_as_without_access()
    {
        CommandRunner runner = new(_sandbox, NullLogger.Instance);

        await runner.RunAsync(Policy("pypi.org"), "true", Work, TimeSpan.FromSeconds(30), live: null, Token);

        Started.RegistrySocket.ShouldBeNull();
    }

    [Fact]
    public async Task The_hosts_reached_and_refused_are_kept_for_the_row_and_the_agent_is_told_only_the_output()
    {
        _sandbox.OnStart = policy => Ask(policy.RegistrySocket!, "CONNECT example.com:443 HTTP/1.1\r\n\r\n");

        CommandResult result = await RunAsync(Policy("pypi.org"), "echo built");

        (string.Join(",", result.Registry!.Refused), result.ForModel).ShouldBe(("example.com", "built"));
    }

    [Fact]
    public async Task A_cancelled_run_closes_its_proxy()
    {
        using CancellationTokenSource cancel = new();
        await _runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);
        _sandbox.OnStart = _ => cancel.Cancel();

        await Should.ThrowAsync<OperationCanceledException>(() => _runner.RunAsync(Policy("pypi.org"), "sleep 30", Work, TimeSpan.FromSeconds(30), live: null, cancel.Token));

        File.Exists(Started.RegistrySocket!).ShouldBeFalse();
    }

    [Fact]
    public async Task The_self_test_with_registry_access_is_its_own_and_says_so_first()
    {
        await _runner.CheckedAsync(() => (Policy(), []));
        await _runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);
        await _runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);

        (_sandbox.SelfTests, _sandbox.SelfTestHiddenPaths[0], Started.RegistrySocket is not null).ShouldBe((2, CommandRunner.SelfTestRegistryMark, true));
    }

    [Fact]
    public async Task A_pass_without_registry_access_does_not_stand_in_for_one_with_it()
    {
        await _runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);
        _sandbox.SelfTestOutput = "FAIL:registry-host";

        (await _runner.CheckedAsync(() => (Policy(), []))).Reason.ShouldBe(SandboxReasons.SelfTestFailed);
    }

    /// <summary>Sends <paramref name="head"/> to the proxy's socket and reads its reply's status line, as a command's tool would.</summary>
    /// <param name="toItsEnd">Says that it sends no more and reads until the proxy has closed, so all that was sent has been counted.</param>
    private static void Ask(string socket, string head, bool toItsEnd = false)
    {
        using Socket client = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        client.Connect(new UnixDomainSocketEndPoint(socket));
        client.Send(Encoding.ASCII.GetBytes(head));
        byte[] reply = new byte[64];
        _ = client.Receive(reply);
        if (toItsEnd)
        {
            try
            {
                client.Shutdown(SocketShutdown.Send);
                while (client.Receive(reply) > 0)
                {
                }
            }
            catch (SocketException)
            {
                // Closed by the proxy, with something of this side's unread.
            }
        }
    }

    // --- review round 1: the log line's code, and a forwarder that fails its self-test

    [Fact]
    public async Task A_run_without_registry_access_logs_the_code_only()
    {
        RecordingLogger logger = new();
        _sandbox.RegistryRefusalAnswer = RegistryRefusals.ForwarderMissing;
        CommandRunner runner = Logging(logger);

        await runner.RunAsync(Policy("secret-host.example"), "echo ran", Work, TimeSpan.FromSeconds(30), live: null, Token);

        logger.Entries.Where(entry => entry.Id == 1131).Select(entry => (entry.Text, entry.Values)).ShouldBe(
            [("A command ran without registry access: forwarder_missing", "Reason=forwarder_missing;{OriginalFormat}=A command ran without registry access: {Reason}")]);
    }

    [Fact]
    public async Task A_failed_registries_self_test_leaves_the_ordinary_self_test_as_the_gate()
    {
        _sandbox.SelfTestOutputWithRegistry = "broken";

        SandboxCheck check = await _runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);

        (check.Reason, _sandbox.SelfTests).ShouldBe((null, 2));
    }

    [Fact]
    public async Task After_a_failed_registries_self_test_a_command_runs_without_a_proxy_and_says_why_in_the_log()
    {
        RecordingLogger logger = new();
        _sandbox.SelfTestOutputWithRegistry = "broken";
        CommandRunner runner = Logging(logger);
        await runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);
        int before = logger.Entries.Count;

        CommandResult result = await runner.RunAsync(Policy("pypi.org"), "echo ran", Work, TimeSpan.FromSeconds(30), live: null, Token);

        (result.ExitCode, Started.RegistrySocket, Started.Environment.Any(pair => pair.Key == "HTTPS_PROXY"), logger.Entries.Skip(before).Count(entry => entry.Text == "A command ran without registry access: forwarder_failed"))
            .ShouldBe((0, (string?)null, false, 1));
    }

    [Fact]
    public void Stale_proxy_sockets_are_swept_and_nothing_else_is()
    {
        string folder = Path.Combine(_root, "run");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "registry-0011223344556677.sock"), string.Empty);
        File.WriteAllText(Path.Combine(folder, "bridge.sock"), string.Empty);
        File.WriteAllText(Path.Combine(folder, "registry-notes.txt"), string.Empty);

        new RegistryRoutes(folder, new NoNetwork(), TimeProvider.System).SweepStale();

        Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ShouldBe(["bridge.sock", "registry-notes.txt"]);
    }

    // --- review round 2: the fallback through its real routes, and a run the registries self-test has not proven

    [Fact]
    public async Task A_registries_self_test_whose_forwarder_failed_to_start_leaves_commands_running_without_a_proxy()
    {
        _sandbox.SelfTestOutputWithRegistry = "saffron: forward: could not listen";
        _sandbox.ControlReason = SandboxReasons.StartFailed;

        SandboxCheck check = await _runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);
        CommandResult result = await _runner.RunAsync(Policy("pypi.org"), "echo ran", Work, TimeSpan.FromSeconds(30), live: null, Token);

        (check.Reason, result.ExitCode, Started.RegistrySocket).ShouldBe(((string?)null, 0, (string?)null));
    }

    [Fact]
    public async Task A_registries_self_test_refused_for_a_host_socket_refuses_commands()
    {
        _sandbox.FailRegistrySelfTest = SandboxReasons.HostSocketUnsafe;

        SandboxCheck check = await _runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);

        check.Reason.ShouldBe(SandboxReasons.HostSocketUnsafe);
    }

    [Fact]
    public async Task A_run_whose_registries_self_test_has_not_passed_gets_no_proxy()
    {
        await _runner.CheckedAsync(() => (Policy(), []));

        await _runner.RunAsync(Policy("pypi.org"), "echo ran", Work, TimeSpan.FromSeconds(30), live: null, Token);

        (Started.RegistrySocket, Started.Environment.ContainsKey("HTTPS_PROXY")).ShouldBe(((string?)null, false));
    }

    [Fact]
    public async Task A_proxy_that_let_a_refused_request_through_is_logged_as_the_proxys_failure()
    {
        RecordingLogger logger = new();
        _sandbox.SelfTestOutputWithRegistry = "saffron-sandbox-ok " + RegistrySandbox.SelfTestRefusalFailed;
        CommandRunner runner = Logging(logger);

        await runner.CheckedAsync(() => (Policy("pypi.org"), []), registries: true);

        logger.Entries.Where(entry => entry.Id == 1131).Select(entry => entry.Text).ShouldBe(["A command ran without registry access: proxy_failed"]);
    }

    private CommandRunner Logging(RecordingLogger logger) => new(_sandbox, logger)
    {
        Registries = new RegistryRoutes(Path.Combine(_root, "run"), new NoNetwork(), TimeProvider.System),
    };

    private sealed class NoNetwork : IRegistryNetwork
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<IPAddress>>([]);

        public IReadOnlyList<IPNetwork> OwnNetworks() => [];

        public Task<Socket> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken) => throw new SocketException((int)SocketError.NetworkUnreachable);
    }

    /// <summary>Every name is a public address, and every connection a socket at <paramref name="place"/> whose far end reads nothing and has ended.</summary>
    private sealed class OneUpstream(string place) : IRegistryNetwork
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<IPAddress>>([IPAddress.Parse("104.16.0.1")]);

        public IReadOnlyList<IPNetwork> OwnNetworks() => [];

        public async Task<Socket> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
        {
            Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(place), cancellationToken);
            socket.Shutdown(SocketShutdown.Receive);
            return socket;
        }
    }

    private sealed class TupleComparer : IEqualityComparer<(string?, IEnumerable<KeyValuePair<string, string>>)>
    {
        public bool Equals((string?, IEnumerable<KeyValuePair<string, string>>) x, (string?, IEnumerable<KeyValuePair<string, string>>) y) =>
            x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2);

        public int GetHashCode((string?, IEnumerable<KeyValuePair<string, string>>) obj) => 0;
    }
}
