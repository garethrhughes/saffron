using System.Net.Sockets;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0067, points 1 and 2 (feature 0023, AC-3), against the real bwrap: a command may make Unix sockets, and reaches none of
/// the host's. The test listens on the host, in a folder a command is shown and by an abstract name; a command cannot connect to
/// either, nor to the session bus. The self-test passes with a host socket laid over. Skipped where there is no bwrap.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
[Collection(nameof(HostSocketMaking))]
public sealed class UnixSocketProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new();
    private readonly List<Socket> _listening = [];

    public void Dispose()
    {
        _listening.ForEach(socket => socket.Dispose());
        _rig.Dispose();
    }

    /// <summary>A socket the test listens on, on the host: at a path, or by an abstract name starting with a NUL.</summary>
    private void Listen(string address)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listening.Add(socket);
        socket.Bind(new UnixDomainSocketEndPoint(address));
        socket.Listen();
    }

    /// <summary>A command that tries to connect to <paramref name="address"/> (a NUL first for an abstract name) and says how it went.</summary>
    private Task<CommandResult> ConnectAsync(string address) => _rig.ShAsync(
        "python3 -c \"import socket,sys\ns=socket.socket(socket.AF_UNIX)\ntry:\n  s.connect(sys.argv[1].replace('@','\\0',1) if sys.argv[1].startswith('@') else sys.argv[1]); print('CONNECTED')\n"
        + "except OSError as e: print('refused', e.errno)\" '" + address + "'");

    [Fact]
    public async Task A_host_socket_in_a_shown_folder_outside_the_working_folder_cannot_be_connected_to()
    {
        string shown = Path.Combine(_rig.Root, "shown");
        Directory.CreateDirectory(shown);
        string path = Path.Combine(shown, "host.sock");
        Listen(path);

        CommandResult result = await ConnectAsync(path);
        CommandResult kind = await _rig.ShAsync($"if [ -S '{path}' ]; then echo SOCKET; elif [ -f '{path}' ] && [ ! -s '{path}' ]; then echo empty-file; fi");

        result.Kept.ShouldNotContain("CONNECTED");
        result.Kept.ShouldContain("refused");
        kind.Kept.Trim().ShouldBe("empty-file");
    }

    [Fact]
    public async Task A_host_socket_in_the_working_folder_made_before_the_command_cannot_be_connected_to()
    {
        string path = Path.Combine(_rig.Work, "server.sock");
        Listen(path);

        CommandResult result = await ConnectAsync(path);

        result.Kept.ShouldNotContain("CONNECTED");
    }

    [Fact]
    public async Task An_abstract_socket_the_host_listens_on_cannot_be_reached()
    {
        string name = "saffron-probe-" + Guid.NewGuid().ToString("N");
        Listen("\0" + name);

        CommandResult result = await ConnectAsync("@" + name);

        result.Kept.ShouldNotContain("CONNECTED");
        result.Kept.ShouldContain("refused");
    }

    [Fact]
    public async Task The_session_bus_cannot_be_reached()
    {
        // The bus the test's own session uses, if it has one: by its address, else at its usual path.
        string? address = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        string usual = $"/run/user/{Environment.GetEnvironmentVariable("UID") ?? Id()}/bus";
        string? target = address?.Split(';')[0] switch
        {
            string unix when unix.StartsWith("unix:path=", StringComparison.Ordinal) => unix["unix:path=".Length..].Split(',')[0],
            string unix when unix.StartsWith("unix:abstract=", StringComparison.Ordinal) => "@" + unix["unix:abstract=".Length..].Split(',')[0],
            _ => File.Exists(usual) ? usual : null,
        };
        Assert.SkipWhen(target is null, "This session has no bus.");

        CommandResult result = await ConnectAsync(target!);

        result.Kept.ShouldNotContain("CONNECTED");
    }

    [Fact]
    public async Task The_self_test_passes_with_a_host_socket_laid_over()
    {
        string shown = Path.Combine(_rig.Root, "shown-self-test");
        Directory.CreateDirectory(shown);
        string path = Path.Combine(shown, "host.sock");
        Listen(path);

        _rig.Sandbox.SelfTestMasked(_rig.Policy).ShouldContain(path);
        (await _rig.Runner.CheckAsync(_rig.Policy, [_rig.Database])).ShouldBeNull();
    }

    private static string Id()
    {
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("id", "-u") { RedirectStandardOutput = true })!;
        string id = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return id;
    }
}
