using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol.Authentication;

namespace V6;

/// <summary>Stands in for the keychain: one entry per server address.</summary>
internal sealed class Store(Dictionary<string, TokenContainer> entries, Uri server) : ITokenCache
{
    private string Key => server.GetLeftPart(UriPartial.Path);

    public ValueTask<TokenContainer?> GetTokensAsync(CancellationToken cancellationToken) => new(entries.GetValueOrDefault(Key));

    public ValueTask StoreTokensAsync(TokenContainer tokens, CancellationToken cancellationToken)
    {
        entries[Key] = tokens;
        return default;
    }
}

/// <summary>
/// The listener of one sign-in: 127.0.0.1, a port the system picks, open from construction to disposal. It answers only the
/// path it made up, and passes on only an answer with this sign-in's state, so a stray or hostile request does not end it.
/// </summary>
internal sealed class Callback : IDisposable
{
    private const int MostHeader = 16 * 1024;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _path = "/" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    public Callback() => _listener.Start();

    public Uri Address => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{_path}");

    public int Refused { get; private set; }

    public async Task<AuthorizationResult?> WaitAsync(string? state, CancellationToken cancellationToken)
    {
        using CancellationTokenSource done = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        TaskCompletionSource<AuthorizationResult> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task accepting = AcceptAsync(state, answer, done.Token);
        try
        {
            return await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await done.CancelAsync().ConfigureAwait(false);
            await accepting.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task AcceptAsync(string? state, TaskCompletionSource<AuthorizationResult> answer, CancellationToken cancellationToken)
    {
        while (true)
        {
            TcpClient client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            _ = ServeAsync(client, state, answer, cancellationToken); // One that says nothing does not hold up the next.
        }
    }

    private async Task ServeAsync(TcpClient client, string? state, TaskCompletionSource<AuthorizationResult> answer, CancellationToken cancellationToken)
    {
        using TcpClient owned = client;
        try
        {
            byte[] buffer = new byte[MostHeader];
            int length = 0;
            NetworkStream stream = client.GetStream();
            while (length < buffer.Length && !buffer.AsSpan(0, length).EndsWith("\r\n\r\n"u8))
            {
                int read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }

                length += read;
            }

            string[] request = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n")[0].Split(' ');
            Dictionary<string, string> query = request.Length == 3 && request[0] == "GET" && request[1].StartsWith(_path + "?", StringComparison.Ordinal) ? Query(request[1][(_path.Length + 1)..]) : [];
            bool ours = state is null || CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(query.GetValueOrDefault("state", "")), Encoding.UTF8.GetBytes(state));
            bool valid = query.Count > 0 && ours;
            Refused += valid ? 0 : 1;
            byte[] reply = Encoding.ASCII.GetBytes((valid ? "HTTP/1.1 200 OK" : "HTTP/1.1 404 Not Found") + "\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
            await stream.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
            if (valid)
            {
                answer.TrySetResult(new AuthorizationResult { Code = query.GetValueOrDefault("code"), State = query.GetValueOrDefault("state"), Iss = query.GetValueOrDefault("iss") });
            }
        }
        catch (Exception problem) when (problem is IOException or OperationCanceledException or SocketException)
        {
            // The caller went away, or the sign-in ended.
        }
    }

    public static Dictionary<string, string> Query(string text)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (string pair in text.TrimStart('?').Split('&'))
        {
            string[] parts = pair.Split('=', 2);
            values[Uri.UnescapeDataString(parts[0])] = parts.Length == 2 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "";
        }

        return values;
    }

    public void Dispose() => _listener.Dispose();
}
