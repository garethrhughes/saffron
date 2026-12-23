using System.Diagnostics;
using System.Text.Json;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>
/// Feature 0039, AC-12 to AC-16, AC-18 and AC-20: a connection's server as a real process, against the test server. Each wait is on a pipe the server writes,
/// a process's own end, or an answer; time limits run on a clock the test moves (ADR 0056).
/// </summary>
public sealed class McpConnectionServersTests : IAsyncDisposable
{
    private readonly ServersFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task An_offer_starts_the_server_and_gives_its_tools_as_the_agent_will_see_them()
    {
        ConnectionOffer offer = await _fixture.StartAsync();

        (offer.Id, offer.Problem, offer.LeftOut, offer.Incomplete).ShouldBe(("notes", null, 0, false));
        offer.Tools.Select(tool => (tool.Connection, tool.Tool, tool.OfferedName, tool.Description)).ShouldBe(
            [("notes", "facts", "notes__facts", "What the server runs with"), ("notes", "echo", "notes__echo", "Gives back")]);
        offer.Tools[1].InputSchema.GetProperty("properties").GetProperty("text").GetProperty("type").GetString().ShouldBe("string");
        (await _fixture.AnswerAsync("echo", """{"text":"grüße \"x\"","n":1.50}""")).ShouldBe("""{"text": "grüße \"x\"", "n": 1.5}""");
    }

    // AC-12

