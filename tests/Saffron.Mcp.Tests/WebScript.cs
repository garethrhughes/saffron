using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;

namespace Saffron.Mcp.Tests;

/// <summary>A web server that connects as most do and lists one tool, <c>send</c>; each part can be done in another way.</summary>
internal sealed class WebScript : IAsyncDisposable
{
    public const string Session = "session-4c1f";
    public const string Newest = "2026-07-28";

    public const string Tools = """{"tools":[{"name":"send","description":"Sends","inputSchema":{"type":"object","properties":{"text":{"type":"string","x-mcp-header":"Text"}}}}]}""";
    public const string Done = """{"content":[{"type":"text","text":"done"}]}""";

    public WebScript(X509Certificate2? certificate = null) => Server = new WebServerStub(AnswerAsync, certificate);

    public WebServerStub Server { get; }

    public string Address(string scheme = "http", string host = "127.0.0.1") => string.Create(CultureInfo.InvariantCulture, $"{scheme}://{host}:{Server.Port}/mcp?a=%2F");

    /// <summary>Null for the older handshake: the newest question has no place there.</summary>
    public Func<WebAsked, Task> OnDiscover { get; set; } = asked => asked.AnswerAsync(404);

    public Func<WebAsked, Task> OnInitialize { get; set; } = asked => asked.ResultAsync("""{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},"serverInfo":{"name":"s","version":"1"}}""", ("Mcp-Session-Id", Session), ("Set-Cookie", "who=x; Path=/"));

    public Func<WebAsked, Task> OnList { get; set; } = asked => asked.ResultAsync(Tools);

    public Func<WebAsked, Task> OnCall { get; set; } = asked => asked.ResultAsync(Done);

    public Func<WebAsked, Task> OnTold { get; set; } = asked => asked.AnswerAsync(202);

    public Func<WebAsked, Task> OnClose { get; set; } = asked => asked.AnswerAsync(200);

    public static Func<WebAsked, Task> SpeaksNewest { get; } =
        asked => asked.ResultAsync("""{"supportedVersions":["2026-07-28"],"capabilities":{"tools":{}},"serverInfo":{"name":"s","version":"1"},"resultType":"complete"}""");

    public int Count(string method) => Server.Asked.Count(asked => asked.Asks == method);

    public WebAsked Only(string method) => Server.Asked.Single(asked => asked.Asks == method);

    public ValueTask DisposeAsync() => Server.DisposeAsync();

    private Task AnswerAsync(WebAsked asked) => (asked.Method, asked.Asks) switch
    {
        ("DELETE", _) => OnClose(asked),
        ("POST", "server/discover") => OnDiscover(asked),
        ("POST", "initialize") => OnInitialize(asked),
        ("POST", RequestLedger.ListMethod) => OnList(asked),
        ("POST", RequestLedger.CallMethod) => OnCall(asked),
        ("POST", _) => OnTold(asked),
        _ => asked.AnswerAsync(405),
    };
}
