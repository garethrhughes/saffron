using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>
/// What <see cref="ServerTransport"/> relies on in the client library, held against the package itself so that a new version is looked at
/// again: it connects a transport once, also when the server knows only the older handshake, and each request of a server's has one reply.
/// </summary>
public sealed class ServerTransportTests
{
    private readonly Pipe _toServer = new();
    private readonly Pipe _toClient = new();
    private readonly ManualTimeProvider _time = new();
    private int _connected;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_library_connects_once_and_replies_once_to_each_request(bool dropsTheNewestQuestion)
    {
        string[] requests =
        [
            Request("ping"), Request("ping", "7"), Request("roots/list"), Request("roots/list", "[1]"), Request("sampling/createMessage"),
            Request("sampling/createMessage", """{"messages":4}"""), Request("elicitation/create"), Request("no/such/method"), Request("initialize"),
            Request("server/discover"), Request("subscriptions/listen"), Request("tools/list"), Request(string.Empty), Request("notifications/cancelled"),
        ];
        string ended = string.Empty;
        ServerTransport transport = new(_toServer.Writer.AsStream(), _toClient.Reader.AsStream(), _time, code => ended = code);
        using StreamReader heard = new(_toServer.Reader.AsStream());
        Task<McpClient> connecting = McpClient.CreateAsync(
            new Counted(transport, () => _connected++), new McpClientOptions { TimeProvider = _time }, loggerFactory: null, Token);
        await HandshakeAsync(heard, dropsTheNewestQuestion);
        McpClient client = await connecting.WaitAsync(Patience.Limit, Token);

        TaskCompletionSource all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Dictionary<string, int>> replies = RepliesAsync(heard, 5 * requests.Length, all);
        for (int index = 0; index < 5 * requests.Length; index++)
        {
            await SayAsync(requests[index % requests.Length].Replace("ID", index.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }

        // Then the library is ended, which waits for what it was doing: a second reply to any of them is in the pipe by then.
        await all.Task.WaitAsync(Patience.Limit, Token);
        await client.DisposeAsync();
        await _toServer.Writer.CompleteAsync();

        Dictionary<string, int> counted = await replies.WaitAsync(Patience.Limit, Token);
        counted.Count.ShouldBe(5 * requests.Length);
        counted.Values.ShouldAllBe(count => count == 1);
        (_connected, ended).ShouldBe((1, string.Empty));
    }

    /// <summary>The library tries a second reply when the first can't be written: only a reply that was written makes room for a request.</summary>
    [Fact]
    public async Task A_server_that_closed_its_input_and_asks_on_is_ended()
    {
        TaskCompletionSource<string> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ClosedAfter input = new(_toServer.Writer.AsStream(), lines: 3);
        ServerTransport transport = new(input, _toClient.Reader.AsStream(), _time, code => ended.TrySetResult(code));
        using StreamReader heard = new(_toServer.Reader.AsStream());
        Task<McpClient> connecting = McpClient.CreateAsync(transport, new McpClientOptions { TimeProvider = _time }, loggerFactory: null, Token);
        await HandshakeAsync(heard, dropsTheNewestQuestion: false);
        await using McpClient client = await connecting.WaitAsync(Patience.Limit, Token);
        for (int index = 0; index < ConnectionLimits.RequestsAtOnce; index++)
        {
            await SayAsync(Request("ping").Replace("ID", "1", StringComparison.Ordinal));
            await input.RefusedAsync(times: 2).WaitAsync(Patience.Limit, Token);
        }

        // None of those was answered, so the next is not read; if it is, it is refused as they were.
        Task armed = _time.ArmedAtAsync(_time.GetTimestamp() + ConnectionLimits.Replies.Ticks, Token);
        await SayAsync(Request("ping").Replace("ID", "1", StringComparison.Ordinal));
        (await Task.WhenAny(armed, input.RefusedAsync(times: 1)).WaitAsync(Patience.Limit, Token)).ShouldBe(armed);
        _time.Advance(ConnectionLimits.Replies);

        (await ended.Task.WaitAsync(Patience.Limit, Token)).ShouldBe(ConnectionCodes.TooManyRequests);
    }

    private static string Request(string method, string? parameters = null) =>
        $$"""{"jsonrpc":"2.0","id":ID,"method":{{JsonSerializer.Serialize(method)}}{{(parameters is null ? string.Empty : ",\"params\":" + parameters)}}}""";

    private async Task HandshakeAsync(StreamReader heard, bool dropsTheNewestQuestion)
    {
        (string method, string id) = await HearAsync(heard);
        method.ShouldBe("server/discover");
        if (dropsTheNewestQuestion)
        {
            _time.Advance(TimeSpan.FromSeconds(5));
        }
        else
        {
            await SayAsync($$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32601,"message":"no"}}""");
        }

        while (method != "initialize")
        {
            (method, id) = await HearAsync(heard);
        }

        await SayAsync($$$$"""{"jsonrpc":"2.0","id":{{{{id}}}},"result":{"protocolVersion":"2025-06-18","capabilities":{},"serverInfo":{"name":"ours","version":"1"}}}""");
        (await HearAsync(heard)).Method.ShouldBe("notifications/initialized");
    }

    private static async Task<(string Method, string Id)> HearAsync(StreamReader heard)
    {
        using JsonDocument line = JsonDocument.Parse((await heard.ReadLineAsync(Token).AsTask().WaitAsync(Patience.Limit, Token)).ShouldNotBeNull());
        return (line.RootElement.GetProperty("method").GetString()!, line.RootElement.TryGetProperty("id", out JsonElement id) ? id.GetRawText() : string.Empty);
    }

    private static async Task<Dictionary<string, int>> RepliesAsync(StreamReader heard, int expected, TaskCompletionSource all)
    {
        Dictionary<string, int> replies = [];
        while (await heard.ReadLineAsync(Token) is string line)
        {
            using JsonDocument reply = JsonDocument.Parse(line);
            string id = reply.RootElement.GetProperty("id").GetRawText();
            replies[id] = replies.GetValueOrDefault(id) + 1;
            if (replies.Count == expected)
            {
                all.TrySetResult();
            }
        }

        return replies;
    }

    private async Task SayAsync(string line) => await _toClient.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), Token);

    private sealed class Counted(IClientTransport inner, Action connected) : IClientTransport
    {
        public string Name => inner.Name;

        public Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default)
        {
            connected();
            return inner.ConnectAsync(cancellationToken);
        }
    }

    /// <summary>A pipe whose reader goes after some lines, as a server's that closes its input.</summary>
    private sealed class ClosedAfter(Stream inner, int lines) : MemoryStream
    {
        private readonly SemaphoreSlim _refused = new(0);
        private int _written;

        public async Task RefusedAsync(int times)
        {
            for (int index = 0; index < times; index++)
            {
                await _refused.WaitAsync(Token);
            }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (++_written > lines)
            {
                _refused.Release();
                throw new IOException("Broken pipe");
            }

            await inner.WriteAsync(buffer, cancellationToken);
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    }
}
