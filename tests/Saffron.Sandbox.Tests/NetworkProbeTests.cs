using System.Net;
using System.Net.Sockets;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0024, AC-4, AC-5 and AC-7 (ADR 0068, points 1 to 3), against the real bwrap: a network run resolves a name and
/// opens a TCP connection to a public host; an ordinary run can do neither; a network run still cannot connect to a host socket
/// a command can see, which stays covered; the network self-test passes and listens on a path only. The internet tests skip,
/// with the reason, when the host itself cannot resolve or reach the public host (a definite answer, before any sandbox runs).
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
[Collection(nameof(HostSocketMaking))]
public sealed class NetworkProbeTests : IDisposable
{
    /// <summary>A public host that answers on 443, for the connection test.</summary>
    private const string PublicHost = "example.com";

    private const int HttpsPort = 443;

    /// <summary>Only turns a connection that never answers into a skip; nothing is timed against the sandbox.</summary>
    private static readonly TimeSpan HostGuard = TimeSpan.FromSeconds(15);

    private readonly SandboxRig _rig = new(hideSharedFolders: false);
    private readonly List<Socket> _listening = [];

    public void Dispose()
    {
        _listening.ForEach(socket => socket.Dispose());
        _rig.Dispose();
    }

    private SandboxPolicy Network => _rig.Policy with { Network = true };

    private Task<CommandResult> RunAsync(SandboxPolicy policy, string command) =>
        _rig.Runner.RunAsync(policy, command, _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

    /// <summary>The host's own answer: the public host's first IPv4 address, once the host has connected to it; else the test skips, saying why.</summary>
    private static async Task<IPAddress> HostReachesThePublicHostAsync()
    {
        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(PublicHost, AddressFamily.InterNetwork, TestContext.Current.CancellationToken).WaitAsync(HostGuard);
        }
        catch (Exception failure) when (failure is SocketException or TimeoutException)
        {
            Assert.Skip("This machine cannot resolve " + PublicHost + " itself (" + failure.GetType().Name + "): no network to test with.");
            throw;
        }

        Assert.SkipWhen(addresses.Length == 0, "This machine has no IPv4 address for " + PublicHost + ": no network to test with.");
        using Socket probe = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await probe.ConnectAsync(addresses[0], HttpsPort, TestContext.Current.CancellationToken).AsTask().WaitAsync(HostGuard);
        }
        catch (Exception failure) when (failure is SocketException or TimeoutException)
        {
            Assert.Skip("This machine cannot connect to " + PublicHost + " itself (" + failure.GetType().Name + "): no network to test with.");
        }

        return addresses[0];
    }

    [Fact]
    public async Task A_network_run_resolves_a_name_and_connects_to_a_public_host()
    {
        await HostReachesThePublicHostAsync();

        CommandResult result = await RunAsync(Network, $"getent hosts {PublicHost} >/dev/null && echo RESOLVED; bash -c 'exec 3<>/dev/tcp/{PublicHost}/{HttpsPort}' && echo CONNECTED");

        (result.SandboxFailure, result.Kept).ShouldBe((null, "RESOLVED\nCONNECTED\n"), result.ForModel);
    }

    [Fact]
    public async Task An_ordinary_run_can_neither_resolve_the_name_nor_connect_to_its_address()
    {
        IPAddress address = await HostReachesThePublicHostAsync();

        CommandResult result = await RunAsync(
            _rig.Policy,
            $"getent hosts {PublicHost} >/dev/null && echo RESOLVED; bash -c 'exec 3<>/dev/tcp/{address}/{HttpsPort}' 2>/dev/null && echo CONNECTED; echo ran");

        (result.SandboxFailure, result.Kept).ShouldBe((null, "ran\n"), result.ForModel);
    }

    [Fact]
    public async Task A_network_runs_resolver_file_is_the_hosts()
    {
        // AC-5: on a host whose /etc/resolv.conf is a link into /run, the file it names is laid at its path.
        string expected = File.ReadAllText("/etc/resolv.conf");

        CommandResult result = await RunAsync(Network, "cat /etc/resolv.conf");

        result.Kept.ShouldBe(expected);
    }

    [Fact]
    public async Task A_network_run_still_cannot_connect_to_a_covered_host_socket()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_rig.Root, "shown")).FullName;
        string inShown = Path.Combine(folder, "host.sock");
        string inWork = Path.Combine(_rig.Work, "server.sock");
        Listen(inShown);
        Listen(inWork);

        CommandResult result = await RunAsync(
            Network,
            "for p in '" + inShown + "' '" + inWork + "'; do python3 -c \"import socket,sys\ns=socket.socket(socket.AF_UNIX)\ntry:\n  s.connect(sys.argv[1]); print('CONNECTED')\n"
            + "except OSError as e: print('refused', e.errno)\" \"$p\"; done");

        (result.SandboxFailure, result.Kept.Contains("CONNECTED", StringComparison.Ordinal), result.Kept.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length)
            .ShouldBe((null, false, 2), result.Kept);
    }

    [Fact]
    public async Task The_network_self_test_passes()
    {
        (await _rig.Runner.CheckedAsync(() => (_rig.Policy, [_rig.Database]), network: true)).Reason.ShouldBeNull();
    }

    [Fact]
    public void The_network_self_test_listens_on_a_path_only()
    {
        using SelfTestListeners listeners = _rig.Sandbox.ListenForSelfTest(Network);

        listeners.Addresses.ShouldHaveSingleItem().ShouldStartWith(_rig.Work + "/.saffron-self-test-");
    }

    private void Listen(string path)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listening.Add(socket);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen();
    }
}
