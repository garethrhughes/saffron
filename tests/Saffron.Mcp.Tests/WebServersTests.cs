using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>
/// Feature 0042, AC-4 to AC-13 and AC-20, against a scripted web server in the test's process: what leaves Saffron, where it goes, how often, and what each way of
/// not answering comes to. No test here contacts another computer or looks a name up.
/// </summary>
public sealed class WebServersTests : IAsyncDisposable
{
    private const string Canary = "canary-web-77d2";
    private const string Name = "site.test";

    private static readonly IPAddress Public = IPAddress.Parse("93.184.216.34");

    private static readonly X509Certificate2 Trusted = WebServerStub.Certificate(Name, "localhost", "xn--bcher-kva.test");

    private readonly ServersFixture _fixture = new();
    private readonly WebScript _plain = new();
    private readonly WebScript _secure = new(Trusted);
    private readonly ConcurrentQueue<string> _lookedUp = new();
    private readonly ConcurrentQueue<IPEndPoint> _dialled = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        await _plain.DisposeAsync();
        await _secure.DisposeAsync();
    }

    /// <summary>Names lead to these addresses, and every connection is made to the server of the test, whatever address it is for.</summary>
    private void Lead(params IPAddress[] places) => _fixture.Plumbing = new WebPlumbing(
        (name, _) =>
        {
            _lookedUp.Enqueue(name);
            return Task.FromResult(places);
        },
        async (place, cancellationToken) =>
        {
            _dialled.Enqueue(place);
            return await WebPlumbing.OfSystem.Dial(new IPEndPoint(IPAddress.Loopback, place.Port), cancellationToken);
        },
        _ => null,
        [Trusted]);

    private async Task<ConnectionOffer> StartAsync(WebScript? script = null)
    {
        await _fixture.WriteAsync(ServersFixture.Web(ServersFixture.Id, (script ?? _plain).Address()));
        return await _fixture.OfferAsync();
    }

    private async Task<ConnectionOffer> StartSecureAsync(string host = Name, params string[] headers)
    {
        await _fixture.WriteAsync(ServersFixture.Web(ServersFixture.Id, _secure.Address("https", host), headers));
        return await _fixture.OfferAsync();
    }

    private static ConnectionCallFailed Failed(string code) => new(code);

    private static readonly ConnectionAnswer Done = new("done", IsError: false, 4);

    // --- what is sent (AC-4, AC-10, AC-11)

    [Fact]
    public async Task It_is_connected_to_listed_and_called_with_posts_to_its_own_address_and_nothing_else()
    {
        using ActivityListener listening = new() { ShouldListenTo = _ => true, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded };
        ActivitySource.AddActivityListener(listening);
        using Activity trace = new Activity("test").Start();

        ConnectionOffer offer = await StartAsync();
        ConnectionCallResult result = await _fixture.CallAsync("send", """{"text":"hello"}""");

        (offer.Problem, offer.Tools.Single().OfferedName).ShouldBe((null, "notes__send"));
        result.ShouldBe(Done);
        WebAsked[] asked = [.. _plain.Server.Asked];
        asked.Select(each => each.Asks).ShouldBe(["server/discover", "initialize", "notifications/initialized", "tools/list", "tools/call"]);
        asked.ShouldAllBe(each => each.Method == "POST" && each.Target == "/mcp?a=%2F");
        string[] names = [.. asked.SelectMany(each => each.Headers).Select(header => header.Name.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal)];
        names.ShouldBe(["accept", "content-length", "content-type", "host", "mcp-method", "mcp-protocol-version", "mcp-session-id", "user-agent"]);
        asked.Select(each => each.Header("Mcp-Session-Id")).ShouldBe([null, null, WebScript.Session, WebScript.Session, WebScript.Session]);
        asked.Select(each => each.Header("MCP-Protocol-Version")).ShouldBe([WebScript.Newest, null, "2025-06-18", "2025-06-18", "2025-06-18"]);
        asked.Select(each => each.Header("Mcp-Method")).ShouldBe(["server/discover", null, null, null, null]);
        asked[^1].Header("User-Agent").ShouldBe("Saffron");
    }

    /// <summary>AC-11: nothing it is sent says which Saffron, which computer or who.</summary>
    [Fact]
    public async Task It_learns_the_name_Saffron_and_no_version_system_or_user()
    {
        await StartAsync();

        _plain.Only("initialize").Message!.Value.GetProperty("params").GetProperty("clientInfo").GetRawText().ShouldBe("""{"name":"saffron","version":"unstated"}""");
        string all = string.Concat(_plain.Server.Asked.Select(asked => asked.Head + asked.Body));
        foreach (string never in (string[])[Environment.MachineName, Environment.UserName, Environment.OSVersion.VersionString, typeof(WebGate).Assembly.GetName().Version!.ToString(3), _fixture.Home, ServersFixture.Id])
        {
            all.ShouldNotContain(never);
        }
    }

    /// <summary>AC-10: the newest version wants the method and the tool in headers. An input goes into none, though the tool's schema asks for it.</summary>
    [Fact]
    public async Task With_the_newest_version_the_tools_name_is_in_a_header_and_an_input_never_is()
    {
        _plain.OnDiscover = WebScript.SpeaksNewest;
        await StartAsync();

        (await _fixture.CallAsync("send", $$"""{"text":"{{Canary}}"}""")).ShouldBe(Done);

        WebAsked call = _plain.Only("tools/call");
        (call.Header("Mcp-Method"), call.Header("Mcp-Name"), call.Header("MCP-Protocol-Version")).ShouldBe(("tools/call", "send", WebScript.Newest));
        call.Head.ShouldNotContain(Canary);
        call.Head.ShouldNotContain("Mcp-Param", Case.Insensitive);
        call.Body.ShouldContain(Canary);
        _plain.Server.Asked.Select(asked => asked.Asks).ShouldBe(["server/discover", "tools/list", "tools/call"]);
    }

    [Theory]
    [InlineData("events")]
    [InlineData("events with others")]
    public async Task An_answer_may_come_as_events(string how)
    {
        _plain.OnCall = async asked =>
        {
            await asked.BeginEventsAsync();
            if (how == "events with others")
            {
                await asked.SendAsync(": here\n\nid: 4\ndata:\n\nevent: ping\ndata: {}\n\n");
                await asked.EventAsync("""{"jsonrpc":"2.0","method":"notifications/message","params":{"level":"info","data":"x"}}""");
                await asked.EventAsync("""{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"another's"}]}}""");
                await asked.EventAsync("""{"jsonrpc":"2.0","id":"p","method":"ping"}""");
            }

            await asked.EventAsync($$"""{"jsonrpc":"2.0","id":{{asked.Id}},"result":{{WebScript.Done}}}""");
            await asked.EndAsync();
        };
        await StartAsync();

        (await _fixture.CallAsync("send")).ShouldBe(Done);
        (await _fixture.CallAsync("send")).ShouldBe(Done);
    }

    // --- a call is one message (AC-9)

    [Theory]
    [InlineData("asks for input", ConnectionCodes.AsksForMore)]
    [InlineData("asks for input with a state", ConnectionCodes.AsksForMore)]
    [InlineData("closes", ConnectionCodes.Broken)]
    [InlineData("closes in an event", ConnectionCodes.Broken)]
    [InlineData("closes after an event with a number", ConnectionCodes.Broken)]
    [InlineData("ends without an answer", ConnectionCodes.Broken)]
    [InlineData("answers another", ConnectionCodes.SiteError)]
    [InlineData("a page", ConnectionCodes.SiteError)]
    [InlineData("no body", ConnectionCodes.SiteError)]
    [InlineData("packed", ConnectionCodes.SiteError)]
    [InlineData("500", ConnectionCodes.SiteError)]
    [InlineData("503", ConnectionCodes.SiteError)]
    [InlineData("400", ConnectionCodes.SiteError)]
    [InlineData("405", ConnectionCodes.SiteError)]
    [InlineData("429", ConnectionCodes.TooOften)]
    [InlineData("401", ConnectionCodes.WantsKey)]
    [InlineData("403", ConnectionCodes.WantsKey)]
    [InlineData("404", ConnectionCodes.Ended, true)]
    [InlineData("302", ConnectionCodes.Redirected, true)]
    [InlineData("307", ConnectionCodes.Redirected, true)]
    [InlineData("308", ConnectionCodes.Redirected, true)]
    [InlineData("400 with the protocol's error", ConnectionCodes.ServerError)]
    [InlineData("400 with an error without a number", ConnectionCodes.InputRefused)]
    [InlineData("400 with another's error", ConnectionCodes.SiteError)]
    [InlineData("too large", ConnectionCodes.MessageTooLarge, true)]
    [InlineData("too large as an event", ConnectionCodes.MessageTooLarge, true)]
    [InlineData("too deep", ConnectionCodes.MessageTooDeep, true)]
    [InlineData("headers without end", ConnectionCodes.Broken)]
    public async Task Whatever_comes_of_a_call_it_was_sent_once_and_nothing_is_asked_for_again(string how, string code, bool isOver = false)
    {
        _plain.OnCall = asked => MisbehaveAsync(asked, how);
        await StartAsync();

        (await _fixture.CallAsync("send")).ShouldBe(Failed(code));

        if (isOver)
        {
            (await _fixture.StandsAsync(status => status.Stage == ConnectionServerStage.Gone)).Problem.ShouldBe(code);
        }
        else
        {
            // The same session goes on, and a later answer is this later call's.
            _plain.OnCall = asked => asked.ResultAsync(WebScript.Done);
            (await _fixture.CallAsync("send")).ShouldBe(Done);
            _plain.Count("initialize").ShouldBe(1);
        }

        _plain.Count("tools/call").ShouldBe(isOver ? 1 : 2);
        _plain.Server.Asked.ShouldAllBe(asked => asked.Method == "POST");
    }

    private static async Task MisbehaveAsync(WebAsked asked, string how)
    {
        string Answer(string result) => $$"""{"jsonrpc":"2.0","id":{{asked.Id}},"result":{{result}}}""";
        const string Error = """{"code":-32602,"message":"PLANTED"}""";
        switch (how)
        {
            case "asks for input":
                await asked.ResultAsync("""{"resultType":"input_required","inputRequests":{"a":{"method":"elicitation/create","params":{"message":"m","requestedSchema":{"type":"object","properties":{}}}}}}""");
                break;
            case "asks for input with a state":
                await asked.ResultAsync("""{"resultType":"input_required","requestState":"s"}""");
                break;
            case "closes":
                break;
            case "closes in an event":
                await asked.BeginEventsAsync();
                await asked.SendAsync("id: 7\ndata: {\"jsonrpc\"");
                asked.Cut();
                break;
            case "closes after an event with a number":
                await asked.BeginEventsAsync();
                await asked.SendAsync("id: 7\nretry: 1\ndata:\n\n");
                asked.Cut();
                break;
            case "ends without an answer":
                await asked.BeginEventsAsync();
                await asked.SendAsync("id: 7\nretry: 1\ndata:\n\n");
                await asked.EndAsync();
                break;
            case "answers another":
                await asked.JsonAsync("""{"jsonrpc":"2.0","id":3,"result":{"content":[]}}""");
                break;
            case "a page":
                await asked.AnswerAsync(200, "text/html", "<p>Sign in</p>");
                break;
            case "no body":
                await asked.AnswerAsync(202);
                break;
            case "packed":
                await asked.JsonAsync(Answer(WebScript.Done), 200, ("Content-Encoding", "gzip"));
                break;
            case "400 with the protocol's error":
                await asked.JsonAsync($$"""{"jsonrpc":"2.0","id":{{asked.Id}},"error":{"code":-32000,"message":"PLANTED"} }""", 400);
                break;
            case "400 with an error without a number":
                await asked.JsonAsync($$"""{"jsonrpc":"2.0","id":null,"error":{{Error}}}""", 400);
                break;
            case "400 with another's error":
                await asked.JsonAsync($$"""{"jsonrpc":"2.0","id":3,"error":{{Error}}}""", 400);
                break;
            case "too large":
                await asked.JsonAsync(Answer("\"" + new string('x', ConnectionLimits.MessageBytes) + "\""));
                break;
            case "too large as an event":
                await asked.BeginEventsAsync();
                await asked.EventAsync(Answer("\"" + new string('x', ConnectionLimits.MessageBytes) + "\""));
                await asked.EndAsync();
                break;
            case "too deep":
                await asked.JsonAsync(Answer(new string('[', 80) + new string(']', 80)));
                break;
            case "headers without end":
                await asked.ResultAsync(WebScript.Done, ("X-Long", new string('x', ConnectionLimits.HeaderKilobytes * 1024)));
                break;
            default:
                await asked.AnswerAsync(int.Parse(how, System.Globalization.CultureInfo.InvariantCulture), "text/plain", "PLANTED", ("Location", "/other"));
                break;
        }
    }

    /// <summary>.NET can send a request again by itself when the connection it kept was closed before a byte of the answer. This one had carried others.</summary>
    [Fact]
    public async Task A_call_on_a_kept_connection_that_closes_is_not_sent_again()
    {
        await StartAsync();
        _plain.OnCall = _ => Task.CompletedTask;

        (await _fixture.CallAsync("send")).ShouldBe(Failed(ConnectionCodes.Broken));

        WebAsked call = _plain.Only("tools/call");
        call.Connection.ShouldBe(_plain.Only("tools/list").Connection);
    }

    [Fact]
    public async Task A_call_to_a_site_that_is_gone_says_that_nothing_was_sent()
    {
        await StartAsync();
        _plain.OnList = async asked =>
        {
            await asked.ResultAsync(WebScript.Tools, ("Connection", "close"));
            asked.Cut();
        };
        await _fixture.OfferAsync();
        await _plain.Server.DisposeAsync();

        (await _fixture.CallAsync("send")).ShouldBe(Failed(ConnectionCodes.NotReached));

        _plain.Count("tools/call").ShouldBe(0);
    }

    // --- how it connects (AC-10, AC-12)

    [Theory]
    [InlineData("400")]
    [InlineData("404")]
    [InlineData("405")]
    [InlineData("422")]
    [InlineData("500")]
    [InlineData("error")]
    public async Task A_server_that_knows_only_the_older_handshake_is_asked_in_that_way(string how)
    {
        _plain.OnDiscover = asked => how == "error" ? asked.JsonAsync($$"""{"jsonrpc":"2.0","id":{{asked.Id}},"error":{"code":-32601,"message":"no"} }""") : asked.AnswerAsync(int.Parse(how, System.Globalization.CultureInfo.InvariantCulture));

        (await StartAsync()).Problem.ShouldBeNull();

        _plain.Server.Asked.Count(asked => asked.Asks is "server/discover" or "initialize").ShouldBe(2);
    }

    [Theory]
    [InlineData(401, null, false, ConnectionCodes.WantsKey)]
    [InlineData(403, null, false, ConnectionCodes.WantsKey)]
    [InlineData(401, "Bearer resource_metadata=\"https://example.com/.well-known/x\"", false, ConnectionCodes.WantsSignIn)]
    [InlineData(401, "Bearer resource_metadata=\"https://example.com/.well-known/x\"", true, ConnectionCodes.KeyRefused)]
    [InlineData(403, null, true, ConnectionCodes.KeyRefused)]
    [InlineData(302, null, false, ConnectionCodes.Redirected)]
    [InlineData(429, null, false, ConnectionCodes.TooOften)]
    public async Task What_it_wants_before_it_connects_is_said_and_nothing_else_is_asked(int status, string? way, bool withKey, string code)
    {
        Lead(Public);
        _fixture.Values.There["x-key"] = Canary;
        _secure.OnDiscover = asked => asked.AnswerAsync(status, null, "", [("Location", "https://example.com/"), .. way is null ? Array.Empty<(string, string)>() : [("WWW-Authenticate", way)]]);

        ConnectionOffer offer = await StartSecureAsync(headers: withKey ? ["X-Key"] : []);

        (offer.Problem, offer.Tools.Count).ShouldBe((code, 0));
        _secure.Server.Asked.Count.ShouldBe(1);
        (await _fixture.StandsAsync(status => status.Stage == ConnectionServerStage.Gone)).Problem.ShouldBe(code);
    }

    /// <summary>A key taken back at the site: the next listing says so, and the one after it begins anew.</summary>
    [Fact]
    public async Task A_listing_it_refuses_ends_the_session_and_the_next_offer_starts_another()
    {
        await StartAsync();
        _plain.OnList = asked => asked.AnswerAsync(401);
        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.WantsKey);
        await _fixture.StandsAsync(status => status.Stage == ConnectionServerStage.Gone);
        _plain.OnList = asked => asked.ResultAsync(WebScript.Tools);

        (await _fixture.OfferAsync()).Problem.ShouldBeNull();

        _plain.Count("initialize").ShouldBe(2);
    }

    [Theory]
    [InlineData("long")]
    [InlineData("with a space")]
    public async Task A_session_whose_name_can_not_be_sent_back_is_none(string how)
    {
        _plain.OnInitialize = asked => asked.ResultAsync(
            """{"protocolVersion":"2025-06-18","capabilities":{},"serverInfo":{"name":"s","version":"1"}}""", ("Mcp-Session-Id", how == "long" ? new string('s', ConnectionLimits.SessionLength + 1) : "a b"));

        (await StartAsync()).Problem.ShouldBe(ConnectionCodes.SiteError);
    }

    // --- keys and certificates (AC-4, AC-5)

    [Fact]
    public async Task A_key_goes_to_the_site_in_its_header_and_is_nowhere_else()
    {
        Lead(Public);
        _fixture.Values.There["authorization"] = "Bearer " + Canary;
        _secure.OnCall = asked => asked.AnswerAsync(500, "text/plain", asked.Header("Authorization")!);
        ConnectionOffer offer = await StartSecureAsync(headers: "Authorization");

        ConnectionCallResult refused = await _fixture.CallAsync("send");
        await _fixture.Servers.EndAsync(ConnectionRef.User(ServersFixture.Id), forget: false, Token);

        _secure.Server.Asked.Select(asked => asked.Method).ShouldBe(["POST", "POST", "POST", "POST", "POST", "DELETE"]);
        _secure.Server.Asked.ShouldAllBe(asked => asked.Header("Authorization") == "Bearer " + Canary);
        _secure.Server.Asked.ShouldAllBe(asked => !asked.Body.Contains(Canary, StringComparison.Ordinal));
        string said = offer + refused.ToString() + JsonSerializer.Serialize(_fixture.Servers.Statuses.Select(status => status.Problem)) + _fixture.Log.All + _fixture.LogFiles();
        said.ShouldNotContain(Canary);
        said.ShouldNotContain(Name);
        said.ShouldNotContain(WebScript.Session);
        foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(_fixture.Paths.DataDirectory)!, "*", SearchOption.AllDirectories).Where(file => !file.StartsWith(_fixture.Signals, StringComparison.Ordinal)))
        {
            (await File.ReadAllTextAsync(file, Token)).ShouldNotContain(Canary, customMessage: file);
        }
    }

    [Theory]
    [InlineData("one\r\nX-Other: two")]
    [InlineData("é")]
    [InlineData(" ")]
    public async Task A_value_that_can_not_be_in_a_header_is_not_sent(string value)
    {
        Lead(Public);
        _fixture.Values.There["x-key"] = value;

        (await StartSecureAsync(headers: "X-Key")).Problem.ShouldBe(ConnectionCodes.NeedsValues);

        _secure.Server.Connections.ShouldBe(0);
    }

    [Fact]
    public async Task Without_its_value_it_is_not_contacted()
    {
        Lead(Public);

        (await StartSecureAsync(headers: "X-Key")).Problem.ShouldBe(ConnectionCodes.NeedsValues);

        (_secure.Server.Connections, _lookedUp.Count).ShouldBe((0, 0));
    }

    /// <summary>With the app's own settings, but for the place its name leads to: nothing of the request is sent to a site whose certificate the system doesn't trust.</summary>
    [Fact]
    public async Task A_certificate_the_system_does_not_trust_is_refused()
    {
        _fixture.Plumbing = _fixture.Plumbing with { ProxyFor = _ => null };
        _fixture.Values.There["x-key"] = Canary;

        (await StartSecureAsync("localhost", "X-Key")).Problem.ShouldBe(ConnectionCodes.NotTrusted);

        _secure.Server.Asked.ShouldBeEmpty();
    }

    /// <summary>A certificate can name a place to fetch its issuer from. That would be a request to anywhere the site likes, past the one way out.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nothing_is_fetched_from_where_a_certificate_says(bool systemsRules)
    {
        await using WebServerStub elsewhere = new(asked => asked.AnswerAsync(404));
        using X509Certificate2 certificate = WebServerStub.CertificateIssuedElsewhere(Name, $"http://127.0.0.1:{elsewhere.Port}/issuer.crt");
        await using WebScript site = new(certificate);
        Lead(Public);
        _fixture.Plumbing = systemsRules ? _fixture.Plumbing with { Roots = null } : _fixture.Plumbing;
        await _fixture.WriteAsync(ServersFixture.Web(ServersFixture.Id, site.Address("https", Name)));

        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.NotTrusted);

        (elsewhere.Connections, site.Server.Asked.Count).ShouldBe((0, 0));
    }

    [Fact]
    public async Task A_certificate_for_another_name_is_refused()
    {
        Lead(Public);

        (await StartSecureAsync("other.test")).Problem.ShouldBe(ConnectionCodes.NotTrusted);

        _secure.Server.Asked.ShouldBeEmpty();
    }

    // --- where it leads (AC-6, AC-7)

    [Fact]
    public async Task A_name_is_looked_up_as_it_connects_and_the_address_that_was_checked_is_the_one()
    {
        Lead(Public);

        (await StartSecureAsync("bücher.test")).Problem.ShouldBeNull();

        _lookedUp.ShouldHaveSingleItem().ShouldBe("xn--bcher-kva.test");
        _dialled.ShouldHaveSingleItem().ShouldBe(new IPEndPoint(Public, _secure.Server.Port));
        _secure.Server.Asked.First().Header("Host").ShouldBe($"xn--bcher-kva.test:{_secure.Server.Port}");
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("64:ff9b::7f00:1")]
    [InlineData("0.0.0.0")]
    public async Task A_name_that_leads_where_it_may_not_is_not_connected_to_whatever_else_it_leads_to(string place)
    {
        Lead(Public, IPAddress.Parse(place));

        (await StartSecureAsync()).Problem.ShouldBe(ConnectionCodes.PlaceRefused);

        (_dialled.Count, _secure.Server.Connections).ShouldBe((0, 0));
    }

    [Theory]
    [InlineData("10.0.0.9")]
    [InlineData("fd00::9")]
    public async Task A_name_in_a_private_network_is_for_the_users_own_only(string place)
    {
        Lead(IPAddress.Parse(place));
        (await StartSecureAsync()).Problem.ShouldBeNull();
        _dialled.Clear();
        _fixture.Projects.Accept("p1", Definition(_secure.Address("https", Name)));

        (await OfferOfProjectAsync()).Problem.ShouldBe(ConnectionCodes.PlaceRefused);

        _dialled.ShouldBeEmpty();
    }

    [Fact]
    public async Task This_computer_is_never_looked_up()
    {
        Lead(Public);

        (await StartSecureAsync("localhost")).Problem.ShouldBeNull();

        _lookedUp.ShouldBeEmpty();
        _dialled.ShouldAllBe(place => IPAddress.IsLoopback(place.Address));
    }

    [Fact]
    public async Task A_name_nobody_knows_and_a_place_nobody_listens_at_can_not_be_reached()
    {
        Lead(Public);
        _fixture.Plumbing = _fixture.Plumbing with { LookUp = (_, _) => throw new SocketException((int)SocketError.HostNotFound) };
        (await StartSecureAsync()).Problem.ShouldBe(ConnectionCodes.NotReached);
        await _fixture.StandsAsync(status => status.Stage == ConnectionServerStage.Gone);
        string gone = _plain.Address();
        await _plain.Server.DisposeAsync();
        await _fixture.WriteAsync(ServersFixture.Web(ServersFixture.Id, gone));

        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.NotReached);
    }

    [Theory]
    [InlineData("https://site.test/", "http", ConnectionCodes.NotReached, 1)]
    [InlineData("https://site.test/", "socks4", ConnectionCodes.NotReached, 0)]
    [InlineData("https://169.254.169.254/", "http", ConnectionCodes.PlaceRefused, 0)]
    public async Task A_proxy_is_asked_for_the_site_by_name_and_a_number_is_still_looked_at(string address, string scheme, string code, int connections)
    {
        await using WebServerStub proxy = new(asked => asked.AnswerAsync(502));
        Lead(IPAddress.Loopback);
        _fixture.Plumbing = _fixture.Plumbing with { ProxyFor = _ => (new Uri($"{scheme}://proxy.test:{proxy.Port}"), null) };
        _fixture.Values.There["x-key"] = Canary;
        await _fixture.WriteAsync(ServersFixture.Web(ServersFixture.Id, address, "X-Key"));

        (await _fixture.OfferAsync()).Problem.ShouldBe(code);

        proxy.Connections.ShouldBe(connections);
        _lookedUp.ShouldBe(connections == 0 ? [] : ["proxy.test"]);
        proxy.Asked.ShouldAllBe(asked => asked.Method == "CONNECT" && asked.Target == "site.test:443" && !asked.Head.Contains(Canary));
    }

    [Fact]
    public async Task This_computer_is_reached_through_no_proxy()
    {
        _fixture.Plumbing = _fixture.Plumbing with { ProxyFor = _ => throw new InvalidOperationException("Not asked for.") };

        (await StartAsync()).Problem.ShouldBeNull();
    }

    // --- its end, and what a project's file allows (AC-13, AC-20)

    private static readonly ConnectionRef Theirs = new("p1", ServersFixture.Id);

    private static ConnectionDefinition Definition(string address)
    {
        WebAddress.TryRead(address, out WebAddress? read, out _).ShouldBeTrue();
        return ConnectionDefinition.OfWeb(ServersFixture.Id, new ConnectionWeb(read!, []), new Dictionary<string, ConnectionSwitch>(), []);
    }

    private async Task<ConnectionOffer> OfferOfProjectAsync() => (await _fixture.Servers.OfferAsync([Theirs], Token).WaitAsync(Patience.Limit, Token)).ShouldHaveSingleItem();

    private Task<ConnectionCallResult> CallOfProjectAsync(ConnectionOffer offer, CancellationToken? cancellation = null) => _fixture.Servers.CallAsync(
        Theirs, "send", offer.Tools.Single().Version, JsonElement.Parse("{}"), _ => Task.FromResult<string?>(null), _ => { }, cancellation ?? Token).WaitAsync(Patience.Limit, Token);

    [Theory]
    [InlineData("removed")]
    [InlineData("another address")]
    [InlineData("Saffron closes")]
    [InlineData("the user ends it")]
    public async Task Its_session_is_closed_at_the_address_it_was_opened_at(string how)
    {
        TaskCompletionSource<WebAsked> closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _plain.OnClose = asked =>
        {
            closed.TrySetResult(asked);
            return asked.AnswerAsync(204);
        };
        await StartAsync();

        switch (how)
        {
            case "removed":
                await _fixture.WriteAsync();
                break;
            case "another address":
                await _fixture.WriteAsync(ServersFixture.Web(ServersFixture.Id, "http://127.0.0.1:1/other"));
                break;
            case "Saffron closes":
                await _fixture.Servers.DisposeAsync();
                break;
            default:
                await _fixture.Servers.EndAsync(ConnectionRef.User(ServersFixture.Id), forget: true, Token);
                break;
        }

        WebAsked last = await closed.Task.WaitAsync(Patience.Limit, Token);
        (last.Target, last.Header("Mcp-Session-Id"), last.Header("MCP-Protocol-Version")).ShouldBe(("/mcp?a=%2F", WebScript.Session, "2025-06-18"));
    }

    [Fact]
    public async Task A_server_that_gave_no_session_is_told_nothing()
    {
        _plain.OnDiscover = WebScript.SpeaksNewest;
        await StartAsync();

        await _fixture.Servers.DisposeAsync();

        _plain.Server.Asked.ShouldAllBe(asked => asked.Method == "POST");
    }

    /// <summary>AC-20: from the moment the file is another, nothing more goes to an address nobody has accepted: no goodbye, and no word that a call was given up.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Once_a_projects_file_is_another_nothing_more_is_sent(bool acceptedAnother)
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _plain.OnCall = _ =>
        {
            reached.TrySetResult();
            return new TaskCompletionSource().Task;
        };
        _fixture.Projects.Accept("p1", Definition(_plain.Address()));
        ConnectionOffer offer = await OfferOfProjectAsync();
        Task<ConnectionCallResult> running = CallOfProjectAsync(offer);
        await reached.Task.WaitAsync(Patience.Limit, Token);
        int sent = _plain.Server.Asked.Count;

        if (acceptedAnother)
        {
            _fixture.Projects.Accept("p1", Definition("http://127.0.0.1:1/other"));
        }
        else
        {
            _fixture.Projects.Wait("p1");
        }

        (await running).ShouldBe(Failed(acceptedAnother ? ConnectionCodes.Ended : ConnectionCodes.NotAccepted));
        await _fixture.Servers.EndAsync(Theirs, forget: false, Token);
        _plain.Server.Asked.Count.ShouldBe(sent);
    }

    [Fact]
    public async Task Before_a_projects_file_is_accepted_its_address_is_neither_looked_up_nor_contacted()
    {
        Lead(Public);
        _fixture.Projects.Wait("p1");

        (await OfferOfProjectAsync()).Problem.ShouldBe(ConnectionCodes.NotAccepted);

        (_lookedUp.Count, _dialled.Count).ShouldBe((0, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_call_that_is_given_up_is_told_of_once_and_never_to_an_address_that_is_no_longer_accepted(bool changed)
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource looked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<WebAsked> told = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _plain.OnCall = _ =>
        {
            reached.TrySetResult();
            return new TaskCompletionSource().Task;
        };
        _plain.OnTold = asked =>
        {
            if (asked.Asks == "notifications/cancelled")
            {
                told.TrySetResult(asked);
            }

            return asked.AnswerAsync(202);
        };
        _fixture.Projects.Accept("p1", Definition(_plain.Address()));
        ConnectionOffer offer = await OfferOfProjectAsync();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<ConnectionCallResult> running = CallOfProjectAsync(offer, stop.Token);
        await reached.Task.WaitAsync(Patience.Limit, Token);
        if (changed)
        {
            // Written, and nobody has been told yet.
            _fixture.Projects.Wait("p1", tell: false);
            _fixture.Projects.Read = _ => looked.TrySetResult();
        }

        await stop.CancelAsync();

        (await running).ShouldBe(new ConnectionCallCancelled());
        if (changed)
        {
            // Its end would stop the notice too, so not before the file was looked at for it.
            await looked.Task.WaitAsync(Patience.Limit, Token);
            await _fixture.Servers.EndAsync(Theirs, forget: false, Token);
            _plain.Count("notifications/cancelled").ShouldBe(0);
            return;
        }

        WebAsked cancelled = await told.Task.WaitAsync(Patience.Limit, Token);
        cancelled.Message!.Value.GetProperty("params").GetProperty("requestId").GetRawText().ShouldBe(_plain.Only("tools/call").Id);
        _plain.Count("notifications/cancelled").ShouldBe(1);
    }

    /// <summary>AC-20: a server can ask something in the middle of a call. Its reply is one more message, and goes to no address the file no longer has.</summary>
    [Fact]
    public async Task What_the_server_asks_is_not_answered_once_the_file_is_another()
    {
        TaskCompletionSource<WebAsked> reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource looked = new(TaskCreationOptions.RunContinuationsAsynchronously), replied = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _plain.OnCall = asked =>
        {
            reached.TrySetResult(asked);
            return new TaskCompletionSource().Task;
        };
        _plain.OnTold = asked =>
        {
            if (asked.Asks is null)
            {
                replied.TrySetResult();
            }

            return asked.AnswerAsync(202);
        };
        _fixture.Projects.Accept("p1", Definition(_plain.Address()));
        Task<ConnectionCallResult> running = CallOfProjectAsync(await OfferOfProjectAsync());
        WebAsked call = await reached.Task.WaitAsync(Patience.Limit, Token);
        _fixture.Projects.Wait("p1", tell: false);
        _fixture.Projects.Read = _ => looked.TrySetResult();

        await call.BeginEventsAsync();
        await call.EventAsync("""{"jsonrpc":"2.0","id":"p","method":"ping"}""");

        await Task.WhenAny(looked.Task, replied.Task).WaitAsync(Patience.Limit, Token);
        await _fixture.Servers.EndAsync(Theirs, forget: false, Token);
        await running;
        _plain.Server.Asked.ShouldAllBe(asked => asked.Asks != null);
    }

    /// <summary>AC-20: the keychain can hold a start for as long as its prompt is open, and the file can change meanwhile.</summary>
    [Theory]
    [InlineData(true, ConnectionCodes.Changed)]
    [InlineData(false, ConnectionCodes.NotAccepted)]
    public async Task A_file_that_changes_while_the_values_are_read_is_seen_before_the_first_contact(bool users, string code)
    {
        Lead(Public);
        await _fixture.WriteAsync(ServersFixture.Web(ServersFixture.Id, _secure.Address("https", Name)));
        _fixture.Projects.Accept("p1", Definition(_secure.Address("https", Name)));
        _fixture.Values.AfterRead = async () =>
        {
            _fixture.Values.AfterRead = null;
            _fixture.Projects.Wait("p1", tell: false);
            await _fixture.WriteAsync(ServersFixture.Web(ServersFixture.Id, _secure.Address("https", "other.test")));
        };

        (await (users ? _fixture.OfferAsync() : OfferOfProjectAsync())).Problem.ShouldBe(code);

        (_lookedUp.Count, _dialled.Count).ShouldBe((0, 0));
    }

    /// <summary>The newest version of the protocol has no word for a cancel over http, and forbids a client to reply: the call's closed connection says it.</summary>
    [Fact]
    public async Task With_the_newest_version_a_call_is_given_up_by_closing_its_connection_and_nothing_else_is_sent()
    {
        TaskCompletionSource<WebAsked> reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _plain.OnDiscover = WebScript.SpeaksNewest;
        _plain.OnCall = async asked =>
        {
            await asked.BeginEventsAsync();
            await asked.EventAsync("""{"jsonrpc":"2.0","id":"p","method":"ping"}""");
            reached.TrySetResult(asked);
            await asked.ClosedAsync();
            closed.TrySetResult();
        };
        await StartAsync();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<ConnectionCallResult> running = _fixture.CallAsync("send", cancellation: stop.Token);
        await reached.Task.WaitAsync(Patience.Limit, Token);

        await stop.CancelAsync();

        (await running).ShouldBe(new ConnectionCallCancelled());
        await closed.Task.WaitAsync(Patience.Limit, Token);
        _plain.OnCall = asked => asked.ResultAsync(WebScript.Done);
        (await _fixture.CallAsync("send")).ShouldBe(Done);
        _plain.Server.Asked.Select(asked => asked.Asks).ShouldBe(["server/discover", "tools/list", "tools/call", "tools/call"]);
    }

    /// <summary>Each reply that was sent makes room for another request. With the newest version none is sent, and none waits.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_server_may_ask_more_than_may_wait_at_once(bool newest)
    {
        _plain.OnDiscover = newest ? WebScript.SpeaksNewest : _plain.OnDiscover;
        const int many = ConnectionLimits.RequestsAtOnce * 3;
        int replies = 0;
        TaskCompletionSource all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _plain.OnTold = asked =>
        {
            if (asked.Asks is null && Interlocked.Increment(ref replies) == many)
            {
                all.SetResult();
            }

            return asked.AnswerAsync(202);
        };
        _plain.OnCall = async asked =>
        {
            await asked.BeginEventsAsync();
            for (int number = 0; number < many; number++)
            {
                await asked.EventAsync($$"""{"jsonrpc":"2.0","id":"p{{number}}","method":"ping"}""");
            }

            await (newest ? Task.CompletedTask : all.Task);
            await asked.EventAsync($$"""{"jsonrpc":"2.0","id":{{asked.Id}},"result":{{WebScript.Done}}}""");
            await asked.EndAsync();
        };
        _fixture.Time = new ManualTimeProvider();
        await StartAsync();

        (await _fixture.CallAsync("send")).ShouldBe(Done);

        replies.ShouldBe(newest ? 0 : many);
    }

    /// <summary>The clock stands still, so a session that is closed while the call still runs is never closed.</summary>
    [Fact]
    public async Task What_is_on_its_way_is_given_up_before_the_session_is_closed()
    {
        TaskCompletionSource<WebAsked> reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource cut = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _plain.OnCall = async asked =>
        {
            reached.TrySetResult(asked);
            await asked.ClosedAsync();
            cut.TrySetResult();
        };
        _plain.OnClose = async asked =>
        {
            await cut.Task;
            await asked.AnswerAsync(204);
        };
        _fixture.Time = new ManualTimeProvider();
        await StartAsync();
        Task<ConnectionCallResult> running = _fixture.CallAsync("send");
        await reached.Task.WaitAsync(Patience.Limit, Token);

        await _fixture.Servers.EndAsync(ConnectionRef.User(ServersFixture.Id), forget: false, Token).WaitAsync(Patience.Limit, Token);

        (await running).ShouldBeOfType<ConnectionCallFailed>();
        _plain.Server.Asked.Last().Method.ShouldBe("DELETE");
    }

    /// <summary>
    /// A name often has an address of the newer kind that this network can't reach, and no word comes back. The next one is tried beside it, and what comes of the
    /// first after that is closed.
    /// </summary>
    [Fact]
    public async Task A_place_that_does_not_answer_does_not_hold_up_the_next_one()
    {
        IPAddress dead = IPAddress.Parse("2606:2800:220:1::1");
        ManualTimeProvider time = new();
        _fixture.Time = time;
        Lead(dead, Public);
        TaskCompletionSource dialled = new(TaskCreationOptions.RunContinuationsAsynchronously), givenUp = new(TaskCreationOptions.RunContinuationsAsynchronously), closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<IPEndPoint, CancellationToken, Task<Stream>> dial = _fixture.Plumbing.Dial;
        _fixture.Plumbing = _fixture.Plumbing with
        {
            Dial = async (place, cancellationToken) =>
            {
                if (!place.Address.Equals(dead))
                {
                    return await dial(place, cancellationToken);
                }

                _dialled.Enqueue(place);
                cancellationToken.Register(() => givenUp.TrySetResult());
                dialled.TrySetResult();
                await givenUp.Task;
                return new Late(closed);
            },
        };
        Task<ConnectionOffer> offer = StartSecureAsync();
        await dialled.Task.WaitAsync(Patience.Limit, Token);
        await time.ArmedAtAsync(ConnectionLimits.NextPlace.Ticks, Token).WaitAsync(Patience.Limit, Token);
        _dialled.Count.ShouldBe(1);

        time.Advance(ConnectionLimits.NextPlace);

        (await offer).Problem.ShouldBeNull();
        _dialled.Select(place => place.Address).ShouldBe([dead, Public]);
        await closed.Task.WaitAsync(Patience.Limit, Token);
    }

    private sealed class Late(TaskCompletionSource closed) : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            closed.TrySetResult();
            base.Dispose(disposing);
        }
    }

    /// <summary>One that is refused at once is no reason to wait. The clock stands still.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_place_that_refuses_the_next_one_is_tried_at_once(bool closesAtOnce)
    {
        // One that was connected and is closed already is no stream (NetworkStream).
        Exception refusal = closesAtOnce ? new IOException("Not connected.") : new SocketException((int)SocketError.ConnectionRefused);
        IPAddress refuses = IPAddress.Parse("93.184.216.35");
        _fixture.Time = new ManualTimeProvider();
        Lead(refuses, Public);
        Func<IPEndPoint, CancellationToken, Task<Stream>> dial = _fixture.Plumbing.Dial;
        _fixture.Plumbing = _fixture.Plumbing with { Dial = (place, cancellationToken) => place.Address.Equals(refuses) ? Task.FromException<Stream>(refusal) : dial(place, cancellationToken) };

        (await StartSecureAsync()).Problem.ShouldBeNull();

        _dialled.ShouldAllBe(place => place.Address.Equals(Public));
    }
}
