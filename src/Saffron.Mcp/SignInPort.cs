using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// Where the browser comes back to (feature 0043, AC-11 to AC-14): the only port of this computer Saffron ever listens on, on 127.0.0.1 and a port the system picks, for as long as
/// one sign-in waits. It takes one kind of request, answers everything else with an empty 404, and nothing that isn't this sign-in's ends the wait. What is asked is
/// the browser's, or anything's on this computer: never logged, never repeated.
/// </summary>
internal sealed class SignInPort : ISignInPort
{
    public const int MostConnections = 8;
    public const int MostHeadBytes = 8 * 1024;

    /// <summary>How long one connection has to send a whole request.</summary>
    public static readonly TimeSpan Head = TimeSpan.FromSeconds(5);

    private const string Page =
        "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Saffron</title></head><body><p>You can go back to Saffron. It shows whether you are signed in.</p></body></html>";

    private static readonly byte[] Taken = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture,
        $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Page.Length}\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\nX-Frame-Options: DENY\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n{Page}"));

    private static readonly byte[] NotHere = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"u8.ToArray();

    private readonly TimeProvider _time;
    private readonly TcpListener _listener;
    private readonly Lock _gate = new();

    // Those that sent no whole request yet, the oldest first.
    private readonly List<Socket> _open = [];
    private readonly TaskCompletionSource<SignInAnswer> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _closed = new();

    /// <exception cref="SignInException">The system gives no port.</exception>
    public SignInPort(TimeProvider time)
    {
        _time = time;
        _listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        Listening = _listener.Server;
        try
        {
            _listener.Start(MostConnections);
        }
        catch (SocketException)
        {
            _listener.Dispose();
            throw new SignInException(SignInCodes.NoPort);
        }

        Number = ((IPEndPoint)_listener.LocalEndpoint).Port;
    }

    public int Number { get; }

    /// <summary>For a test: the very socket that listens. Once it is closed anybody can have its number, so the number says nothing.</summary>
    internal Socket Listening { get; }

    public async Task<SignInAnswer> AnswerAsync(SignInReturn expected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        try
        {
            LooseEnds.Forget(AcceptAsync(expected));
            return await _answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Dispose();
        _answer.TrySetException(new SignInException(SignInCodes.NoPort));
        LooseEnds.Forget(_answer.Task);

        // Each connection that sent no whole request ends with this too.
        await _closed.CancelAsync().ConfigureAwait(false);
    }

    private async Task AcceptAsync(SignInReturn expected)
    {
        try
        {
            while (!_closed.IsCancellationRequested)
            {
                Socket socket = await _listener.AcceptSocketAsync(_closed.Token).ConfigureAwait(false);
                Socket? oldest = null;
                lock (_gate)
                {
                    if (_open.Count == MostConnections)
                    {
                        oldest = _open[0];
                        _open.RemoveAt(0);
                    }

                    _open.Add(socket);
                }

                oldest?.Dispose();
                LooseEnds.Forget(ServeAsync(socket, expected));
            }
        }
        catch (Exception failure) when (failure is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // Closed; or the system takes the port away, and then no answer can come.
            _answer.TrySetException(new SignInException(SignInCodes.NoPort));
        }
    }

    private async Task ServeAsync(Socket socket, SignInReturn expected)
    {
        using NetworkStream stream = new(socket, ownsSocket: true);
        using CancellationTokenSource limit = new(Head, _time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, _closed.Token);
        string? target;
        try
        {
            target = await TargetAsync(stream, either.Token).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or OperationCanceledException or ObjectDisposedException)
        {
            Settle();
            return;
        }

        if (!Settle())
        {
            return;
        }

        SignInAnswer? answer = target is null ? null : expected.Read(target);

        // The page is one small write, so whoever it is for can't hold up what follows.
        using CancellationTokenSource written = new(Head, _time);
        try
        {
            await stream.WriteAsync(answer is null ? NotHere : Taken, written.Token).ConfigureAwait(false);
            socket.Shutdown(SocketShutdown.Send);
        }
        catch (Exception failure) when (failure is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Nobody reads it. The answer counts all the same.
        }

        if (answer is not null)
        {
            _answer.TrySetResult(answer);
        }

        // It has its whole request, or never will: false when it was dropped for a later one meanwhile.
        bool Settle()
        {
            lock (_gate)
            {
                return _open.Remove(socket);
            }
        }
    }

    /// <summary>What is asked for in a request that is one of a browser's to this port; null for any other.</summary>
    /// <exception cref="IOException">The other side went before it was whole.</exception>
    private async Task<string?> TargetAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] head = new byte[MostHeadBytes];
        int length = 0;
        while (true)
        {
            int end = head.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                return Target(head.AsSpan(0, end));
            }

            if (length == head.Length)
            {
                return null;
            }

            int read = await stream.ReadAsync(head.AsMemory(length), cancellationToken).ConfigureAwait(false);
            length += read > 0 ? read : throw new IOException("It went.");
        }
    }

    private string? Target(ReadOnlySpan<byte> head)
    {
        if (!IsLines(head))
        {
            return null;
        }

        string[] lines = Encoding.ASCII.GetString(head).Split("\r\n");
        string[] hosts = [.. lines.Skip(1).Where(line => line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).Select(line => line["Host:".Length..].Trim())];
        return lines[0].Split(' ') is ["GET", ['/', ..] target, "HTTP/1.1" or "HTTP/1.0"]
            && hosts is [string host] && host == string.Create(CultureInfo.InvariantCulture, $"{SignInRules.ReturnHost}:{Number}")
            ? target : null;
    }

    /// <summary>Visible ASCII, tabs and whole line ends. Anything else is a request someone made by hand.</summary>
    private static bool IsLines(ReadOnlySpan<byte> head)
    {
        for (int at = 0; at < head.Length; at++)
        {
            bool isLineEnd = head[at] == '\r' ? at + 1 < head.Length && head[at + 1] == '\n' : head[at] == '\n' && at > 0 && head[at - 1] == '\r';
            if (!isLineEnd && head[at] is not ((>= (byte)' ' and <= (byte)'~') or (byte)'\t'))
            {
                return false;
            }
        }

        return true;
    }
}
