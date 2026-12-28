using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Support;

/// <summary>Feature 0046: the stand-in must not call a request read when its body wasn't.</summary>
public sealed class StandInProxyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_body_it_cannot_read_fails_the_test_that_used_it()
    {
        using TempFolder folder = new();
        string trusted = Path.Combine(folder.Path, "authority.pem");
        StandInProxy proxy = new(trusted, _ => string.Empty);
        using TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, new Uri(proxy.Address).Port, Token);
        NetworkStream raw = client.GetStream();
        await raw.WriteAsync("CONNECT stand-in.example:443 HTTP/1.1\r\n\r\n"u8.ToArray(), Token);
        byte[] opened = new byte["HTTP/1.1 200 OK\r\n\r\n".Length];
        await raw.ReadExactlyAsync(opened, Token);

        using X509Certificate2 authority = X509CertificateLoader.LoadCertificateFromFile(trusted);
        X509ChainPolicy trust = new() { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        trust.CustomTrustStore.Add(authority);
        await using SslStream secure = new(raw);
        await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "stand-in.example", CertificateChainPolicy = trust }, Token);
        await secure.WriteAsync(Encoding.ASCII.GetBytes("POST /v1/messages HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n"), Token);
        (await secure.ReadAsync(new byte[1], Token)).ShouldBe(0, "it is closed without an answer");

        await Should.ThrowAsync<NotSupportedException>(async () => await proxy.DisposeAsync());
    }
}
