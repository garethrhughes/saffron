using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands.Registry;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0025, AC-2 to AC-5 and AC-11 (ADR 0068, points 5 and 6): the proxy of one command run, against a fake resolver and a
/// fake upstream (a Unix socket the test holds the far end of), on a clock the test moves. Every refusal, the limits, and its
/// tunnels closing when the run ends. Waits only on definite signals: a reply read, a socket's end, a timer armed.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class RegistryProxyTests : IAsyncLifetime
{
    private static readonly IPAddress Public = IPAddress.Parse("104.16.0.1");
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-reg-").FullName;
    private readonly ManualTimeProvider _time = new();
    private readonly FakeRegistryNetwork _network;
    private readonly List<Socket> _clients = [];
    private RegistryProxy? _proxy;

    public RegistryProxyTests()
    {
        _network = new FakeRegistryNetwork(Path.Combine(_folder, "up.sock"));
        _network.Answers["registry.npmjs.org"] = [Public];
    }

    /// <summary>
    /// How long any one test may wait on a signal before it fails (review round 1, item 6): a bound that turns a missing signal
    /// into a failure, never a wait that decides the result.
    /// </summary>
    private static readonly TimeSpan WaitBound = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _bound = Bounded();

    private static CancellationTokenSource Bounded()
    {
        CancellationTokenSource bound = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bound.CancelAfter(WaitBound);
        return bound;
    }

    private CancellationToken Token => _bound.Token;

    private string SocketPath => Path.Combine(_folder, "registry.sock");

    public ValueTask InitializeAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The proxy's socket is a Linux one (ADR 0068, point 5).");
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _clients.ForEach(client => client.Dispose());
        if (_proxy is not null)
        {
            await _proxy.DisposeAsync();
        }

        _network.Dispose();
        _bound.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private RegistryProxy Start(params string[] list) => StartLogging(NullLogger.Instance, list);

    private RegistryProxy StartLogging(Microsoft.Extensions.Logging.ILogger logger, params string[] list)
    {
        _proxy = RegistryProxy.Listen(SocketPath, new RegistryList(list.Length == 0 ? ["registry.npmjs.org"] : list), _network, _time, logger);
        return _proxy;
    }

    private async Task<Socket> ConnectAsync()
    {
        Socket client = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _clients.Add(client);
        await client.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), Token);
        return client;
    }

    private async Task<(Socket Client, string Reply)> AskAsync(string head)
    {
        Socket client = await ConnectAsync();
        await client.SendAsync(Encoding.Latin1.GetBytes(head), Token);
        return (client, await ReplyAsync(client));
    }

    /// <summary>The reply's head, up to its empty line.</summary>
    private async Task<string> ReplyAsync(Socket client)
    {
        StringBuilder reply = new();
        byte[] one = new byte[1];
        while (!reply.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await client.ReceiveAsync(one, Token) == 0)
            {
                return reply.ToString();
            }

            reply.Append((char)one[0]);
        }

        return reply.ToString();
    }

    private static string StatusOf(string reply) => reply.Split("\r\n")[0];

    private static async Task<string> ReadAsync(Socket socket, int count, CancellationToken token)
    {
        byte[] buffer = new byte[count];
        int read = 0;
        while (read < count)
        {
            int got = await socket.ReceiveAsync(buffer.AsMemory(read), token);
            if (got == 0)
            {
                break;
            }

            read += got;
        }

        return Encoding.ASCII.GetString(buffer, 0, read);
    }

    /// <summary>The socket's far end has closed: a read returns nothing (or the connection is reset).</summary>
    private async Task<bool> EndedAsync(Socket socket)
    {
        try
        {
            return await socket.ReceiveAsync(new byte[1], Token) == 0;
        }
        catch (SocketException)
        {
            return true;
        }
    }

    private async Task<(Socket Client, Socket Upstream)> TunnelAsync()
    {
        (Socket client, string reply) = await AskAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\nHost: registry.npmjs.org:443\r\n\r\n");
        StatusOf(reply).ShouldBe("HTTP/1.1 200 Connection established");
        return (client, await _network.AcceptedAsync(Token));
    }

    // --- the sites of a command the checker let through (feature 0046, AC-6a)

    private void StartNaming(params string[] hosts) =>
        _proxy = RegistryProxy.Listen(SocketPath, new RegistryList(["registry.npmjs.org"]), _network, _time, NullLogger.Instance, namedHosts: hosts);

    private async Task<string> StatusForAsync(string host) => StatusOf((await AskAsync($"CONNECT {host}:443 HTTP/1.1\r\nHost: {host}:443\r\n\r\n")).Reply);

    [Fact]
    public async Task A_named_host_is_reached_beside_the_users_registries_and_no_other_is()
    {
        _network.Answers["docs.example.com"] = [Public];
        _network.Answers["www.docs.example.com"] = [Public];
        _network.Answers["evil.example.net"] = [Public];
        StartNaming("docs.example.com");

        (await StatusForAsync("docs.example.com")).ShouldStartWith("HTTP/1.1 200");
        (await StatusForAsync("registry.npmjs.org")).ShouldStartWith("HTTP/1.1 200");

        // Where a redirect would lead: curl asks the proxy again, and that site was not named.
        (await StatusForAsync("evil.example.net")).ShouldStartWith("HTTP/1.1 403");
        (await StatusForAsync("www.docs.example.com")).ShouldStartWith("HTTP/1.1 403");
    }

    /// <summary>The next run has its own proxy, with nothing left of this one's.</summary>
    [Fact]
    public async Task The_same_host_is_refused_in_the_next_run()
    {
        _network.Answers["docs.example.com"] = [Public];
        StartNaming("docs.example.com");
        (await StatusForAsync("docs.example.com")).ShouldStartWith("HTTP/1.1 200");
        await _proxy!.DisposeAsync();

        Start("registry.npmjs.org");

        (await StatusForAsync("docs.example.com")).ShouldStartWith("HTTP/1.1 403");
    }

    /// <summary>This computer and the networks it is directly on, IPv6 included, whose addresses there are often public ones.</summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("104.16.0.1", "192.168.1.5")]
    [InlineData("104.16.0.1", "::1")]
    [InlineData("198.51.99.7")]
    [InlineData("198.51.99.200")]
    [InlineData("::ffff:198.51.99.200")]
    [InlineData("104.16.0.1", "2a01:4f8:1:2::99")]
    [InlineData("2a01:4f8:1:2:3:4:5:6")]
    public async Task A_named_host_that_leads_to_this_computer_or_its_own_network_is_refused(params string[] addresses)
    {
        _network.Own.AddRange([IPNetwork.Parse("198.51.99.0/24"), IPNetwork.Parse("2a01:4f8:1:2::/64")]);
        _network.Answers["docs.example.com"] = [.. addresses.Select(IPAddress.Parse)];
        StartNaming("docs.example.com");

        (await StatusForAsync("docs.example.com")).ShouldStartWith("HTTP/1.1 403");

        _network.Connected.ShouldBeEmpty();
    }

    [Fact]
    public async Task Where_this_computers_networks_cant_be_read_no_named_host_is_reached()
    {
        _network.OwnUnreadable = true;
        _network.Answers["docs.example.com"] = [Public];
        StartNaming("docs.example.com");

        (await StatusForAsync("docs.example.com")).ShouldStartWith("HTTP/1.1 403");

        _network.Connected.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_named_host_is_that_one_and_never_a_pattern()
    {
        _network.Answers["docs.example.com"] = [Public];
        StartNaming("*.example.com");

        (await StatusForAsync("docs.example.com")).ShouldStartWith("HTTP/1.1 403");
    }

    /// <summary>An ordinary run's registries are the user's own list, which can hold one on a network of theirs that has public addresses.</summary>
    [Fact]
    public async Task Own_networks_are_refused_only_where_hosts_were_named()
    {
        _network.Own.Add(IPNetwork.Parse("104.16.0.0/24"));
        Start();

        (await StatusForAsync("registry.npmjs.org")).ShouldStartWith("HTTP/1.1 200");
    }

    /// <summary>The names are kept nowhere: the tally goes into the thread's record.</summary>
    [Fact]
    public async Task The_tally_leaves_named_hosts_out()
    {
        _network.Answers["docs.example.com"] = [Public];
        _network.Answers["private.example.com"] = [IPAddress.Loopback];
        StartNaming("docs.example.com", "private.example.com");

        await StatusForAsync("docs.example.com");
        await StatusForAsync("private.example.com");
        await StatusForAsync("evil.example.net");
        await _proxy!.DisposeAsync();

        (string.Join(' ', _proxy.Tally().Reached), string.Join(' ', _proxy.Tally().Refused)).ShouldBe((string.Empty, "evil.example.net"));
    }

    // --- how much goes to a named site (feature 0056, AC-20a)

    private void StartCapped(long most, params string[] hosts)
    {
        foreach (string host in hosts)
        {
            _network.Answers[host] = [Public];
        }

        _proxy = RegistryProxy.Listen(SocketPath, new RegistryList(["registry.npmjs.org"]), _network, _time, NullLogger.Instance, namedHosts: hosts, mostSentToNamed: most);
    }

    private async Task<(Socket Client, Socket Upstream)> TunnelToAsync(string host)
    {
        (Socket client, string reply) = await AskAsync($"CONNECT {host}:443 HTTP/1.1\r\n\r\n");
        StatusOf(reply).ShouldBe("HTTP/1.1 200 Connection established");
        return (client, await _network.AcceptedAsync(Token));
    }

    private string Sent() => string.Join(' ', _proxy!.Tally().Named.Select(site => $"{site.Site}={site.Bytes}{(site.Capped ? "!" : "")}"));

    [Fact]
    public async Task A_named_site_gets_as_much_as_the_limit_and_nothing_past_it()
    {
        StartCapped(8, "docs.example.com");
        (Socket client, Socket upstream) = await TunnelToAsync("docs.example.com");

        await client.SendAsync("12345678"u8.ToArray(), Token);
        string whole = await ReadAsync(upstream, 8, Token);
        await client.SendAsync("9"u8.ToArray(), Token);
        string after = await ReadToEndAsync(upstream);

        (whole, after, await EndedAsync(client)).ShouldBe(("12345678", string.Empty, true));
        await _proxy!.ConnectionsAtMostAsync(0, Token);
        Sent().ShouldBe("docs.example.com=8!");
    }

    [Fact]
    public async Task The_limit_is_for_all_connections_to_a_site_together_and_for_each_site_apart()
    {
        StartCapped(8, "docs.example.com", "zlib.net");
        (Socket first, Socket firstUp) = await TunnelToAsync("docs.example.com");
        await first.SendAsync("12345"u8.ToArray(), Token);
        await ReadAsync(firstUp, 5, Token);
        (Socket second, Socket secondUp) = await TunnelToAsync("docs.example.com");
        (Socket other, Socket otherUp) = await TunnelToAsync("zlib.net");

        await second.SendAsync("6789"u8.ToArray(), Token);
        string past = await ReadToEndAsync(secondUp);
        await other.SendAsync("12345678"u8.ToArray(), Token);

        (past, await ReadAsync(otherUp, 8, Token), Sent()).ShouldBe((string.Empty, "12345678", "docs.example.com=5! zlib.net=8"));
    }

    /// <summary>Not even a little that would still fit: a program can't go on in small pieces.</summary>
    [Fact]
    public async Task A_site_past_its_limit_stays_closed_and_isnt_named_as_refused()
    {
        StartCapped(8, "docs.example.com");
        (Socket client, Socket upstream) = await TunnelToAsync("docs.example.com");
        (Socket still, Socket stillUp) = await TunnelToAsync("docs.example.com");
        await client.SendAsync("123456789"u8.ToArray(), Token);
        await ReadToEndAsync(upstream);

        await still.SendAsync("1"u8.ToArray(), Token);

        (await ReadToEndAsync(stillUp), await StatusForAsync("docs.example.com")).ShouldBe((string.Empty, "HTTP/1.1 403 Forbidden"));
        (Sent(), _proxy!.Tally().Refused.Count).ShouldBe(("docs.example.com=0!", 0));
    }

    [Fact]
    public async Task Bytes_sent_with_the_request_count_too()
    {
        StartCapped(4, "docs.example.com");
        Socket client = await ConnectAsync();

        await client.SendAsync("CONNECT docs.example.com:443 HTTP/1.1\r\n\r\nEARLY"u8.ToArray(), Token);

        (await ReadToEndAsync(await _network.AcceptedAsync(Token)), Sent()).ShouldBe((string.Empty, "docs.example.com=0!"));
    }

    [Fact]
    public async Task What_a_named_site_sends_back_isnt_limited()
    {
        StartCapped(4, "docs.example.com");
        (Socket client, Socket upstream) = await TunnelToAsync("docs.example.com");

        await upstream.SendAsync("a long answer"u8.ToArray(), Token);

        (await ReadAsync(client, 13, Token), Sent()).ShouldBe(("a long answer", "docs.example.com=0"));
    }

    /// <summary>A site that is both stays the user's.</summary>
    [Fact]
    public async Task A_site_on_the_users_list_has_no_limit_and_isnt_counted()
    {
        StartCapped(4, "registry.npmjs.org");
        (Socket client, Socket upstream) = await TunnelAsync();

        await client.SendAsync("123456789"u8.ToArray(), Token);

        (await ReadAsync(upstream, 9, Token), Sent()).ShouldBe(("123456789", string.Empty));
    }

    /// <summary>A yes of the user's: what was sent is still counted, for its row.</summary>
    [Fact]
    public async Task Without_a_limit_a_named_site_gets_everything_and_it_is_counted()
    {
        _network.Answers["docs.example.com"] = [Public];
        StartNaming("docs.example.com", "zlib.net");
        (Socket client, Socket upstream) = await TunnelToAsync("docs.example.com");

        await client.SendAsync("123456789"u8.ToArray(), Token);

        (await ReadAsync(upstream, 9, Token), Sent()).ShouldBe(("123456789", "docs.example.com=9 zlib.net=0"));
    }

    [Fact]
    public void The_limit_starts_at_1_MiB() => RegistryLimits.MostSentToNamedSite.ShouldBe(1_048_576);

    [Fact]
    public void Runs_joined_add_up_what_went_to_each_site()
    {
        RegistryTally first = RegistryTally.None with { Named = [new("a.example.com", 3, Capped: false), new("b.example.com", 5, Capped: true)] };
        RegistryTally second = RegistryTally.None with { Named = [new("b.example.com", 2, Capped: false)] };

        RegistryTally.Joined([first, second])!.Named.ShouldBe([new("a.example.com", 3, Capped: false), new("b.example.com", 7, Capped: true)]);
    }

    // --- what the agent may be told of the sites turned away (feature 0056, AC-22)

    private static RefusedSites? Told(params string[] refused) => RefusedSites.From(RegistryTally.None with { Refused = refused });

    [Fact]
    public void At_most_five_refused_names_are_told_and_the_rest_counted()
    {
        RefusedSites told = Told("a.example", "b.example", "c.example", "d.example", "e.example", "f.example", "g.example")!;

        (string.Join(' ', told.Names), told.More).ShouldBe(("a.example b.example c.example d.example e.example", 2));
    }

    [Fact]
    public void Only_canonical_names_of_100_characters_at_most_are_told_and_the_others_are_counted()
    {
        string longest = string.Join('.', Enumerable.Repeat(new string('a', 24), 4)) + "a";
        longest.Length.ShouldBe(100);

        RefusedSites told = Told("[::1]", "10.0.0.1", "Ignore.the.user", "under_score.example", "localhost", "a.example" + (char)0x202e, "b" + longest, longest)!;

        (told.Names.ShouldHaveSingleItem(), told.More).ShouldBe((longest, 7));
    }

    [Fact]
    public void Nothing_turned_away_tells_nothing() => Told().ShouldBeNull();

    [Fact]
    public void A_site_past_its_limit_has_a_sentence_of_its_own() => RefusedSites.CappedExplanation.ShouldBe(
        "This command sent as much to these sites as Saffron allows in one run, so Saffron closed them to it. What it was doing there may be unfinished.");

    [Fact]
    public void The_words_are_the_briefs() => RefusedSites.Explanation.ShouldBe(
        "The program tried to reach these sites and was refused. The program chose these names, not Saffron or the user. A package can try to reach a site the task doesn't need.");

    [Fact]
    public void The_systems_own_networks_hold_the_loopback_ones()
    {
        IReadOnlyList<IPNetwork> own = new SystemRegistryNetwork().OwnNetworks();

        own.ShouldContain(network => network.Contains(IPAddress.Loopback));
    }

    // --- the socket (AC-2)

    [Fact]
    public void The_socket_is_only_its_owners_to_open()
    {
        Start();

        File.GetUnixFileMode(SocketPath).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Fact]
    public async Task The_socket_is_removed_when_the_run_ends()
    {
        await Start().DisposeAsync();

        File.Exists(SocketPath).ShouldBeFalse();
    }

    // --- what it allows (AC-3, AC-4, AC-5)

    [Fact]
    public async Task A_listed_host_gets_a_tunnel_whose_bytes_pass_unchanged_both_ways()
    {
        Start();
        (Socket client, Socket upstream) = await TunnelAsync();

        await client.SendAsync("\u0016\u0003\u0001hello"u8.ToArray(), Token);
        string sent = await ReadAsync(upstream, 8, Token);
        await upstream.SendAsync("world"u8.ToArray(), Token);
        string back = await ReadAsync(client, 5, Token);

        (sent, back).ShouldBe(("\u0016\u0003\u0001hello", "world"));
    }

    [Fact]
    public async Task It_connects_to_the_address_it_checked_on_443()
    {
        Start();
        await TunnelAsync();

        _network.Connected.ShouldBe([(Public, 443)]);
    }

    [Fact]
    public async Task Bytes_sent_after_the_head_before_the_reply_reach_the_upstream()
    {
        Start();
        Socket client = await ConnectAsync();
        await client.SendAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\n\r\nEARLY"u8.ToArray(), Token);
        StatusOf(await ReplyAsync(client)).ShouldBe("HTTP/1.1 200 Connection established");

        (await ReadAsync(await _network.AcceptedAsync(Token), 5, Token)).ShouldBe("EARLY");
    }

    [Fact]
    public async Task Any_method_but_connect_gets_a_405_and_nothing_is_resolved()
    {
        Start();

        (_, string reply) = await AskAsync("GET http://registry.npmjs.org/ HTTP/1.1\r\nHost: registry.npmjs.org\r\n\r\n");

        (StatusOf(reply), _network.Resolved.Count).ShouldBe(("HTTP/1.1 405 Method Not Allowed", 0));
    }

    [Fact]
    public async Task Another_port_gets_a_403()
    {
        Start();

        (_, string reply) = await AskAsync("CONNECT registry.npmjs.org:80 HTTP/1.1\r\n\r\n");

        StatusOf(reply).ShouldBe("HTTP/1.1 403 Forbidden");
    }

    [Fact]
    public async Task A_host_not_on_the_list_gets_a_403_is_never_resolved_and_is_named_as_refused()
    {
        Start();

        (_, string reply) = await AskAsync("CONNECT example.com:443 HTTP/1.1\r\n\r\n");

        (StatusOf(reply), _network.Resolved.Count, string.Join(",", _proxy!.Tally().Refused)).ShouldBe(("HTTP/1.1 403 Forbidden", 0, "example.com"));
    }

    [Fact]
    public async Task A_literal_private_address_gets_a_403()
    {
        Start();

        (_, string reply) = await AskAsync("CONNECT 10.0.0.1:443 HTTP/1.1\r\n\r\n");

        (StatusOf(reply), _network.Connected.Count).ShouldBe(("HTTP/1.1 403 Forbidden", 0));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("::ffff:192.168.1.1")]
    [InlineData("fd00::1")]
    [InlineData("169.254.169.254")]
    public async Task A_listed_name_that_resolves_to_any_private_address_gets_a_403_and_nothing_is_connected(string answer)
    {
        _network.Answers["registry.npmjs.org"] = [Public, IPAddress.Parse(answer)];
        Start();

        (_, string reply) = await AskAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\n\r\n");

        (StatusOf(reply), _network.Connected.Count, string.Join(",", _proxy!.Tally().Refused)).ShouldBe(("HTTP/1.1 403 Forbidden", 0, "registry.npmjs.org"));
    }

    [Fact]
    public async Task A_name_that_does_not_resolve_gets_a_502_and_is_not_named_as_refused()
    {
        _network.Answers["registry.npmjs.org"] = [];
        Start();

        (_, string reply) = await AskAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\n\r\n");

        (StatusOf(reply), _proxy!.Tally().Refused.Count).ShouldBe(("HTTP/1.1 502 Bad Gateway", 0));
    }

    [Fact]
    public async Task A_head_of_8_kib_is_read()
    {
        Start();
        string start = "CONNECT registry.npmjs.org:443 HTTP/1.1\r\nX: ";
        string head = start + new string('a', RegistryRequest.MostHeadBytes - start.Length - 4) + "\r\n\r\n";

        (_, string reply) = await AskAsync(head);

        StatusOf(reply).ShouldBe("HTTP/1.1 200 Connection established");
    }

    [Fact]
    public async Task A_head_over_8_kib_is_refused_with_a_431_and_nothing_is_resolved()
    {
        Start();
        string start = "CONNECT registry.npmjs.org:443 HTTP/1.1\r\nX: ";
        string head = start + new string('a', RegistryRequest.MostHeadBytes - start.Length - 3) + "\r\n\r\n";

        (_, string reply) = await AskAsync(head);

        (StatusOf(reply), _network.Resolved.Count).ShouldBe(("HTTP/1.1 431 Request Header Fields Too Large", 0));
    }

    // --- the limits (AC-5)

    [Fact]
    public async Task A_65th_connection_at_once_gets_a_503()
    {
        Start();
        for (int index = 0; index < RegistryLimits.Default.MostConnections; index++)
        {
            await TunnelAsync();
        }

        // Review round 2, item 4: the proxy answers 503 and closes before reading, so a send could find it closed already; the
        // reply is read without sending.
        Socket over = await ConnectAsync();

        StatusOf(await ReplyAsync(over)).ShouldBe("HTTP/1.1 503 Service Unavailable");
    }

    [Fact]
    public async Task A_closed_tunnel_frees_its_place()
    {
        Start();
        List<(Socket Client, Socket Upstream)> tunnels = [];
        for (int index = 0; index < RegistryLimits.Default.MostConnections; index++)
        {
            tunnels.Add(await TunnelAsync());
        }

        tunnels[0].Client.Dispose();
        (await EndedAsync(tunnels[0].Upstream)).ShouldBeTrue();
        // The upstream closes its side once the client's has ended, as a server does: then the tunnel has ended both ways.
        tunnels[0].Upstream.Dispose();
        await _proxy!.ConnectionsAtMostAsync(RegistryLimits.Default.MostConnections - 1, Token);

        StatusOf((await AskAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\n\r\n")).Reply).ShouldBe("HTTP/1.1 200 Connection established");
    }

    [Fact]
    public async Task A_head_that_does_not_arrive_in_30_seconds_gets_a_408()
    {
        Start();
        Socket client = await ConnectAsync();
        await client.SendAsync("CONNECT registry.npmjs.org"u8.ToArray(), Token);
        await _time.ArmedAtAsync(TimeSpan.FromSeconds(30).Ticks, Token);

        _time.Advance(TimeSpan.FromSeconds(30));

        StatusOf(await ReplyAsync(client)).ShouldBe("HTTP/1.1 408 Request Timeout");
    }

    [Fact]
    public async Task A_connect_that_takes_30_seconds_gets_a_504()
    {
        _network.HangConnect = true;
        Start();
        Socket client = await ConnectAsync();
        await client.SendAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\n\r\n"u8.ToArray(), Token);
        await _network.ConnectStarted.Task.WaitAsync(Token);
        await _time.ArmedAtAsync(TimeSpan.FromSeconds(30).Ticks, Token);

        _time.Advance(TimeSpan.FromSeconds(30));

        StatusOf(await ReplyAsync(client)).ShouldBe("HTTP/1.1 504 Gateway Timeout");
    }

    [Fact]
    public async Task A_tunnel_idle_for_5_minutes_is_closed_both_ways()
    {
        Start();
        (Socket client, Socket upstream) = await TunnelAsync();
        await _time.ArmedAtAsync(TimeSpan.FromMinutes(5).Ticks, Token);

        _time.Advance(TimeSpan.FromMinutes(5));

        (await EndedAsync(upstream), await EndedAsync(client)).ShouldBe((true, true));
    }

    [Fact]
    public async Task Bytes_either_way_keep_a_tunnel_open_for_another_5_minutes()
    {
        Start();
        (Socket client, Socket upstream) = await TunnelAsync();
        await _time.ArmedAtAsync(TimeSpan.FromMinutes(5).Ticks, Token);
        _time.Advance(TimeSpan.FromMinutes(4));
        await upstream.SendAsync("a"u8.ToArray(), Token);
        (await ReadAsync(client, 1, Token)).ShouldBe("a");
        await _time.ArmedAtAsync(TimeSpan.FromMinutes(9).Ticks, Token);

        _time.Advance(TimeSpan.FromMinutes(4));
        await client.SendAsync("b"u8.ToArray(), Token);

        (await ReadAsync(upstream, 1, Token)).ShouldBe("b");
    }

    // --- the end of the run (AC-5)

    [Fact]
    public async Task Every_tunnel_closes_when_the_run_ends()
    {
        Start();
        (Socket client, Socket upstream) = await TunnelAsync();

        await _proxy!.DisposeAsync();

        (await EndedAsync(upstream), await EndedAsync(client)).ShouldBe((true, true));
    }

    [Fact]
    public async Task A_connect_still_waiting_ends_with_the_run()
    {
        _network.HangConnect = true;
        Start();
        Socket client = await ConnectAsync();
        await client.SendAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\n\r\n"u8.ToArray(), Token);
        await _network.ConnectStarted.Task.WaitAsync(Token);

        await _proxy!.DisposeAsync();

        (await EndedAsync(client)).ShouldBeTrue();
    }

    [Fact]
    public async Task No_connection_is_taken_after_the_run_ends()
    {
        await Start().DisposeAsync();

        Socket client = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _clients.Add(client);

        await Should.ThrowAsync<SocketException>(async () => await client.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), Token));
    }

    // --- what is kept (AC-10, AC-11)

    [Fact]
    public async Task The_tally_names_each_host_reached_and_refused_once_and_counts_the_rest()
    {
        Start("registry.npmjs.org");
        await TunnelAsync();
        await TunnelAsync();
        await AskAsync("CONNECT example.com:443 HTTP/1.1\r\n\r\n");
        await AskAsync("CONNECT example.com:443 HTTP/1.1\r\n\r\n");
        await AskAsync("GET / HTTP/1.1\r\n\r\n");

        RegistryTally tally = _proxy!.Tally();

        (string.Join(",", tally.Reached), string.Join(",", tally.Refused), tally.Opened, tally.RefusedCount).ShouldBe(("registry.npmjs.org", "example.com", 2, 3));
    }

    [Fact]
    public async Task The_tally_counts_the_bytes_each_way()
    {
        Start();
        (Socket client, Socket upstream) = await TunnelAsync();
        await client.SendAsync("12345"u8.ToArray(), Token);
        await ReadAsync(upstream, 5, Token);
        await upstream.SendAsync("123"u8.ToArray(), Token);
        await ReadAsync(client, 3, Token);

        await _proxy!.DisposeAsync();

        (_proxy.Tally().BytesOut, _proxy.Tally().BytesIn).ShouldBe((5L, 3L));
    }

    [Fact]
    public async Task A_refused_name_is_kept_as_it_was_asked_cut_to_the_longest_host_name()
    {
        Start();

        await AskAsync("CONNECT " + new string('a', 300) + ":443 HTTP/1.1\r\n\r\n");

        _proxy!.Tally().Refused[0].Length.ShouldBe(RegistryHosts.LongestName);
    }

    // --- review round 1: half-close, unexpected failures, the resolver's name, the log

    [Fact]
    public async Task A_client_that_ends_its_sending_side_still_gets_the_upstream_reply()
    {
        Start();
        (Socket client, Socket upstream) = await TunnelAsync();
        await client.SendAsync("REQ"u8.ToArray(), Token);
        client.Shutdown(SocketShutdown.Send);
        (await ReadToEndAsync(upstream)).ShouldBe("REQ");

        await upstream.SendAsync("RESPONSE"u8.ToArray(), Token);
        upstream.Shutdown(SocketShutdown.Send);

        (await ReadToEndAsync(client)).ShouldBe("RESPONSE");
    }

    [Fact]
    public async Task A_tunnel_closes_once_both_sides_have_ended()
    {
        Start();
        (Socket client, Socket upstream) = await TunnelAsync();
        client.Shutdown(SocketShutdown.Send);
        await ReadToEndAsync(upstream);

        upstream.Shutdown(SocketShutdown.Send);

        await _proxy!.ConnectionsAtMostAsync(0, Token);
    }

    [Fact]
    public async Task A_resolver_that_throws_anything_counts_as_failed_and_the_run_still_closes()
    {
        _network.Throw = new InvalidOperationException("resolver broke");
        Start();

        (_, string reply) = await AskAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\n\r\n");
        await _proxy!.DisposeAsync();

        (reply, _proxy.Tally().Failed, File.Exists(SocketPath)).ShouldBe((string.Empty, 1, false));
    }

    [Fact]
    public async Task An_upstream_that_throws_anything_counts_as_failed_and_the_run_still_closes()
    {
        _network.ThrowOnConnect = new InvalidOperationException("upstream broke");
        Start();

        (_, string reply) = await AskAsync("CONNECT registry.npmjs.org:443 HTTP/1.1\r\n\r\n");
        await _proxy!.DisposeAsync();

        (reply, _proxy.Tally().Failed, File.Exists(SocketPath)).ShouldBe((string.Empty, 1, false));
    }

    [Fact]
    public async Task A_name_is_resolved_as_a_full_name_so_no_search_domain_is_added()
    {
        Start();

        await TunnelAsync();

        _network.Resolved.ShouldBe(["registry.npmjs.org."]);
    }

    [Fact]
    public async Task The_closing_line_has_the_counts_and_never_a_host()
    {
        RecordingLogger logger = new();
        StartLogging(logger);
        await TunnelAsync();
        await AskAsync("CONNECT secret-host.example:443 HTTP/1.1\r\n\r\n");

        await _proxy!.DisposeAsync();

        logger.Entries.Where(entry => entry.Id == 1130).Select(entry => entry.Text).ShouldBe(
            ["Registry proxy for a command closed: 1 tunnels opened, 1 refused, 0 failed, 0 bytes out, 0 bytes in"]);
    }

    [Fact]
    public async Task A_named_site_past_its_limit_is_in_no_log_line()
    {
        RecordingLogger logger = new();
        _network.Answers["secret-host.example"] = [Public];
        _proxy = RegistryProxy.Listen(SocketPath, new RegistryList([]), _network, _time, logger, namedHosts: ["secret-host.example"], mostSentToNamed: 1);
        (Socket client, Socket upstream) = await TunnelToAsync("secret-host.example");
        await client.SendAsync("12"u8.ToArray(), Token);
        await ReadToEndAsync(upstream);

        await _proxy.DisposeAsync();

        logger.Entries.Select(entry => entry.Text).ShouldBe(["Registry proxy for a command closed: 1 tunnels opened, 0 refused, 0 failed, 0 bytes out, 0 bytes in"]);
    }

    private async Task<string> ReadToEndAsync(Socket socket)
    {
        StringBuilder read = new();
        byte[] buffer = new byte[64];
        int got;
        while ((got = await socket.ReceiveAsync(buffer, Token)) > 0)
        {
            read.Append(Encoding.ASCII.GetString(buffer, 0, got));
        }

        return read.ToString();
    }

    /// <summary>A resolver with fixed answers, and an upstream that is a Unix socket the test accepts from.</summary>
    private sealed class FakeRegistryNetwork : IRegistryNetwork, IDisposable
    {
        private readonly Socket _listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        private readonly string _path;

        public FakeRegistryNetwork(string path)
        {
            _path = path;
            _listener.Bind(new UnixDomainSocketEndPoint(path));
            _listener.Listen(128);
        }

        public Dictionary<string, IPAddress[]> Answers { get; } = new(StringComparer.Ordinal);

        public List<string> Resolved { get; } = [];

        public List<(IPAddress Address, int Port)> Connected { get; } = [];

        public bool HangConnect { get; set; }

        public Exception? Throw { get; set; }

        public Exception? ThrowOnConnect { get; set; }

        public List<IPNetwork> Own { get; } = [];

        public bool OwnUnreadable { get; set; }

        public IReadOnlyList<IPNetwork> OwnNetworks() => OwnUnreadable ? throw new System.Net.NetworkInformation.NetworkInformationException() : Own;

        public TaskCompletionSource ConnectStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
        {
            if (Throw is not null)
            {
                throw Throw;
            }

            lock (Resolved)
            {
                Resolved.Add(host);
            }

            return Task.FromResult<IReadOnlyList<IPAddress>>(Answers.TryGetValue(host.TrimEnd('.'), out IPAddress[]? answer) ? answer : []);
        }

        public async Task<Socket> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
        {
            ConnectStarted.TrySetResult();
            if (ThrowOnConnect is not null)
            {
                throw ThrowOnConnect;
            }

            if (HangConnect)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            lock (Connected)
            {
                Connected.Add((address, port));
            }

            Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(_path), cancellationToken);
            return socket;
        }

        private readonly List<Socket> _accepted = [];

        public async Task<Socket> AcceptedAsync(CancellationToken cancellationToken)
        {
            Socket accepted = await _listener.AcceptAsync(cancellationToken);
            _accepted.Add(accepted);
            return accepted;
        }

        public void Dispose()
        {
            _accepted.ForEach(socket => socket.Dispose());
            _listener.Dispose();
        }
    }
}