    [Fact]
    public async Task The_server_has_a_session_an_empty_folder_and_an_environment_of_its_own()
    {
        foreach ((string name, string value) in new[]
        {
            ("USER", "someone"), ("LANG", "en_GB.UTF-8"), ("TZ", "Europe/London"), ("ANTHROPIC_API_KEY", "x"), ("CLAUDE_CODE_OAUTH_TOKEN", "x"), ("HTTPS_PROXY", "x"),
            ("SAFFRON_BRIDGE_SOCKET", "x"), ("SSH_AUTH_SOCK", "x"), ("DBUS_SESSION_BUS_ADDRESS", "x"), ("LD_PRELOAD", ""),
        })
        {
            _fixture.Environment[name] = value;
        }

        string folder = _fixture.Paths.ConnectionDirectory("notes");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "left"), "x", Token);

        await _fixture.StartAsync("a b", "$HOME", "");
        JsonElement facts = await _fixture.FactsAsync();

        Dictionary<string, string> environment = facts.GetProperty("environment").Deserialize<Dictionary<string, string>>()!;

        // Python adds LC_CTYPE itself when it finds the C locale; with LANG given it does not.
        environment.ShouldBe(new Dictionary<string, string>
        {
            ["PATH"] = "/usr/bin:/bin",
            ["HOME"] = "/home/someone",
            ["USER"] = "someone",
            ["LANG"] = "en_GB.UTF-8",
            ["TZ"] = "Europe/London",
        }, ignoreOrder: true);
        facts.GetProperty("folder").GetString().ShouldBe(folder);
        facts.GetProperty("files").GetArrayLength().ShouldBe(0);
        File.GetUnixFileMode(folder).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        int pid = facts.GetProperty("pid").GetInt32();
        (facts.GetProperty("session").GetInt32(), facts.GetProperty("group").GetInt32()).ShouldBe((pid, pid));
        facts.GetProperty("arguments").Deserialize<string[]>().ShouldBe(["a b", "$HOME", ""]);
    }

    [Fact]
    public async Task Threads_share_one_process_a_connection_and_two_connections_have_two()
    {
        await _fixture.WriteAsync(_fixture.Connection("notes"), _fixture.Connection("other"));

        IReadOnlyList<ConnectionOffer>[] offers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => _fixture.Servers.OfferAsync(["other", "notes", "other"], Token)));

        offers.ShouldAllBe(offer => offer.Count == 2 && offer[0].Id == "other" && offer[1].Id == "notes" && offer.All(one => one.Problem == null && one.Tools.Count == 2));
        _fixture.Marks.Noted.Count.ShouldBe(2);
        int first = (await _fixture.FactsAsync()).GetProperty("pid").GetInt32();
        (await _fixture.FactsAsync()).GetProperty("pid").GetInt32().ShouldBe(first);
        (await _fixture.FactsAsync("other")).GetProperty("pid").GetInt32().ShouldNotBe(first);
    }

    // AC-13

    [Fact]
    public async Task The_process_is_on_record_while_it_runs_and_closing_leaves_nothing_of_it()
    {
        await _fixture.StartAsync("holds-output", "stays");
        using ProcessExitHandle server = await _fixture.WatchServerAsync();
        int pid = (await _fixture.FactsAsync()).GetProperty("pid").GetInt32();
        ProcessMark mark = _fixture.Marks.There.ShouldHaveSingleItem();
        (mark.Pid, mark.SessionId, mark.StartTicks, mark.BootId).ShouldBe((pid, pid, _fixture.Processes.Read(pid)!.StartTicks, _fixture.Processes.BootId!));

        // One in the server's session, and one that left it but was seen as a child of the server.
        using ProcessExitHandle inside = await ChildAsync(ownSession: false);
        using ProcessExitHandle outside = await ChildAsync(ownSession: true);

        await _fixture.Servers.DisposeAsync().AsTask().WaitAsync(Patience.Limit, Token);

        await ProcessExit.WhenAllEndedAsync([server, inside, outside], Patience.Limit);
        _fixture.Marks.There.ShouldBeEmpty();
        Directory.Exists(_fixture.Paths.ConnectionDirectory("notes")).ShouldBeFalse();
        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.Unavailable);
        (await _fixture.CallAsync("facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.NotRunning));
        _fixture.Marks.Noted.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_server_that_dies_ends_its_calls_and_its_children_and_only_the_next_turn_starts_another()
    {
        string childPipe = _fixture.Pipe("child");
        string reached = _fixture.Pipe("reached");
        await _fixture.StartAsync("children");
        using ProcessExitHandle server = await _fixture.WatchServerAsync();
        Task<ConnectionCallResult> waiting = _fixture.CallAsync("never");
        await NamedPipe.ReadAsync(reached, Token);
        Task<string> child = NamedPipe.ReadAsync(childPipe, Token);

        ConnectionCallResult died = await _fixture.CallAsync("die");

        died.ShouldBe(new ConnectionCallFailed(ConnectionCodes.Ended));
        (await waiting).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Ended));
        await server.EndedAsync(Patience.Limit);
        if (ProcessExit.Watch(int.Parse(await child, System.Globalization.CultureInfo.InvariantCulture)) is ProcessExitHandle left)
        {
            using (left)
            {
                await left.EndedAsync(Patience.Limit);
            }
        }

        ((await _fixture.CallAsync("facts")).ShouldBeOfType<ConnectionCallFailed>().Code is ConnectionCodes.NotRunning or ConnectionCodes.Ended).ShouldBeTrue();
        _fixture.Marks.Noted.Count.ShouldBe(1);

        (await _fixture.OfferAsync()).Problem.ShouldBeNull();
        _fixture.Marks.Noted.Count.ShouldBe(2);
        (await _fixture.AnswerAsync("echo")).ShouldBe("{}");
    }

    [Fact]
    public async Task A_server_that_closes_its_output_is_ended()
    {
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        (await _fixture.CallAsync("close-output")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Ended));

        await server.EndedAsync(Patience.Limit);
    }

    /// <summary>A process the start-up sweep would not find is not kept, and hears nothing from Saffron.</summary>
    [Fact]
    public async Task A_server_that_cannot_be_put_on_record_is_ended_before_it_is_sent_anything()
    {
        string began = _fixture.Pipe("began");
        _fixture.Marks.Refusal = new IOException("PLANTED");
        Task<string> server = NamedPipe.ReadAsync(began, Token);

        ConnectionOffer offer = await _fixture.StartAsync();

        (offer.Problem, offer.Tools.Count).ShouldBe((ConnectionCodes.NotRecorded, 0));
        ProcessMark mark = _fixture.Marks.Noted.ShouldHaveSingleItem();
        _fixture.Processes.Read(mark.Pid)?.StartTicks.ShouldNotBe(mark.StartTicks);
        string seen = Path.Combine(_fixture.Signals, "seen");
        (File.Exists(seen) ? await File.ReadAllTextAsync(seen, Token) : string.Empty).ShouldBeEmpty();

        // It may have been ended before it opened the pipe: open the other end, so the read above does not wait for one that never comes.
        await using FileStream open = new(began, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        await open.DisposeAsync();
        await server;
    }

    [Fact]
    public async Task Where_processes_cannot_be_read_no_server_is_kept()
    {
        _fixture.Processes = new FakeProcessInspector();

        (await _fixture.StartAsync()).Problem.ShouldBe(ConnectionCodes.NotRecorded);

        _fixture.Marks.Noted.ShouldBeEmpty();
        ProcessExit.WatchTagged(_fixture.Signals).ShouldBeEmpty();
    }

    /// <summary>
    /// Saffron killed outright: the test runs itself again as a second process, which starts a server and is killed. The system ends the
    /// server; the sweep of the next start, for what the server had started, is <c>ConnectionServersTests</c>'s in the engine's tests.
    /// </summary>
    [Fact]
    public async Task A_server_ends_when_Saffron_is_killed()
    {
        string began = _fixture.Pipe("began");
        await _fixture.WriteAsync(_fixture.Connection("notes", "stays"));
        ProcessStartInfo info = new(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
        {
            info.ArgumentList.Add(typeof(McpConnectionServersTests).Assembly.Location);
        }

        foreach (string argument in new[] { "-explicit", "only", "-class", typeof(CrashingHost).FullName! })
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment[CrashingHost.HomeVariable] = _fixture.Home;
        info.Environment[CrashingHost.DataVariable] = _fixture.Paths.DataDirectory;
        foreach (string name in info.Environment.Keys.Where(name => name.StartsWith("TESTINGPLATFORM", StringComparison.Ordinal) || name.StartsWith("DOTNET_TEST", StringComparison.Ordinal)).ToList())
        {
            info.Environment.Remove(name);
        }

        using Process host = Process.Start(info)!;
        Task<string> output = host.StandardOutput.ReadToEndAsync(Token);
        Task<string> errors = host.StandardError.ReadToEndAsync(Token);
        try
        {
            Task<string> pid = NamedPipe.ReadAsync(began, Token);
            Task first = await Task.WhenAny(pid, host.WaitForExitAsync(Token));
            (first == pid).ShouldBeTrue(first == pid ? string.Empty : await output + await errors);
            using ProcessExitHandle server = ProcessExit.Watch(int.Parse(await pid, System.Globalization.CultureInfo.InvariantCulture)).ShouldNotBeNull();

            host.Kill();

            await server.EndedAsync(Patience.Limit);
        }
        finally
        {
            host.Kill();
        }
    }

    // AC-14

    [Fact]
    public async Task What_it_writes_to_its_error_output_never_stops_it()
    {
        await _fixture.StartAsync();

        (await _fixture.AnswerAsync("errors", """{"text":"e","times":3000000}""")).ShouldBe("written");
    }

    [Fact]
    public async Task Its_requests_for_the_model_the_user_or_the_folders_are_refused()
    {
        await _fixture.StartAsync();

        using JsonDocument asked = JsonDocument.Parse(await _fixture.AnswerAsync("asks"));

        asked.RootElement.EnumerateObject().Select(answer => (answer.Name, answer.Value.GetProperty("code").GetInt32())).ShouldBe(
            [("sampling/createMessage", -32601), ("elicitation/create", -32601), ("roots/list", -32601)]);
        (await _fixture.CallAsync("input-required")).ShouldBeOfType<ConnectionCallFailed>().Code.ShouldBe(ConnectionCodes.ServerError);
        string first = (await File.ReadAllLinesAsync(Path.Combine(_fixture.Signals, "seen"), Token)).Single(line => line.Contains("\"initialize\"", StringComparison.Ordinal));
        using JsonDocument initialize = JsonDocument.Parse(first);
        initialize.RootElement.GetProperty("params").GetProperty("capabilities").EnumerateObject().ShouldBeEmpty();
    }

    // AC-15

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_changed_or_removed_connection_ends_its_server_without_a_turn(bool changed)
    {
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        await _fixture.WriteAsync(changed ? _fixture.Connection("notes", "new") : _fixture.Connection("another"));

        await server.EndedAsync(Patience.Limit);
        ConnectionOffer next = await _fixture.OfferAsync();
        next.Problem.ShouldBe(changed ? null : ConnectionCodes.Unknown);
        if (changed)
        {
            (await _fixture.FactsAsync()).GetProperty("arguments")[0].GetString().ShouldBe("new");
        }
    }

    [Fact]
    public async Task A_call_that_runs_is_let_finish_before_the_changed_connections_server_ends()
    {
        string full = _fixture.Pipe("full");
        string release = _fixture.Pipe("release");
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();
        Task<ConnectionCallResult>[] running = [.. Enumerable.Range(0, 8).Select(_ => _fixture.CallAsync("hold"))];
        await NamedPipe.ReadAsync(full, Token);

        await _fixture.WriteAsync(_fixture.Connection("notes", "new"));

        (await _fixture.CallAsync("facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));
        Task<ConnectionOffer> next = _fixture.OfferAsync();
        await NamedPipe.WriteAsync(release, "x", Token);
        (await Task.WhenAll(running)).ShouldAllBe(result => result is ConnectionAnswer && ((ConnectionAnswer)result).Text == "held");
        await server.EndedAsync(Patience.Limit);
        (await next).Problem.ShouldBeNull();
        (await _fixture.FactsAsync()).GetProperty("arguments")[0].GetString().ShouldBe("new");
    }

    /// <summary>The switches and the agents are read at each call by who decides it; the process is not theirs to end.</summary>
    [Fact]
    public async Task A_change_of_switches_or_agents_leaves_the_server_running()
    {
        await _fixture.StartAsync();
        int pid = (await _fixture.FactsAsync()).GetProperty("pid").GetInt32();

        await _fixture.WriteAsync(_fixture.Connection("notes") + "    tools:\n      facts: allow\n    agents: [assistant]\n");

        (await _fixture.OfferAsync()).Problem.ShouldBeNull();
        (await _fixture.FactsAsync()).GetProperty("pid").GetInt32().ShouldBe(pid);
    }

    // AC-16

    [Fact]
    public async Task A_message_past_4_MB_ends_the_connection_and_one_within_it_does_not()
    {
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        ConnectionAnswer within = (await _fixture.CallAsync("big", """{"length":4000000}""")).ShouldBeOfType<ConnectionAnswer>();
        (within.Text.Length, within.FullLength).ShouldBe((30_000, 4_000_000));

        (await _fixture.CallAsync("big", """{"length":4200000}""")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.MessageTooLarge));
        await server.EndedAsync(Patience.Limit);
    }

    [Fact]
    public async Task Notifications_and_lines_that_are_not_messages_do_not_end_it()
    {
        await _fixture.StartAsync();

        (await _fixture.AnswerAsync("flood", """{"count":5000}""")).ShouldBe("flooded");
        (await _fixture.AnswerAsync("garbage")).ShouldBe("after garbage");
    }

    [Theory]
    [InlineData("endless", 100, 0, true)]
    [InlineData("endless-empty", 0, 0, true)]
    [InlineData("many", 100, 30, false)]
    public async Task At_most_100_tools_are_taken_and_a_list_without_end_is_not_followed(string word, int tools, int leftOut, bool incomplete)
    {
        ConnectionOffer offer = await _fixture.StartAsync(word);

        (offer.Problem, offer.Tools.Count, offer.LeftOut, offer.Incomplete).ShouldBe((null, tools, leftOut, incomplete));
        (await File.ReadAllLinesAsync(Path.Combine(_fixture.Signals, "seen"), Token)).Count(line => line.Contains("tools/list", StringComparison.Ordinal))
            .ShouldBe(incomplete ? 100 : 1);
    }

    [Fact]
    public async Task A_tool_that_is_wrong_or_too_large_is_left_out_and_the_others_are_offered()
    {
        ConnectionOffer offer = await _fixture.StartAsync("odd");

        (offer.Problem, offer.LeftOut).ShouldBe((null, 11));
        offer.Tools.Select(tool => tool.Tool).ShouldBe(["good", "send.mail"]);
        offer.Tools[0].Description.ShouldBe(new string('d', 4096));
        offer.Tools[0].InputSchema.GetRawText().ShouldBe("""{"type":"object","properties":{"q":{"type":"string"}}}""");
        offer.Tools[1].OfferedName.ShouldBe(ConnectionToolNames.For("notes", "send.mail"));
    }

    [Fact]
    public async Task A_listing_that_is_not_one_is_the_servers_error()
    {
        ConnectionOffer offer = await _fixture.StartAsync("not-a-list");

        (offer.Problem, offer.Tools.Count).ShouldBe((ConnectionCodes.ServerError, 0));
    }

    [Fact]
    public async Task Eight_calls_run_at_once_and_the_ninth_waits_its_turn()
    {
        string full = _fixture.Pipe("full");
        string release = _fixture.Pipe("release");
        await _fixture.StartAsync();

        Task<ConnectionCallResult>[] calls = [.. Enumerable.Range(0, 20).Select(_ => _fixture.CallAsync("hold"))];
        await NamedPipe.ReadAsync(full, Token);
        await NamedPipe.WriteAsync(release, "x", Token);

        (await Task.WhenAll(calls)).ShouldAllBe(result => result is ConnectionAnswer);
        (await _fixture.AnswerAsync("most")).ShouldBe("8");
    }

    [Fact]
    public async Task A_call_past_ten_minutes_is_given_up_and_the_server_is_told()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string reached = _fixture.Pipe("reached");
        string cancelled = _fixture.Pipe("cancelled");
        await _fixture.StartAsync();
        Task<ConnectionCallResult> call = _fixture.CallAsync("never");
        await NamedPipe.ReadAsync(reached, Token);

        time.Advance(ConnectionLimits.Call - TimeSpan.FromSeconds(1));
        call.IsCompleted.ShouldBeFalse();
        time.Advance(TimeSpan.FromSeconds(1));

        (await call).ShouldBe(new ConnectionCallFailed(ConnectionCodes.TimedOut));
        (await NamedPipe.ReadAsync(cancelled, Token)).ShouldBe(await RequestIdOfAsync("never"));
        (await _fixture.AnswerAsync("echo")).ShouldBe("{}");
    }

    [Fact]
    public async Task A_server_that_does_not_list_its_tools_is_ended_and_the_turn_goes_on_without_it()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string listing = _fixture.Pipe("listing");
        string began = _fixture.Pipe("began");
        Task<ConnectionOffer> offered = _fixture.StartAsync("no-list");
        using ProcessExitHandle server = await WatchBegunAsync(began);
        await NamedPipe.ReadAsync(listing, Token);

        time.Advance(ConnectionLimits.Offer);

        ConnectionOffer offer = await offered;
        (offer.Problem is ConnectionCodes.Late or ConnectionCodes.NoAnswer, offer.Tools.Count).ShouldBe((true, 0));
        await server.EndedAsync(Patience.Limit);
    }

    /// <summary>Another thread's call is not cut off because the server is too busy with it to list.</summary>
    [Fact]
    public async Task A_server_that_is_busy_with_a_call_is_not_ended_for_not_listing()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string full = _fixture.Pipe("full");
        string release = _fixture.Pipe("release");
        (await _fixture.StartAsync("no-list")).Problem.ShouldBeNull();
        Task<ConnectionCallResult>[] calls = [.. Enumerable.Range(0, 8).Select(_ => _fixture.CallAsync("hold"))];
        await NamedPipe.ReadAsync(full, Token);
        string listing = _fixture.Pipe("listing");
        Task<ConnectionOffer> second = _fixture.OfferAsync();
        await NamedPipe.ReadAsync(listing, Token);

        time.Advance(ConnectionLimits.Offer);
        (await second).Problem.ShouldNotBeNull();
        await NamedPipe.WriteAsync(release, "x", Token);

        (await Task.WhenAll(calls)).ShouldAllBe(result => result is ConnectionAnswer);
    }

    [Fact]
    public async Task A_server_slow_to_start_is_left_out_of_that_turn_and_ready_for_a_later_one()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string go = _fixture.Pipe("go");
        await _fixture.WriteAsync(_fixture.Connection("notes", "slow"));
        Task<ConnectionOffer> first = _fixture.OfferAsync();
        await time.ArmedAtAsync(ConnectionLimits.Start.Ticks, Token).WaitAsync(Patience.Limit, Token);

        time.Advance(ConnectionLimits.Offer);
        (await first).Problem.ShouldBe(ConnectionCodes.Late);
        await NamedPipe.WriteAsync(go, "x", Token);

        (await _fixture.OfferAsync()).Problem.ShouldBeNull();
        _fixture.Marks.Noted.Count.ShouldBe(1);
    }

    /// <summary>As some older servers do: the newest protocol's first question is dropped, and the client asks the older way after 5 seconds.</summary>
    [Fact]
    public async Task An_older_server_that_drops_the_newest_question_is_ready_within_the_turns_wait()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string asked = _fixture.Pipe("asked");
        Task<ConnectionOffer> offer = _fixture.StartAsync("silent");
        await NamedPipe.ReadAsync(asked, Token);

        time.Advance(TimeSpan.FromSeconds(5));

        (await offer).Problem.ShouldBeNull();
    }

    [Fact]
    public async Task A_server_that_never_answers_is_ended_after_a_minute()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string began = _fixture.Pipe("began");
        string asked = _fixture.Pipe("asked");
        Task<ConnectionOffer> first = _fixture.StartAsync("mute");
        using ProcessExitHandle server = await WatchBegunAsync(began);
        await NamedPipe.ReadAsync(asked, Token);

        time.Advance(ConnectionLimits.Offer);
        (await first).Problem.ShouldBe(ConnectionCodes.Late);
        Task<ConnectionOffer> second = _fixture.OfferAsync();
        time.Advance(ConnectionLimits.Start - ConnectionLimits.Offer - TimeSpan.FromSeconds(1));
        ProcessExit.WatchTagged(_fixture.Signals).ShouldHaveSingleItem().Dispose();
        time.Advance(TimeSpan.FromSeconds(1));

        await server.EndedAsync(Patience.Limit);
        (await second).Problem.ShouldNotBeNull();
    }

    // AC-18

    [Fact]
    public async Task Cancelling_a_call_returns_at_once_and_tells_the_server()
    {
        string reached = _fixture.Pipe("reached");
        string cancelled = _fixture.Pipe("cancelled");
        await _fixture.StartAsync();
        using CancellationTokenSource stop = new();
        Task<ConnectionCallResult> call = _fixture.CallAsync("never", cancellation: stop.Token);
        await NamedPipe.ReadAsync(reached, Token);

        await stop.CancelAsync();

        (await call).ShouldBe(new ConnectionCallCancelled());
        (await NamedPipe.ReadAsync(cancelled, Token)).ShouldBe(await RequestIdOfAsync("never"));
        (await _fixture.CallAsync("facts", cancellation: stop.Token)).ShouldBe(new ConnectionCallCancelled());
        (await _fixture.AnswerAsync("echo")).ShouldBe("{}");
    }

    /// <summary>A server that reads nothing more, with more to be written than a pipe holds.</summary>
    [Fact]
    public async Task A_server_that_stops_reading_holds_neither_a_cancel_nor_the_end()
    {
        string reached = _fixture.Pipe("reached");
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();
        using CancellationTokenSource stop = new();
        Task<ConnectionCallResult> deaf = _fixture.CallAsync("deaf", cancellation: stop.Token);
        await NamedPipe.ReadAsync(reached, Token);
        Task<ConnectionCallResult> large = _fixture.CallAsync("echo", $$"""{"text":"{{new string('x', 1_000_000)}}"}""", stop.Token);

        await stop.CancelAsync();

        (await deaf).ShouldBe(new ConnectionCallCancelled());
        (await large).ShouldBe(new ConnectionCallCancelled());
        await _fixture.Servers.DisposeAsync().AsTask().WaitAsync(Patience.Limit, Token);
        await server.EndedAsync(Patience.Limit);
    }

    [Fact]
    public async Task Stopping_a_turn_that_waits_for_its_connections_stops_the_wait()
    {
        string go = _fixture.Pipe("go");
        string began = _fixture.Pipe("began");
        await _fixture.WriteAsync(_fixture.Connection("notes", "slow"));
        using CancellationTokenSource stop = new();
        Task<IReadOnlyList<ConnectionOffer>> offer = _fixture.Servers.OfferAsync(["notes"], stop.Token);

        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => offer.WaitAsync(Patience.Limit, Token));

        // The slow server, if it was started, waits at its pipe: end both ends of the test's part in it.
        await _fixture.Servers.DisposeAsync();
        File.Delete(go);
        File.Delete(began);
    }

    // What cannot run, and what a server refuses

    [Fact]
    public async Task A_connection_that_cannot_run_says_which_way()
    {
        string text = Path.Combine(_fixture.Signals, "text");
        await File.WriteAllTextAsync(text, "not a program", Token);
        string broken = Path.Combine(_fixture.Signals, "broken");
        await File.WriteAllTextAsync(broken, "not a program", Token);
        File.SetUnixFileMode(broken, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        await _fixture.WriteAsync(
            ServersFixture.Entry("missing", "/no/such/program"), ServersFixture.Entry("nowhere", "no-such-program"), ServersFixture.Entry("text", text),
            ServersFixture.Entry("broken", broken), ServersFixture.Entry("ends", "true"),
            _fixture.Connection("values") + "    env: [API_KEY]\n", "  wrong:\n    args: []\n");

        string?[] problems = [.. (await _fixture.Servers.OfferAsync(["missing", "nowhere", "text", "broken", "ends", "values", "wrong", "absent"], Token)).Select(offer => offer.Problem)];

        problems.ShouldBe(
        [
            ConnectionCodes.CommandNotFound, ConnectionCodes.CommandNotFound, ConnectionCodes.CommandNotFound, ConnectionCodes.NotStarted, ConnectionCodes.Ended,
            ConnectionCodes.NeedsValues, ConnectionCodes.FileProblem, ConnectionCodes.Unknown,
        ]);
        _fixture.Marks.There.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_error_of_the_servers_is_a_code_and_never_its_text()
    {
        await _fixture.StartAsync();

        (await _fixture.CallAsync("refuse", """{"code":-32602,"text":"PLANTED"}""")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.InputRefused));
        (await _fixture.CallAsync("refuse", """{"code":-32000,"text":"PLANTED"}""")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.ServerError));
        (await _fixture.CallAsync("not-an-answer", """{"result":"PLANTED"}""")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.ServerError));
        (await _fixture.CallAsync("fail", """{"text":"no such note"}""")).ShouldBe(new ConnectionAnswer("no such note", IsError: true, 12));
        (await _fixture.AnswerAsync("echo")).ShouldBe("{}");
    }

    [Fact]
    public async Task An_input_that_is_not_an_object_or_too_large_is_not_sent()
    {
        await _fixture.StartAsync();

        (await _fixture.CallAsync("echo", "[1]")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.InputNotSent));
        (await _fixture.CallAsync("echo", $$"""{"text":"{{new string('x', ConnectionLimits.MessageBytes)}}"}""")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.InputNotSent));

        (await File.ReadAllTextAsync(Path.Combine(_fixture.Signals, "seen"), Token)).ShouldNotContain("tools/call");
    }

    [Fact]
    public async Task A_call_starts_no_server()
    {
        await _fixture.WriteAsync(_fixture.Connection("notes"));

        (await _fixture.CallAsync("echo")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.NotRunning));

        _fixture.Marks.Noted.ShouldBeEmpty();
    }

    // AC-20

    [Fact]
    public async Task No_log_has_an_id_a_name_an_input_a_result_a_command_or_an_error_text()
    {
        const string Mark = "plantedmark";
        await _fixture.WriteAsync(_fixture.Connection(Mark, Mark + "argument"), ServersFixture.Entry(Mark + "2", "/no/" + Mark));

        (await _fixture.OfferAsync(Mark)).Problem.ShouldBeNull();
        (await _fixture.OfferAsync(Mark + "2")).Problem.ShouldBe(ConnectionCodes.CommandNotFound);
        (await _fixture.AnswerAsync("echo", $$"""{"{{Mark}}":"{{Mark}}"}""", Mark)).ShouldContain(Mark);
        await _fixture.CallAsync("errors", $$"""{"text":"{{Mark}}","times":3}""", id: Mark);
        await _fixture.CallAsync("refuse", $$"""{"code":-32000,"text":"{{Mark}}"}""", id: Mark);
        await _fixture.CallAsync("fail", $$"""{"text":"{{Mark}}"}""", id: Mark);
        await _fixture.CallAsync("garbage", id: Mark);
        await _fixture.CallAsync(Mark, id: "no" + Mark);
        await _fixture.CallAsync("die", id: Mark);
        _fixture.Marks.Refusal = new IOException(Mark);
        (await _fixture.OfferAsync(Mark)).Problem.ShouldBe(ConnectionCodes.NotRecorded);
        await _fixture.Servers.DisposeAsync();

        foreach (string log in new[] { _fixture.Log.All, _fixture.LogFiles() })
        {
            log.ShouldContain("tool_error", customMessage: "the log was written");
            log.ShouldContain(ConnectionCodes.CommandNotFound);
            log.ShouldNotContain(Mark, Case.Insensitive);
            log.ShouldNotContain("python", Case.Insensitive);
            log.ShouldNotContain("echo", Case.Insensitive);
            log.ShouldNotContain(_fixture.Signals);
        }
    }

    private async Task<ProcessExitHandle> ChildAsync(bool ownSession)
    {
        string pid = await _fixture.AnswerAsync("child", ownSession ? """{"session":true}""" : """{"session":false}""");
        return ProcessExit.Watch(int.Parse(pid, System.Globalization.CultureInfo.InvariantCulture)).ShouldNotBeNull();
    }

    private static async Task<ProcessExitHandle> WatchBegunAsync(string began) =>
        ProcessExit.Watch(int.Parse(await NamedPipe.ReadAsync(began, Token), System.Globalization.CultureInfo.InvariantCulture)).ShouldNotBeNull();

    /// <summary>The id the call of <paramref name="tool"/> was sent under, as Python writes it.</summary>
    private async Task<string> RequestIdOfAsync(string tool)
    {
        string line = (await File.ReadAllLinesAsync(Path.Combine(_fixture.Signals, "seen"), Token))
            .Single(line => line.Contains("tools/call", StringComparison.Ordinal) && line.Contains($"\"{tool}\"", StringComparison.Ordinal));
        using JsonDocument call = JsonDocument.Parse(line);
        return call.RootElement.GetProperty("id").ToString();
    }
}
