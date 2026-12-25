using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0043, AC-11 to AC-14: the one port, over a socket as anything on this computer could use it.</summary>
public sealed class SignInPortTests : IAsyncDisposable
{
    private const string Canary = "canary-7f";

    private readonly ManualTimeProvider _time = new();
    private readonly SignInPort _port;
    private readonly List<TcpClient> _clients = [];

    public SignInPortTests() => _port = new SignInPort(_time);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _port.DisposeAsync();
        _clients.ForEach(client => client.Dispose());
    }

    private Task<SignInAnswer> Wait(CancellationToken? cancellationToken = null) => _port.AnswerAsync(new SignInReturn("/path", new SecretText("right"), "https://a.test", namesItself: false), cancellationToken ?? Token);

    private async Task<NetworkStream> ConnectAsync()
    {
        TcpClient client = new();
        _clients.Add(client);
        await client.ConnectAsync(IPAddress.Loopback, _port.Number, Token);
        return client.GetStream();
    }

    /// <summary>By the socket itself: another program can have been given the number since, and would answer.</summary>
    private void ShouldBeClosed() => Should.Throw<ObjectDisposedException>(() => _port.Listening.LocalEndPoint);

    /// <summary>All that is answered until the port closes the connection.</summary>
    private static async Task<string> RestAsync(NetworkStream stream)
    {
        using MemoryStream all = new();
        try
        {
            await stream.CopyToAsync(all, Token);
        }
        catch (IOException)
        {
            // Dropped, which is an end as well.
        }

        return Encoding.Latin1.GetString(all.ToArray());
    }

    private async Task<string> AskAsync(string request)
    {
        NetworkStream stream = await ConnectAsync();
        await stream.WriteAsync(Encoding.Latin1.GetBytes(request), Token);
        return await RestAsync(stream);
    }

    private string Request(string target = "/path?code=c&state=right", string method = "GET", string version = "HTTP/1.1", string? host = null, string more = "") =>
        $"{method} {target} {version}\r\nHost: {host ?? $"127.0.0.1:{_port.Number}"}\r\n{more}\r\n";

    [Fact]
    public async Task The_first_right_answer_ends_the_wait_and_closes_the_port()
    {
        Task<SignInAnswer> waiting = Wait();

        string page = await AskAsync(Request(more: "Cookie: a=b\r\nAccept: */*\r\n"));

        (await waiting).Code?.Reveal().ShouldBe("c");
        page.ShouldStartWith("HTTP/1.1 200 OK\r\n");
        ShouldBeClosed();
    }

    /// <summary>AC-13.</summary>
    [Fact]
    public async Task The_page_is_the_same_whatever_was_answered_with_nothing_of_it_and_no_way_to_do_anything()
    {
        Task<SignInAnswer> waiting = Wait();

        string page = await AskAsync(Request($"/path?error=access_denied&error_description={Canary}&state=right"));

        (await waiting).Problem.ShouldBe(SignInCodes.Denied);
        page.ShouldNotContain(Canary);
        string[] parts = page.Split("\r\n\r\n");
        parts[1].ShouldBe("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Saffron</title></head><body><p>You can go back to Saffron. It shows whether you are signed in.</p></body></html>");
        string[] lines = parts[0].Split("\r\n");
        lines.ShouldContain("Cache-Control: no-store");
        lines.ShouldContain("Referrer-Policy: no-referrer");
        lines.ShouldContain("X-Frame-Options: DENY");
        lines.ShouldContain("Content-Security-Policy: default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'");
    }

    [Fact]
    public async Task Anything_else_gets_an_empty_404_and_the_wait_goes_on()
    {
        Task<SignInAnswer> waiting = Wait();
        string[] others =
        [
            Request(method: "POST"), Request(method: "HEAD"), Request(method: "get"), Request("/"), Request("/favicon.ico"), Request("/path?code=c&state=wrong"), Request("/path?code=c&code=d&state=right"),
            Request($"http://127.0.0.1:{_port.Number}/path?code=c&state=right"), Request(version: "HTTP/2.0"), Request(host: "localhost:" + _port.Number), Request(host: "127.0.0.1"), Request(host: "evil.test"),
            Request(more: $"Host: 127.0.0.1:{_port.Number}\r\n"), "GET /path?code=c&state=right HTTP/1.1\r\n\r\n", Request(more: "X: \0\r\n"), Request(more: "X: a\nY: b\r\n"), Request("/path?code=\u00e9&state=right"), "\r\n\r\n",
        ];

        foreach (string other in others)
        {
            (await AskAsync(other)).ShouldBe("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n", other);
        }

        waiting.IsCompleted.ShouldBeFalse();
        await AskAsync(Request());
        (await waiting).Code.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_head_that_has_no_end_is_not_read_past_its_most()
    {
        Task<SignInAnswer> waiting = Wait();

        (await AskAsync("GET /path?code=c&state=right HTTP/1.1\r\nX: ".PadRight(SignInPort.MostHeadBytes, 'a'))).ShouldStartWith("HTTP/1.1 404");

        waiting.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task A_request_that_comes_in_pieces_is_one()
    {
        Task<SignInAnswer> waiting = Wait();
        NetworkStream stream = await ConnectAsync();
        foreach (byte one in Encoding.ASCII.GetBytes(Request()))
        {
            await stream.WriteAsync(new[] { one }, Token);
        }

        (await RestAsync(stream)).ShouldStartWith("HTTP/1.1 200");
        (await waiting).Code.ShouldNotBeNull();
    }

    /// <summary>One that says nothing is closed after its time, by the clock of the test.</summary>
    [Fact]
    public async Task One_that_sends_nothing_is_closed_after_five_seconds()
    {
        Task<SignInAnswer> waiting = Wait();
        NetworkStream stream = await ConnectAsync();
        await _time.ArmedAtAsync(SignInPort.Head.Ticks, Token);

        _time.Advance(SignInPort.Head);

        (await RestAsync(stream)).ShouldBeEmpty();
        waiting.IsCompleted.ShouldBeFalse();
    }

    /// <summary>AC-12: whoever holds all of them open can't keep the browser out.</summary>
    [Fact]
    public async Task When_all_are_taken_the_oldest_makes_way()
    {
        Task<SignInAnswer> waiting = Wait();
        List<NetworkStream> holding = [];
        for (int each = 0; each < SignInPort.MostConnections; each++)
        {
            holding.Add(await ConnectAsync());
        }

        (await AskAsync(Request("/other"))).ShouldStartWith("HTTP/1.1 404");

        (await RestAsync(holding[0])).ShouldBeEmpty();
        await holding[1].WriteAsync(Encoding.ASCII.GetBytes(Request()), Token);
        (await RestAsync(holding[1])).ShouldStartWith("HTTP/1.1 200");
        (await waiting).Code.ShouldNotBeNull();
    }

    [Fact]
    public async Task Cancel_closes_the_port_and_each_connection()
    {
        using CancellationTokenSource cancel = new();
        Task<SignInAnswer> waiting = Wait(cancel.Token);
        NetworkStream stream = await ConnectAsync();
        await _time.ArmedAtAsync(SignInPort.Head.Ticks, Token);

        await cancel.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => waiting);
        (await RestAsync(stream)).ShouldBeEmpty();
        ShouldBeClosed();
    }

    [Fact]
    public async Task Closing_it_while_it_waits_ends_the_wait()
    {
        Task<SignInAnswer> waiting = Wait();

        await _port.DisposeAsync();

        (await Should.ThrowAsync<SignInException>(() => waiting)).Code.ShouldBe(SignInCodes.NoPort);
    }

    [Fact]
    public void It_listens_on_this_computer_alone_and_shares_its_port_with_nobody()
    {
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(at => at.Port == _port.Number).ShouldBe([new IPEndPoint(IPAddress.Loopback, _port.Number)]);

        using Socket other = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        other.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        Should.Throw<SocketException>(() => other.Bind(new IPEndPoint(IPAddress.Loopback, _port.Number)));
    }
}
