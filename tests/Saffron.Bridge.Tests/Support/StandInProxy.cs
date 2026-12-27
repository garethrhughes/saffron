using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Saffron.Bridge.Tests.Support;

/// <summary>A request as it came: its method and address, its headers one to a line, and its body.</summary>
internal sealed record StandInRequest(string Address, string Headers, string Body)
{
    /// <summary>A header's line, a credential's value left out.</summary>
    public static string WithoutCredential(string header)
    {
        string name = header.Split(':')[0];
        return name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("x-api-key", StringComparison.OrdinalIgnoreCase) ? name + ": (a credential)" : header;
    }
}

/// <summary>
/// A proxy on the loopback address that connects to nothing: it plays every host itself, with certificates of an authority made for the test, keeps
/// what was asked, answers a request for a message as the model does and every other with 404. So a program's requests to its own fixed addresses can be read, and none leaves the machine.
/// </summary>
internal sealed class StandInProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentBag<Task> _connections = [];
    private readonly RSA _key = RSA.Create(2048);
    private readonly X509Certificate2 _authority;
    private readonly Task _serving;

    private readonly Func<string, string> _model;

    /// <param name="authorityFile">Where the authority's certificate is written, for the program to trust.</param>
    /// <param name="model">The event stream for the body of a request for a message.</param>
    public StandInProxy(string authorityFile, Func<string, string> model)
    {
        _model = model;
        CertificateRequest request = new("CN=Saffron test authority", _key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, 0, critical: true));
        _authority = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllText(authorityFile, _authority.ExportCertificatePem());
        _listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
        _serving = ServeAsync();
    }

    public string Address { get; }

    /// <summary>Each request that came through, its address with the host.</summary>
    public ConcurrentQueue<StandInRequest> All { get; } = [];

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _serving;
        await Task.WhenAll(_connections);
        _stop.Dispose();
        _authority.Dispose();
        _key.Dispose();
    }

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                _connections.Add(AnswerAsync(await _listener.AcceptTcpClientAsync(_stop.Token)));
            }
        }
        catch (Exception closed) when (closed is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }
    }

    private async Task AnswerAsync(TcpClient client)
    {
        using TcpClient own = client;
        try
        {
            NetworkStream raw = own.GetStream();
            string connect = await HeadAsync(raw);
            string host = connect.Split(' ') is ["CONNECT", string target, ..] ? target.Split(':')[0] : string.Empty;
            if (host.Length == 0)
            {
                All.Enqueue(new StandInRequest(connect.Split("\r\n")[0], string.Empty, string.Empty));
                return;
            }

            await raw.WriteAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray(), _stop.Token);
            using X509Certificate2 certificate = CertificateOf(host);
            await using SslStream secure = new(raw);
            await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, _stop.Token);
            string[] lines = (await HeadAsync(secure)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            string[] first = lines[0].Split(' ');
            if (lines.Any(line => line.StartsWith("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)))
            {
                // Not caught below, so the test that disposes of this fails: a body that isn't read here could hold anything.
                throw new NotSupportedException("A request came with a Transfer-Encoding, whose body this stand-in can't read.");
            }

            int length = lines.Select(line => line.Split(':', 2)).Where(header => header[0].Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                .Select(header => int.Parse(header[1], System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
            byte[] body = new byte[length];
            await secure.ReadExactlyAsync(body, _stop.Token);
            All.Enqueue(new StandInRequest($"{first[0]} https://{host}{first[1]}", string.Join('\n', lines.Skip(1).Select(StandInRequest.WithoutCredential)), Encoding.UTF8.GetString(body)));
            byte[] answer = first[1].Split('?')[0] == "/v1/messages" ? Encoding.UTF8.GetBytes(_model(Encoding.UTF8.GetString(body))) : [];
            string status = answer.Length > 0 ? "200 OK\r\nContent-Type: text/event-stream" : "404 Not Found";
            await secure.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: {answer.Length}\r\nConnection: close\r\n\r\n"), _stop.Token);
            await secure.WriteAsync(answer, _stop.Token);
        }
        catch (Exception gone) when (gone is IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
        {
            // The program went away, or didn't take the certificate: nothing was asked.
        }
    }

    private async Task<string> HeadAsync(Stream stream)
    {
        StringBuilder head = new();
        byte[] one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(one, _stop.Token);
            head.Append((char)one[0]);
        }

        return head.ToString();
    }

    private X509Certificate2 CertificateOf(string host)
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new("CN=" + host, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        SubjectAlternativeNameBuilder names = new();
        names.AddDnsName(host);
        request.CertificateExtensions.Add(names.Build());
        using X509Certificate2 signed = request.Create(_authority, _authority.NotBefore, _authority.NotAfter, RandomNumberGenerator.GetBytes(8));
        using X509Certificate2 whole = signed.CopyWithPrivateKey(key);
        return X509CertificateLoader.LoadPkcs12(whole.Export(X509ContentType.Pkcs12), password: null);
    }
}
