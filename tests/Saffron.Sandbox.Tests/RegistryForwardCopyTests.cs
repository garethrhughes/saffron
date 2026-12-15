using System.Net.Sockets;
using System.Text;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0025, review round 2, item 2: the forwarder's copy of one connection to the run's proxy socket passes one side's end
/// on as a half-close, so a request whose sender ends its side still gets its reply. Unix sockets stand in for both ends; every
/// wait is bounded, so a broken copy fails the test instead of hanging it.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class RegistryForwardCopyTests : IDisposable
{
    private static readonly TimeSpan WaitBound = TimeSpan.FromSeconds(30);

    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-fwdcopy-").FullName;
    private readonly CancellationTokenSource _bound = Bounded();
    private readonly List<Socket> _sockets = [];

    public RegistryForwardCopyTests()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The forwarder runs in the Linux sandbox.");
    }

    private static CancellationTokenSource Bounded()
    {
        CancellationTokenSource bound = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bound.CancelAfter(WaitBound);
        return bound;
    }

    private CancellationToken Token => _bound.Token;

    public void Dispose()
    {
        _sockets.ForEach(socket => socket.Dispose());
        _bound.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private Socket Listening(string name)
    {
        Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _sockets.Add(listener);
        listener.Bind(new UnixDomainSocketEndPoint(Path.Combine(_folder, name)));
        listener.Listen(4);
        return listener;
    }

    private async Task<string> ReadToEndAsync(Socket socket)
    {
        StringBuilder read = new();
        byte[] buffer = new byte[64];
        int got;
        while ((got = await socket.ReceiveAsync(buffer, Token)) > 0)
        {
            read.Append(Encoding.ASCII.GetString(buffer, 0, got));
        }

        return read.ToString();
    }

    [Fact]
    public async Task A_command_that_ends_its_sending_side_still_gets_the_proxys_reply()
    {
        Socket proxyListener = Listening("proxy.sock");
        Socket commandListener = Listening("command.sock");
        Socket command = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _sockets.Add(command);
        await command.ConnectAsync(new UnixDomainSocketEndPoint(Path.Combine(_folder, "command.sock")), Token);
        Socket accepted = await commandListener.AcceptAsync(Token);
        Task forwarding = RegistryForward.ForwardAsync(accepted, new UnixDomainSocketEndPoint(Path.Combine(_folder, "proxy.sock")));
        Socket proxy = await proxyListener.AcceptAsync(Token);
        _sockets.Add(proxy);

        await command.SendAsync("REQ"u8.ToArray(), Token);
        command.Shutdown(SocketShutdown.Send);
        string request = await ReadToEndAsync(proxy);
        await proxy.SendAsync("RESPONSE"u8.ToArray(), Token);
        proxy.Shutdown(SocketShutdown.Send);
        string reply = await ReadToEndAsync(command);
        await forwarding.WaitAsync(Token);

        (request, reply).ShouldBe(("REQ", "RESPONSE"));
    }
}
