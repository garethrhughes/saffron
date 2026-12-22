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
/// a command can see, which stays covered; the network self-test passes. Round 2 (ADR 0068, point 10): where Landlock scopes
/// abstract sockets, a network run is refused a host's and can use its own, and the self-test proves it. The internet tests skip,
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
    public void Where_abstract_sockets_are_scoped_the_network_self_test_listens_on_a_path_and_an_abstract_socket()
    {
        // ADR 0068, point 10 (infosec M-2): the network self-test proves a host abstract socket is refused.
        SkipUnlessScoping();
        using SelfTestListeners listeners = _rig.Sandbox.ListenForSelfTest(Network);

        (listeners.Addresses.Count, listeners.Addresses[0].StartsWith(_rig.Work + "/.saffron-self-test-", StringComparison.Ordinal), listeners.Addresses[1][0])
            .ShouldBe((2, true, '@'));
    }

    [Fact]
    public void Where_they_are_not_the_network_self_test_listens_on_a_path_only()
    {
        using SandboxRig older = new(hideSharedFolders: false, landlockAbi: Landlock.ScopeAbi - 1);
        using SelfTestListeners listeners = older.Sandbox.ListenForSelfTest(older.Policy with { Network = true });

        listeners.Addresses.ShouldHaveSingleItem().ShouldStartWith(older.Work + "/.saffron-self-test-");
    }

    [Fact]
    public async Task A_network_run_is_refused_a_host_abstract_socket()
    {
        SkipUnlessScoping();
        string name = ListenAbstract();

        CommandResult result = await RunAsync(Network, ConnectAbstract(name));

        (result.SandboxFailure, result.Kept).ShouldBe((null, "refused EPERM\n"), result.ForModel);
    }

    [Theory]
    [InlineData("python3")]
    [InlineData("perl")]
    public async Task The_self_tests_probe_reads_landlocks_refusal_as_out_of_reach(string tool)
    {
        // A scoped connect fails with EPERM, not ECONNREFUSED: the probe counts it as out of reach for an abstract socket only.
        SkipUnlessScoping();
        string name = ListenAbstract();
        string probe = tool == "python3"
            ? "python3 -c " + LinuxCommandSandbox.PythonSocketProbe + " @" + name
            : "perl -e " + LinuxCommandSandbox.PerlSocketProbe + " -- @" + name;

        CommandResult result = await RunAsync(Network, probe + " && echo PROBED");

        (result.SandboxFailure, result.Kept).ShouldBe((null, "PROBED\n"), result.ForModel);
    }

    [Fact]
    public async Task An_abstract_socket_a_network_run_makes_itself_works()
    {
        SkipUnlessScoping();

        CommandResult result = await RunAsync(
            Network,
            "python3 -c \"import socket\nn='\\\\0saffron-own-'+__import__('os').urandom(8).hex()\ns=socket.socket(socket.AF_UNIX); s.bind(n); s.listen()\n"
            + "c=socket.socket(socket.AF_UNIX); c.connect(n); a,_=s.accept(); c.sendall(b'y'); print('own', a.recv(1).decode())\"");

        (result.SandboxFailure, result.Kept).ShouldBe((null, "own y\n"), result.ForModel);
    }

    [Fact]
    public async Task On_a_kernel_without_scoping_a_network_run_still_runs_and_the_sandbox_says_abstract_sockets_are_reachable()
    {
        // R-078: the run goes on without scoping, and the card says so (the engine reads NetworkRunsScopeAbstractSockets).
        using SandboxRig older = new(hideSharedFolders: false, landlockAbi: Landlock.ScopeAbi - 1);
        string name = ListenAbstract();

        CommandResult result = await older.Runner.RunAsync(
            older.Policy with { Network = true }, ConnectAbstract(name), older.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (older.Sandbox.NetworkRunsScopeAbstractSockets, result.SandboxFailure, result.Kept).ShouldBe((false, null, "CONNECTED\n"), result.ForModel);
    }

    [Fact]
    public async Task An_ordinary_run_never_reaches_a_host_abstract_socket()
    {
        string name = ListenAbstract();

        CommandResult result = await RunAsync(_rig.Policy, ConnectAbstract(name));

        (result.SandboxFailure, result.Kept.StartsWith("refused", StringComparison.Ordinal)).ShouldBe((null, true), result.Kept);
    }

    private static void SkipUnlessScoping() =>
        Assert.SkipWhen(
            Landlock.Abi < Landlock.ScopeAbi,
            "This kernel's Landlock ABI is " + Landlock.Abi + "; scoping abstract sockets needs " + Landlock.ScopeAbi + " (Linux 6.12).");

    /// <summary>A command that connects to the abstract socket <paramref name="name"/> and prints CONNECTED, or refused and the error's name.</summary>
    private static string ConnectAbstract(string name) =>
        "python3 -c \"import socket,errno\ns=socket.socket(socket.AF_UNIX)\ntry:\n  s.connect('\\\\0" + name + "'); print('CONNECTED')\n"
        + "except OSError as e: print('refused', errno.errorcode.get(e.errno, e.errno))\"";

    /// <summary>Listens on a fresh abstract socket on the host; its name, without the leading NUL.</summary>
    private string ListenAbstract()
    {
        string name = "saffron-host-" + Guid.NewGuid().ToString("N");
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listening.Add(socket);
        socket.Bind(new UnixDomainSocketEndPoint("\0" + name));
        socket.Listen();
        return name;
    }

    private void Listen(string path)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listening.Add(socket);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen();
    }
}
