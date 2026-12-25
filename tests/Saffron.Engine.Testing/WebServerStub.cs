using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Saffron.Engine.Testing;

/// <summary>
/// A web server in the test's own process on 127.0.0.1, written over a socket so that it can misbehave: close in the middle, answer twice, never answer. With a
/// certificate it speaks https. It keeps every request it was sent.
/// </summary>
public sealed class WebServerStub : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _closing = new();
    private readonly ConcurrentDictionary<TcpClient, bool> _open = new();
    private readonly Func<WebAsked, Task> _answer;
    private readonly SslStreamCertificateContext? _certificate;
    private int _connections;

    /// <param name="answer">Done for each request, one after another for those of one connection. One it leaves unanswered ends the connection.</param>
    public WebServerStub(Func<WebAsked, Task> answer, X509Certificate2? certificate = null)
    {
        _answer = answer;

        // Offline: a server too would fetch the issuer it lacks, and a test that counts who asks for it would count this.
        _certificate = certificate is null ? null : SslStreamCertificateContext.Create(certificate, additionalCertificates: null, offline: true);
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public ConcurrentQueue<WebAsked> Asked { get; } = new();

    /// <summary>How many connections were made to it, whatever came of them.</summary>
    public int Connections => Volatile.Read(ref _connections);

    /// <summary>A certificate nobody trusts, for these names.</summary>
    public static X509Certificate2 Certificate(params string[] names) => Certificate(names, purpose: null);

    /// <param name="purpose">The one thing it may be used for, by its number; null for anything.</param>
    public static X509Certificate2 Certificate(string[] names, string? purpose)
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = Request(key, names);
        if (purpose is not null)
        {
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(purpose)], critical: true));
        }

        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    /// <summary>One for <paramref name="name"/> whose issuer the server doesn't send: the certificate says that it can be fetched at <paramref name="issuerAt"/>.</summary>
    public static X509Certificate2 CertificateIssuedElsewhere(string name, string issuerAt)
    {
        using RSA issuerKey = RSA.Create(2048);
        using X509Certificate2 issuer = Request(issuerKey, ["issuer.test"]).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(2));
        using RSA key = RSA.Create(2048);
        CertificateRequest request = Request(key, [name], isIssuer: false);
        request.CertificateExtensions.Add(new X509AuthorityInformationAccessExtension(ocspUris: null, caIssuersUris: [issuerAt]));
        using X509Certificate2 issued = request.Create(issuer, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), [1, 2, 3, 4]);
        return issued.CopyWithPrivateKey(key);
    }

    private static CertificateRequest Request(RSA key, string[] names, bool isIssuer = true)
    {
        CertificateRequest request = new("CN=" + names[0], key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        SubjectAlternativeNameBuilder also = new();
        foreach (string name in names)
        {
            also.AddDnsName(name);
        }

        request.CertificateExtensions.Add(also.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: isIssuer, false, 0, critical: true));
        return request;
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        _listener.Dispose();
        foreach (TcpClient client in _open.Keys)
        {
            client.Dispose();
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_closing.Token);
                _open[client] = true;
                _ = Task.Run(() => ServeAsync(client, Interlocked.Increment(ref _connections)));
            }
        }
        catch (Exception)
        {
            // Closed.
        }
    }

    private async Task ServeAsync(TcpClient client, int number)
    {
        try
        {
            Stream stream = client.GetStream();
            if (_certificate is not null)
            {
                SslStream secure = new(stream);
                await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificateContext = _certificate }, _closing.Token);
                stream = secure;
            }

            while (await WebAsked.ReadAsync(stream, client, number, _closing.Token) is WebAsked asked)
            {
                Asked.Enqueue(asked);
                await _answer(asked);
                if (!asked.IsAnswered)
                {
                    break;
                }
            }
        }
        catch (Exception)
        {
            // The client went, or the test ended.
        }
        finally
        {
            _open.TryRemove(client, out _);
            client.Dispose();
        }
    }
}

/// <summary>One request as it came, and the way to answer it.</summary>
public sealed class WebAsked
{
    private readonly Stream _stream;
    private readonly TcpClient _client;

