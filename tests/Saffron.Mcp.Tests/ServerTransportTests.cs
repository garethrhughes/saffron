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

    /// <summary>The requests that are answered before the server closes its input.</summary>
    private const int Answered = 8;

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
        using ClosedAfter input = new(_toServer.Writer.AsStream(), lines: 3 + Answered);
        ServerTransport transport = new(input, _toClient.Reader.AsStream(), _time, code => ended.TrySetResult(code));
        using StreamReader heard = new(_toServer.Reader.AsStream());
        Task<McpClient> connecting = McpClient.CreateAsync(transport, new McpClientOptions { TimeProvider = _time }, loggerFactory: null, Token);
        await HandshakeAsync(heard, dropsTheNewestQuestion: false);
        await using McpClient client = await connecting.WaitAsync(Patience.Limit, Token);
        for (int index = 0; index < Answered; index++)
        {
            await SayAsync(Request("ping").Replace("ID", "1", StringComparison.Ordinal));
            (await heard.ReadLineAsync(Token).AsTask().WaitAsync(Patience.Limit, Token)).ShouldNotBeNull();
        }

        for (int index = 0; index < ConnectionLimits.RequestsAtOnce; index++)
        {
            await SayAsync(Request("ping").Replace("ID", "1", StringComparison.Ordinal));
            await input.RefusedAsync(times: 2).WaitAsync(Patience.Limit, Token);
        }

        // The first ones made room for one each, and none of the others was answered, so the next is not read; if it is, it is refused as they were.
        Task armed = _time.ArmedAtAsync(_time.GetTimestamp() + ConnectionLimits.Replies.Ticks, Token);
        await SayAsync(Request("ping").Replace("ID", "1", StringComparison.Ordinal));
        (await Task.WhenAny(armed, input.RefusedAsync(times: 1)).WaitAsync(Patience.Limit, Token)).ShouldBe(armed);
        _time.Advance(ConnectionLimits.Replies);

        (await ended.Task.WaitAsync(Patience.Limit, Token)).ShouldBe(ConnectionCodes.TooManyRequests);
    }

    /// <summary>A server that does not read its input holds a write: the end of the server does not wait for it.</summary>
    [Fact]
    public async Task Closing_the_input_does_not_wait_for_a_write_the_server_does_not_read()
    {
        using HeldInput input = new();
        ServerTransport transport = new(input, Stream.Null, _time, _ => { });
        Task held = Task.Run(() => transport.SendMessageAsync(Note("held"), Token), Token);
        await input.Reached.WaitAsync(Patience.Limit, Token);

        bool closed = await Task.Run(transport.CloseInput, Token).WaitAsync(Patience.Limit, Token);
        input.Release();
        await held.WaitAsync(Patience.Limit, Token);

        closed.ShouldBeFalse();
        input.Closed.ShouldBeFalse();
        transport.CloseInput().ShouldBeTrue();
        input.Closed.ShouldBeTrue();
    }

    /// <summary>What is written is Saffron's to say, not the library's: a call or a listing goes once for each time it was asked for, and is refused before it is written.</summary>
    [Theory]
    [InlineData("tools/call")]
    [InlineData("tools/list")]
    [InlineData("tasks/result")]
    [InlineData("no/such/method")]
    public async Task A_request_of_Saffrons_is_written_once_and_only_when_expected(string method)
    {
        using MemoryStream input = new();
        ServerTransport transport = new(input, Stream.Null, _time, _ => { });
        Task SendAsync(RequestId id) => transport.SendMessageAsync(new JsonRpcRequest { Id = id, Method = method }, Token);

        await Should.ThrowAsync<NotExpectedException>(() => SendAsync(new RequestId(1)));
        input.Length.ShouldBe(0);

        using RequestLedger.OneRequest other = transport.Requests.Expect();
        using (RequestLedger.OneRequest once = transport.Requests.Expect())
        {
            await SendAsync(once.Id);
            long written = input.Length;
            await Should.ThrowAsync<NotExpectedException>(() => SendAsync(once.Id));
            await Should.ThrowAsync<NotExpectedException>(() => SendAsync(new RequestId(2)));
            input.Length.ShouldBe(written);
        }

        await SendAsync(other.Id);
        RequestLedger.OneRequest over = transport.Requests.Expect();
        over.Dispose();
        await Should.ThrowAsync<NotExpectedException>(() => SendAsync(over.Id));
        Encoding.UTF8.GetString(input.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(2);
    }

    /// <summary>What the library needs for itself: to connect, to ask whether the server is there, to say something, and to reply.</summary>
    [Fact]
    public async Task The_library_may_send_what_connects_and_what_is_no_request()
    {
        using MemoryStream input = new();
        ServerTransport transport = new(input, Stream.Null, _time, _ => { });
        JsonRpcMessage[] free =
        [
            new JsonRpcRequest { Id = new RequestId(1), Method = "initialize" }, new JsonRpcRequest { Id = new RequestId(2), Method = "server/discover" },
            new JsonRpcRequest { Id = new RequestId(3), Method = "ping" }, Note("notifications/cancelled"),
        ];

        foreach (JsonRpcMessage message in free)
        {
            await transport.SendMessageAsync(message, Token);
        }

        Encoding.UTF8.GetString(input.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(free.Length);
    }

    /// <summary>The library takes messages side by side, so it is given only the first answer to a number.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_the_first_answer_to_a_request_is_passed_on(bool asksFirst)
    {
        await using ServerTransport transport = new(Stream.Null, _toClient.Reader.AsStream(), _time, _ => { });
        using RequestLedger.OneRequest once = transport.Requests.Expect();
        string asks = $$$"""{"jsonrpc":"2.0","id":{{{once.Id}}},"result":{"resultType":"input_required"}}""";
        string real = $$$"""{"jsonrpc":"2.0","id":{{{once.Id}}},"result":{"content":[]}}""";
        await transport.ConnectAsync(Token);
        await transport.SendMessageAsync(new JsonRpcRequest { Id = once.Id, Method = "tools/call" }, Token);
        await SayAsync(asksFirst ? asks : real);
        await SayAsync(asksFirst ? real : asks);
        await SayAsync("""{"jsonrpc":"2.0","method":"notifications/message","params":{}}""");

        JsonRpcMessage first = await transport.MessageReader.ReadAsync(Token).AsTask().WaitAsync(Patience.Limit, Token);
        JsonRpcMessage next = await transport.MessageReader.ReadAsync(Token).AsTask().WaitAsync(Patience.Limit, Token);

        (first is JsonRpcError, once.IsUnfinished).ShouldBe((asksFirst, asksFirst));
        next.ShouldBeOfType<JsonRpcNotification>();
    }

    /// <summary>A key given twice hides nothing: each is looked at.</summary>
    [Fact]
    public async Task A_result_that_says_twice_what_it_is_is_no_answer()
    {
        await using ServerTransport transport = new(Stream.Null, _toClient.Reader.AsStream(), _time, _ => { });
        await transport.ConnectAsync(Token);
        await SayAsync("""{"jsonrpc":"2.0","id":7,"result":{"resultType":"task","content":[],"result\u0054ype":"complete"}}""");

        JsonRpcMessage first = await transport.MessageReader.ReadAsync(Token).AsTask().WaitAsync(Patience.Limit, Token);

        first.ShouldBeOfType<JsonRpcError>().Id.ShouldBe(new RequestId(7));
    }

    [Fact]
    public async Task A_cancel_ends_the_wait_for_a_turn_to_write_and_nothing_of_it_is_written()
    {
        using HeldInput input = new();
        ServerTransport transport = new(input, Stream.Null, _time, _ => { });
        Task held = Task.Run(() => transport.SendMessageAsync(Note("held"), Token), Token);
        await input.Reached.WaitAsync(Patience.Limit, Token);
        using CancellationTokenSource stop = new();
        Task waits = transport.SendMessageAsync(Note("waits"), stop.Token);

        await stop.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => waits.WaitAsync(Patience.Limit, Token));
        input.Release();
        await held.WaitAsync(Patience.Limit, Token);

        // The next has its turn, so the one that was given up holds none.
        await transport.SendMessageAsync(Note("next"), Token).WaitAsync(Patience.Limit, Token);
        input.Lines.Select(line => line.Contains("waits", StringComparison.Ordinal)).ShouldBe([false, false]);
    }

    /// <summary>The library sends from the loop that reads: a write that blocks its thread must not be on that one.</summary>
    [Fact]
    public async Task A_write_that_blocks_its_thread_does_not_block_the_sender()
    {
        using HeldInput input = new();
        ServerTransport transport = new(input, Stream.Null, _time, _ => { });
        Task<Task> sender = Task.Run(() => Task.FromResult(transport.SendMessageAsync(Note("held"), Token)), Token);
        try
        {
            await input.Reached.WaitAsync(Patience.Limit, Token);
            Task sent = await sender.WaitAsync(Patience.Limit, Token);
            sent.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            input.Release();
        }

        await (await sender).WaitAsync(Patience.Limit, Token);
    }

    [Fact]
    public async Task Nothing_is_written_once_the_input_is_closed()
    {
        using HeldInput input = new();
        input.Release();
        ServerTransport transport = new(input, Stream.Null, _time, _ => { });
        transport.CloseInput().ShouldBeTrue();

        await Should.ThrowAsync<IOException>(() => transport.SendMessageAsync(Note("late"), Token).WaitAsync(Patience.Limit, Token));

        input.Lines.ShouldBeEmpty();
    }

    /// <summary>The library would drop its reply to a request the server cancels, and the request would hold its place for good.</summary>
    [Fact]
    public async Task A_cancel_of_the_servers_is_passed_over()
    {
        await using ServerTransport transport = new(Stream.Null, _toClient.Reader.AsStream(), _time, _ => { });
        await transport.ConnectAsync(Token);
        await SayAsync("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1}}""");
        await SayAsync("""{"jsonrpc":"2.0","method":"notifications/message","params":{}}""");

        JsonRpcMessage first = await transport.MessageReader.ReadAsync(Token).AsTask().WaitAsync(Patience.Limit, Token);

        first.ShouldBeOfType<JsonRpcNotification>().Method.ShouldBe("notifications/message");
    }

    private static JsonRpcNotification Note(string method) => new() { Method = method };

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

    /// <summary>An input whose writes hold the thread they are on until they are let go, as a pipe that is full does. It keeps what it is given.</summary>
    private sealed class HeldInput : MemoryStream
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new();
        private readonly List<string> _lines = [];

        public Task Reached => _reached.Task;

        public bool Closed { get; private set; }

        public IReadOnlyList<string> Lines => _lines;

        public void Release() => _released.TrySetResult();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _reached.TrySetResult();
            _released.Task.Wait(CancellationToken.None);
            _lines.Add(Encoding.UTF8.GetString(buffer.Span));
            return ValueTask.CompletedTask;
        }

        protected override void Dispose(bool disposing)
        {
            Closed = true;
            base.Dispose(disposing);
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
