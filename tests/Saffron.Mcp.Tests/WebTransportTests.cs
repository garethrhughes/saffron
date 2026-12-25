using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0042, AC-10 and AC-20, on the transport by itself: what it sends of each kind of message, whatever the library would give it.</summary>
public sealed class WebTransportTests : IAsyncDisposable
{
    private readonly WebScript _script = new();
    private string? _whyNot;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _script.DisposeAsync();

    private WebTransport Transport()
    {
        WebAddress.TryRead(_script.Address(), out WebAddress? address, out _).ShouldBeTrue();
        WebGate gate = new(address!, new WebReach(MayBePrivate: true, MayBeHere: true), new Dictionary<string, SecretText>(), WebPlumbing.OfSystem with { ProxyFor = _ => null }, TimeProvider.System);
        return new WebTransport(gate, hasKey: false, new WebAccess(new NoConnectionTokens(), ConnectionDefinition.OfWeb("a", new ConnectionWeb(address!, []), new Dictionary<string, Contracts.Connections.ConnectionSwitch>(), []), SecretPrompt.Never), TimeProvider.System, _ => { }, _ => Task.FromResult(_whyNot));
    }

    private static JsonRpcMessage Message(string kind) => kind switch
    {
        "reply" => new JsonRpcResponse { Id = new RequestId("p"), Result = new JsonObject() },
        "error" => new JsonRpcError { Id = new RequestId("p"), Error = new JsonRpcErrorDetail { Code = -32601, Message = "no" } },
        "notice" => new JsonRpcNotification { Method = "notifications/cancelled", Params = new JsonObject { ["requestId"] = 1 } },
        _ => Asks(RequestMethods.Ping),
    };

    private static JsonRpcRequest Asks(string method, string? version = null) => new()
    {
        Id = new RequestId(1),
        Method = method,
        Params = version is null ? [] : new JsonObject { ["_meta"] = new JsonObject { ["io.modelcontextprotocol/protocolVersion"] = version } },
    };

    /// <summary>AC-20: each message is looked at by itself, just before it is sent.</summary>
    [Theory]
    [InlineData("reply")]
    [InlineData("error")]
    [InlineData("notice")]
    [InlineData("request")]
    public async Task Nothing_is_sent_to_a_place_that_is_no_longer_accepted(string kind)
    {
        await using WebTransport transport = Transport();
        _whyNot = ConnectionCodes.NotAccepted;

        (await Should.ThrowAsync<WebFailure>(() => transport.SendMessageAsync(Message(kind), Token))).Code.ShouldBe(ConnectionCodes.NotAccepted);

        _script.Server.Connections.ShouldBe(0);
    }

    /// <summary>The protocol of 2026-07-28: over http a client sends no reply, and its core has no notification from a client.</summary>
    [Theory]
    [InlineData("reply")]
    [InlineData("error")]
    [InlineData("notice")]
    public async Task With_the_newest_version_only_requests_are_sent(string kind)
    {
        _script.OnDiscover = WebScript.SpeaksNewest;
        await using WebTransport transport = Transport();
        await transport.SendMessageAsync(Asks(RequestMethods.ServerDiscover, WebScript.Newest), Token);

        await transport.SendMessageAsync(Message(kind), Token);

        _script.Server.Asked.ShouldHaveSingleItem().Asks.ShouldBe(RequestMethods.ServerDiscover);
    }

    /// <summary>A server can answer the newest question and still know only older versions. The older handshake then begins with none settled.</summary>
    [Fact]
    public async Task The_older_handshake_says_no_version_that_was_not_settled_by_it()
    {
        _script.OnDiscover = WebScript.SpeaksNewest;
        await using WebTransport transport = Transport();
        await transport.SendMessageAsync(Asks(RequestMethods.ServerDiscover, WebScript.Newest), Token);
        await transport.MessageReader.ReadAsync(Token);

        await transport.SendMessageAsync(Asks(RequestMethods.Initialize), Token);
        await transport.SendMessageAsync(Message("notice"), Token);

        (_script.Only("initialize").Header("MCP-Protocol-Version"), _script.Only("notifications/cancelled").Header("MCP-Protocol-Version")).ShouldBe((null, "2025-06-18"));
    }

    /// <summary>The server's own word for the version goes back to it in a header.</summary>
    [Theory]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2025-06-18\r\nX-Other: 1", null)]
    [InlineData("é", null)]
    [InlineData("", null)]
    public async Task A_version_is_sent_back_only_when_it_is_harmless(string version, string? sent)
    {
        _script.OnInitialize = asked => asked.ResultAsync(new JsonObject { ["protocolVersion"] = version, ["capabilities"] = new JsonObject() }.ToJsonString());
        await using WebTransport transport = Transport();
        await transport.SendMessageAsync(Asks(RequestMethods.Initialize), Token);

        await transport.SendMessageAsync(Message("notice"), Token);

        WebAsked notice = _script.Only("notifications/cancelled");
        (notice.Header("MCP-Protocol-Version"), notice.Header("X-Other")).ShouldBe((sent, null));
    }
}
