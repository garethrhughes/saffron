using System.Net.Sockets;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Linux.Bridge;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Bridge;

/// <summary>Feature 0003, section 2.4, check 1: who is at the other end of the hub's socket, from the kernel.</summary>
// Needs the host: a Unix socket, which Saffron's command sandbox refuses. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class SoPeerCredReaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sfc").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task The_peer_of_a_connection_from_this_process_is_this_process_and_user()
    {
        string path = Path.Combine(_folder, "s.sock");
        using Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();
        using Socket client = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await client.ConnectAsync(new UnixDomainSocketEndPoint(path), TestContext.Current.CancellationToken);
        using Socket accepted = await listener.AcceptAsync(TestContext.Current.CancellationToken);

        PeerCredential peer = new SoPeerCredReader().Read(accepted).ShouldNotBeNull();

        peer.Pid.ShouldBe(Environment.ProcessId);
        peer.UserId.ShouldBe(new StatxFileIdentityReader().CurrentUserId);
    }

    [Fact]
    public void A_socket_with_no_peer_reads_as_null()
    {
        using Socket unconnected = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        new SoPeerCredReader().Read(unconnected).ShouldBeNull();
    }

    [Fact]
    public void A_socket_that_is_not_local_reads_as_null()
    {
        using Socket tcp = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        new SoPeerCredReader().Read(tcp).ShouldBeNull();
    }
}