    private WebAsked(Stream stream, TcpClient client, int connection, string head, string body)
    {
        _stream = stream;
        _client = client;
        Connection = connection;
        string[] lines = head.Split("\r\n");
        string[] first = lines[0].Split(' ');
        (Method, Target) = (first[0], first[1]);
        Head = head;
        Headers = [.. lines.Skip(1).Select(line => (line[..line.IndexOf(':', StringComparison.Ordinal)], line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim()))];
        Body = body;
        Message = body.Length == 0 || Header("Content-Type")?.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) == true ? null : JsonElement.Parse(body);
    }

    /// <summary>Which connection it came on, from 1.</summary>
    public int Connection { get; }

    public string Method { get; }

    public string Target { get; }

    /// <summary>The request's line and headers.</summary>
    public string Head { get; }

    public IReadOnlyList<(string Name, string Value)> Headers { get; }

    public string Body { get; }

    public JsonElement? Message { get; }

    /// <summary>What a form that was sent has, each value decoded, in its order.</summary>
    public IReadOnlyList<(string Name, string Value)> Form =>
        [.. Body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split('=', 2)).Select(pair => (WebUtility.UrlDecode(pair[0]), WebUtility.UrlDecode(pair[1])))];

    /// <summary>The method of the protocol; null for an answer and for a request with no body.</summary>
    public string? Asks => Message is JsonElement message && message.TryGetProperty("method", out JsonElement method) ? method.GetString() : null;

    /// <summary>The request's number as JSON; null when it has none.</summary>
    public string? Id => Message is JsonElement message && message.TryGetProperty("id", out JsonElement id) ? id.GetRawText() : null;

    public bool IsAnswered { get; private set; }

    public string? Header(string name) => Headers.FirstOrDefault(each => string.Equals(each.Name, name, StringComparison.OrdinalIgnoreCase)).Value;

    public Task JsonAsync(string body, int status = 200, params (string Name, string Value)[] headers) => AnswerAsync(status, "application/json", body, headers);

    /// <summary>The result of the request, as JSON.</summary>
    public Task ResultAsync(string result, params (string Name, string Value)[] headers) => JsonAsync($$"""{"jsonrpc":"2.0","id":{{Id}},"result":{{result}}}""", 200, headers);

    public Task AnswerAsync(int status, string? type = null, string body = "", params (string Name, string Value)[] headers)
    {
        IsAnswered = true;
        byte[] content = Encoding.UTF8.GetBytes(body);
        string length = content.Length.ToString(CultureInfo.InvariantCulture);
        return WriteAsync([.. Encoding.ASCII.GetBytes(HeadOf(status, type, [("Content-Length", length), .. headers])), .. content]);
    }

    /// <summary>Begins an answer of events, which <see cref="EndAsync"/> ends.</summary>
    public Task BeginEventsAsync(params (string Name, string Value)[] headers) => WriteAsync(Encoding.ASCII.GetBytes(HeadOf(200, "text/event-stream", [("Transfer-Encoding", "chunked"), .. headers])));

    /// <summary>One event's text as it is on the wire, its line ends included, or any part of one.</summary>
    public Task SendAsync(string events) => WriteAsync(Chunk(Encoding.UTF8.GetBytes(events)));

    public Task EventAsync(string message) => SendAsync($"event: message\ndata: {message}\n\n");

    public Task EndAsync()
    {
        IsAnswered = true;
        return WriteAsync("0\r\n\r\n"u8.ToArray());
    }

    /// <summary>Completes once the client has closed the connection. It sends nothing more on it before the answer, so there is nothing else to read.</summary>
    public async Task ClosedAsync()
    {
        try
        {
            while (await _stream.ReadAsync(new byte[1]) > 0)
            {
            }
        }
        catch (IOException)
        {
            // Closed too.
        }
    }

    /// <summary>Closes the connection as it is.</summary>
    public void Cut() => _client.Dispose();

    internal static async Task<WebAsked?> ReadAsync(Stream stream, TcpClient client, int connection, CancellationToken cancellationToken)
    {
        List<byte> read = [];
        byte[] one = new byte[1];
        while (read is not [.., (byte)'\r', (byte)'\n', (byte)'\r', (byte)'\n'])
        {
            if (await stream.ReadAsync(one, cancellationToken) == 0)
            {
                return null;
            }

            read.Add(one[0]);
        }

        string head = Encoding.Latin1.GetString([.. read])[..^4];
        string? length = head.Split("\r\n").FirstOrDefault(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))?.Split(':')[1];
        byte[] body = new byte[length is null ? 0 : int.Parse(length, CultureInfo.InvariantCulture)];
        await stream.ReadExactlyAsync(body, cancellationToken);
        return new WebAsked(stream, client, connection, head, Encoding.UTF8.GetString(body));
    }

    private static string HeadOf(int status, string? type, IEnumerable<(string Name, string Value)> headers) =>
        string.Create(CultureInfo.InvariantCulture, $"HTTP/1.1 {status} S\r\n{(type is null ? string.Empty : $"Content-Type: {type}\r\n")}{string.Concat(headers.Select(each => $"{each.Name}: {each.Value}\r\n"))}\r\n");

    private static byte[] Chunk(byte[] content) => [.. Encoding.ASCII.GetBytes(content.Length.ToString("x", CultureInfo.InvariantCulture)), (byte)'\r', (byte)'\n', .. content, (byte)'\r', (byte)'\n'];

    private async Task WriteAsync(byte[] bytes)
    {
        await _stream.WriteAsync(bytes);
        await _stream.FlushAsync();
    }
}
