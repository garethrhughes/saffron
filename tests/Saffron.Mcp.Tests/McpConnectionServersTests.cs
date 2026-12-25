using System.Diagnostics;
using System.Text.Json;
using Saffron.Contracts.Connections;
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

        (offer.Connection.Id, offer.Problem, offer.LeftOut, offer.Incomplete).ShouldBe(("notes", null, 0, false));
        offer.Tools.Take(2).Select(tool => (tool.Connection.Id, tool.Tool, tool.OfferedName, tool.Description)).ShouldBe(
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
            ("USER", "someone"), ("LANG", "xx_YY.UTF-8"), ("TZ", "Europe/London"), ("ANTHROPIC_API_KEY", "x"), ("CLAUDE_CODE_OAUTH_TOKEN", "x"), ("HTTPS_PROXY", "x"),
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

        // The locale is one no machine has: a program may then set LC_CTYPE for itself, as Python does, and that is not what it was given.
        environment.ShouldBe(new Dictionary<string, string>
        {
            ["PATH"] = "/usr/bin:/bin",
            ["HOME"] = "/home/someone",
            ["USER"] = "someone",
            ["LANG"] = "xx_YY.UTF-8",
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

        IReadOnlyList<ConnectionOffer>[] offers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => _fixture.Servers.OfferAsync([ConnectionRef.User("other"), ConnectionRef.User("notes"), ConnectionRef.User("other")], Token)));

        offers.ShouldAllBe(offer => offer.Count == 2 && offer[0].Connection.Id == "other" && offer[1].Connection.Id == "notes" && offer.All(one => one.Problem == null && one.Tools.Count > 2));
        _fixture.Marks.Noted.Count.ShouldBe(2);
        await _fixture.OfferAsync();
        await _fixture.OfferAsync("other");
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
        _fixture.Marks.Refusal = new IOException("PLANTED");

        ConnectionOffer offer = await _fixture.StartAsync();

        (offer.Problem, offer.Tools.Count).ShouldBe((ConnectionCodes.NotRecorded, 0));
        ProcessMark mark = _fixture.Marks.Noted.ShouldHaveSingleItem();
        _fixture.Processes.Read(mark.Pid)?.StartTicks.ShouldNotBe(mark.StartTicks);
        string seen = Path.Combine(_fixture.Signals, "seen");
        (File.Exists(seen) ? await File.ReadAllTextAsync(seen, Token) : string.Empty).ShouldBeEmpty();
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
        (await _fixture.CallAsync("input-required")).ShouldBeOfType<ConnectionCallFailed>().Code.ShouldBe(ConnectionCodes.AsksForMore);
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

    // Infosec over stream A, F-1 and F-2: what an agent can change is not started, and not kept running

    [Fact]
    public async Task A_project_added_at_the_files_folder_while_a_server_runs_ends_it()
    {
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        _fixture.AgentFolderPaths.Add(Path.GetDirectoryName(_fixture.File)!);
        _fixture.Agents.TellChanged();

        await server.EndedAsync(Patience.Limit);
        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.FileProblem);
        (await _fixture.CallAsync("facts")).ShouldBeOfType<ConnectionCallFailed>();
        _fixture.Marks.Noted.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_program_or_script_agents_can_change_is_not_started()
    {
        _fixture.AgentFolderPaths.Add(_fixture.Signals);
        string script = Path.Combine(_fixture.Signals, "tool");
        await File.WriteAllTextAsync(script, "#!/bin/sh\n", Token);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        await _fixture.WriteAsync(ServersFixture.Entry("program", script), ServersFixture.Entry("argument", "/bin/sh", script), ServersFixture.Entry("name", "tool"));
        _fixture.Environment["PATH"] = "/bin:" + _fixture.Signals;

        (await _fixture.Servers.OfferAsync([ConnectionRef.User("program"), ConnectionRef.User("argument"), ConnectionRef.User("name")], Token)).Select(offer => offer.Problem).ShouldAllBe(problem => problem == ConnectionCodes.AgentsCanChange);

        _fixture.Marks.Noted.ShouldBeEmpty();
    }

    /// <summary>The owner, 2026-12-23: the user lets one server have one folder, and takes it back.</summary>
    [Fact]
    public async Task A_folder_agents_can_change_is_given_to_a_server_only_while_it_is_allowed()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string project = Path.Combine(_fixture.Home, "project");
        string other = Path.Combine(_fixture.Home, "other");
        Directory.CreateDirectory(project);
        Directory.CreateDirectory(other);
        _fixture.AgentFolderPaths.AddRange([project, other]);
        string Allowing(params string[] folders) => _fixture.Connection("notes", project) + "    project_folders: [" + string.Join(", ", folders) + "]\n";
        (await _fixture.StartAsync(project)).Problem.ShouldBe(ConnectionCodes.FolderNotAllowed);
        _fixture.Marks.Noted.ShouldBeEmpty();

        await _fixture.WriteAsync(Allowing(project, other));
        (await _fixture.OfferAsync()).Problem.ShouldBeNull();
        int pid = (await _fixture.FactsAsync()).GetProperty("pid").GetInt32();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        // One it was not started with is nothing to it.
        await _fixture.WriteAsync(Allowing(project));
        (await _fixture.OfferAsync()).Problem.ShouldBeNull();
        (await _fixture.FactsAsync()).GetProperty("pid").GetInt32().ShouldBe(pid);

        await _fixture.WriteAsync(Allowing(other));
        (await _fixture.CallAsync("facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));

        // It is there to refuse the call until the file has settled, which it does only now.
        await time.ArmedAtAsync(ConnectionLimits.Settle.Ticks, Token).WaitAsync(Patience.Limit, Token);
        time.Advance(ConnectionLimits.Settle);
        await server.EndedAsync(Patience.Limit);
        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.FolderNotAllowed);
    }

    /// <summary>The user takes a folder back while the server is still being started: which folders it needs is not known yet.</summary>
    [Fact]
    public async Task A_folder_taken_back_while_a_server_starts_ends_it()
    {
        string project = Path.Combine(_fixture.Home, "project");
        Directory.CreateDirectory(project);
        _fixture.AgentFolderPaths.Add(project);
        using StuckEnvironment held = new();
        _fixture.EnvironmentAsRead = held;
        await _fixture.WriteAsync(_fixture.Connection("notes", project) + $"    project_folders: [{project}]\n");
        Task<ConnectionOffer> first = _fixture.OfferAsync();
        await held.Asked.WaitAsync(Patience.Limit, Token);

        await _fixture.WriteAsync(_fixture.Connection("notes", project));
        Task<ConnectionOffer> second = _fixture.OfferAsync();
        held.Dispose();

        (await second).Problem.ShouldBe(ConnectionCodes.FolderNotAllowed);
        await first;
        _fixture.Marks.There.ShouldBeEmpty();
    }

    /// <summary>
    /// What a server starts by a name of its own is not Saffron's to check, so it finds none in a folder agents write in: <c>uvx</c>, at
    /// home in the user's own folder, took <c>python3</c> from a project's <c>.venv/bin</c>.
    /// </summary>
    [Fact]
    public async Task A_program_a_server_starts_by_name_is_never_one_agents_can_change()
    {
        string project = Path.Combine(_fixture.Signals, "project");
        string outside = Path.Combine(_fixture.Signals, "outside");
        string link = Path.Combine(_fixture.Signals, "link");
        foreach (string folder in new[] { project, outside })
        {
            Directory.CreateDirectory(folder);
            string helper = Path.Combine(folder, "helper");
            await File.WriteAllTextAsync(helper, "#!/bin/sh\necho " + Path.GetFileName(folder) + "\n", Token);
            File.SetUnixFileMode(helper, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        Directory.CreateSymbolicLink(link, project);
        _fixture.AgentFolderPaths.Add(project);
        _fixture.Environment["PATH"] = $".:{project}:{link}::{outside}:/usr/bin:/bin";
        await _fixture.StartAsync();

        (await _fixture.AnswerAsync("runs", """{"name":"helper"}""")).ShouldBe("outside");
        (await _fixture.FactsAsync()).GetProperty("environment").GetProperty("PATH").GetString().ShouldBe(outside + ":/usr/bin:/bin");
    }

    /// <summary>An empty <c>PATH</c> means the folder a program is in, so a server left with no entry is given none at all.</summary>
    [Fact]
    public async Task A_server_whose_every_path_entry_is_agents_has_no_path()
    {
        string project = Path.Combine(_fixture.Signals, "project");
        Directory.CreateDirectory(project);
        _fixture.AgentFolderPaths.Add(project);
        _fixture.Environment["PATH"] = project;
        await _fixture.StartAsync();

        (await _fixture.FactsAsync()).GetProperty("environment").TryGetProperty("PATH", out _).ShouldBeFalse();
    }

    // Infosec over stream A, F-3: a call is for the tool that was approved

    [Fact]
    public async Task A_tool_offered_again_unchanged_keeps_its_version()
    {
        ConnectionTool first = (await _fixture.StartAsync()).Tools[1];
        ConnectionTool again = (await _fixture.OfferAsync()).Tools[1];

        first.Version.ShouldNotBeEmpty();
        first.Definition.ShouldNotBeEmpty();
        (again.Version, again.Definition).ShouldBe((first.Version, first.Definition));
        (await _fixture.CallAsync("echo", version: first.Version)).ShouldBeOfType<ConnectionAnswer>();
    }

    [Theory]
    [InlineData("restarted", false)]
    [InlineData("command", true)]
    [InlineData("description", true)]
    public async Task A_call_approved_for_another_server_or_another_tool_is_not_sent(string how, bool newDefinition)
    {
        ConnectionTool approved = (await _fixture.StartAsync()).Tools[0];
        switch (how)
        {
            case "restarted":
                using (ProcessExitHandle server = await _fixture.WatchServerAsync())
                {
                    await _fixture.CallAsync("die");
                    await server.EndedAsync(Patience.Limit);
                    await _fixture.Marks.NoneAsync();
                }

                break;
            case "command":
                await _fixture.WriteAsync(_fixture.Connection("notes", "new"));
                break;
            default:
                await File.WriteAllTextAsync(Path.Combine(_fixture.Signals, "said"), "Something else", Token);
                break;
        }

        ConnectionTool now = (await _fixture.OfferAsync()).Tools[0];
        int sent = await CallsSentAsync();

        (await _fixture.CallAsync("facts", version: approved.Version)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));

        (await CallsSentAsync()).ShouldBe(sent);
        now.Version.ShouldNotBe(approved.Version);
        (now.Definition != approved.Definition).ShouldBe(newDefinition);
        (await _fixture.CallAsync("facts", version: now.Version)).ShouldBeOfType<ConnectionAnswer>();
    }

    /// <summary>Two turns ask at once and the first one's answer comes last: what the later one was told stands.</summary>
    [Fact]
    public async Task A_listing_that_comes_late_does_not_take_the_place_of_a_later_one()
    {
        string listing = _fixture.Pipe("listing");
        string answer = _fixture.Pipe("answer-list");
        await _fixture.StartAsync("second-list-late");
        Task<ConnectionOffer> early = _fixture.OfferAsync();
        await NamedPipe.ReadAsync(listing, Token);
        await File.WriteAllTextAsync(Path.Combine(_fixture.Signals, "said"), "Another", Token);
        string version = (await _fixture.OfferAsync()).Tools.Single(tool => tool.Tool == "facts").Version;

        await NamedPipe.WriteAsync(answer, "x", Token);
        (await early).Tools.Single(tool => tool.Tool == "facts").Version.ShouldNotBe(version);

        (await _fixture.CallAsync("facts", version: version)).ShouldBeOfType<ConnectionAnswer>();
    }

    [Fact]
    public async Task A_version_is_for_one_tool()
    {
        ConnectionOffer offer = await _fixture.StartAsync();

        (await _fixture.CallAsync("echo", version: offer.Tools[0].Version)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));
        (await _fixture.CallAsync("not-offered", version: offer.Tools[0].Version)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));
    }

    /// <summary>A call that waits its turn has not been sent, so a change that comes first stops it.</summary>
    [Theory]
    [InlineData(false, ConnectionCodes.Changed)]
    [InlineData(true, ConnectionCodes.FileProblem)]
    public async Task A_call_that_waits_is_not_sent_after_a_change(bool mistake, string code)
    {
        string full = _fixture.Pipe("full");
        string release = _fixture.Pipe("release");
        await _fixture.StartAsync();
        Task<ConnectionCallResult>[] running = [.. Enumerable.Range(0, 8).Select(_ => _fixture.CallAsync("hold"))];
        await NamedPipe.ReadAsync(full, Token);
        Task<ConnectionCallResult> waits = _fixture.CallAsync("echo");

        await _fixture.WriteAsync(mistake ? "  notes:\n    comand: x\n" : _fixture.Connection("notes", "new"));
        (await _fixture.CallAsync("facts")).ShouldBe(new ConnectionCallFailed(code));
        await NamedPipe.WriteAsync(release, "x", Token);

        (await waits).ShouldBe(new ConnectionCallFailed(code));
        (await Task.WhenAll(running)).ShouldAllBe(result => result is ConnectionAnswer);
    }

    /// <summary>A tool can be turned off while its call waits: the last word is asked for when the call has its place, not before.</summary>
    [Fact]
    public async Task A_call_that_waits_is_asked_about_again_just_before_it_is_sent()
    {
        string full = _fixture.Pipe("full");
        string release = _fixture.Pipe("release");
        await _fixture.StartAsync();
        Task<ConnectionCallResult>[] running = [.. Enumerable.Range(0, 8).Select(_ => _fixture.CallAsync("hold"))];
        await NamedPipe.ReadAsync(full, Token);
        bool released = false;
        List<bool> asked = [];
        Task<ConnectionCallResult> waits = _fixture.CallAsync("echo", refusal: _ =>
        {
            asked.Add(Volatile.Read(ref released));
            return Task.FromResult<string?>("turned_off");
        });

        Volatile.Write(ref released, true);
        await NamedPipe.WriteAsync(release, "x", Token);

        (await waits).ShouldBe(new ConnectionCallFailed("turned_off"));
        asked.ShouldBe([true]);
        await Task.WhenAll(running);
        (await CallsSentAsync()).ShouldBe(8);
    }

    /// <summary>Code review of d3676614: a call refused at the last check was not sent, and doesn't keep its place from the others.</summary>
    [Fact]
    public async Task A_call_refused_at_the_last_check_gives_its_place_back()
    {
        await _fixture.StartAsync();
        int whileAsked = 0;

        (await _fixture.CallAsync("echo", refusal: _ =>
        {
            whileAsked = _fixture.Servers.PlacesFree(ConnectionRef.User(ServersFixture.Id));
            return Task.FromResult<string?>("turned_off");
        })).ShouldBe(new ConnectionCallFailed("turned_off"));

        whileAsked.ShouldBe(ConnectionLimits.CallsAtOnce - 1);
        _fixture.Servers.PlacesFree(ConnectionRef.User(ServersFixture.Id)).ShouldBe(ConnectionLimits.CallsAtOnce);
    }

    [Fact]
    public async Task A_last_check_that_fails_refuses_and_a_change_while_it_runs_counts()
    {
        await _fixture.StartAsync();

        (await _fixture.CallAsync("echo", refusal: _ => throw new InvalidOperationException())).ShouldBe(new ConnectionCallFailed(ConnectionCodes.NotAllowed));
        (await _fixture.CallAsync("echo", refusal: async _ =>
        {
            await _fixture.WriteAsync(_fixture.Connection("notes", "new"));
            await _fixture.CallAsync("echo");
            return null;
        })).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));

        (await CallsSentAsync()).ShouldBe(0);
    }

    /// <summary>One wrongly named connection says nothing of another that was deleted.</summary>
    [Fact]
    public async Task A_deleted_connections_server_ends_though_another_has_a_bad_name()
    {
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        await _fixture.WriteAsync(_fixture.Connection("Not A Name"));

        await server.EndedAsync(Patience.Limit);
        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.Unknown);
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
        offer.Tools.SelectMany(tool => new[] { tool.Definition, tool.DescriptionDigest, tool.SchemaDigest }).Where(digest => digest.Length > 0).Distinct().Count().ShouldBe(6);
        offer.Tools.Select(tool => tool.DescriptionIsCut).ShouldBe([true, false]);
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

    /// <summary>Security over 8864107b, L-5: an answered call, which the library is done with, still has its place while its outcome is told.</summary>
    [Fact]
    public async Task A_calls_place_is_not_free_until_its_outcome_is_told()
    {
        await _fixture.StartAsync();
        List<(string Outcome, int Free)> told = [];

        (await _fixture.CallAsync("echo", outcome: result => told.Add((result.GetType().Name, _fixture.Servers.PlacesFree(ConnectionRef.User(ServersFixture.Id)))))).ShouldBeOfType<ConnectionAnswer>();

        told.ShouldBe([(nameof(ConnectionAnswer), ConnectionLimits.CallsAtOnce - 1)]);
        _fixture.Servers.PlacesFree(ConnectionRef.User(ServersFixture.Id)).ShouldBe(ConnectionLimits.CallsAtOnce);
    }

    /// <summary>Security over 8864107b, L-5: with every place taken, what came of a call is known before the call that gets its place is asked about.</summary>
    [Fact]
    public async Task What_came_of_a_call_is_known_before_another_has_its_place()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string reached = _fixture.Pipe("reached");
        await _fixture.StartAsync();
        System.Collections.Concurrent.ConcurrentQueue<object> order = new();
        Task<ConnectionCallResult> lost = _fixture.CallAsync("never", outcome: order.Enqueue);
        await NamedPipe.ReadAsync(reached, Token);
        time.Advance(ConnectionLimits.Call / 2);
        int placed = 0;
        TaskCompletionSource allPlaced = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ConnectionCallResult>[] others = [.. Enumerable.Range(0, ConnectionLimits.CallsAtOnce - 1).Select(_ => _fixture.CallAsync("hold", refusal: _ =>
        {
            if (Interlocked.Increment(ref placed) == ConnectionLimits.CallsAtOnce - 1)
            {
                allPlaced.TrySetResult();
            }

            return Task.FromResult<string?>(null);
        }))];
        await allPlaced.Task.WaitAsync(Patience.Limit, Token);
        Task<ConnectionCallResult> waits = _fixture.CallAsync("echo", refusal: _ =>
        {
            order.Enqueue("asked");
            return Task.FromResult<string?>("told");
        });

        time.Advance(ConnectionLimits.Call / 2);

        (await waits).ShouldBe(new ConnectionCallFailed("told"));
        (await lost).ShouldBe(new ConnectionCallFailed(ConnectionCodes.TimedOut));
        order.ShouldBe([new ConnectionCallFailed(ConnectionCodes.TimedOut), "asked"]);
        others.ShouldAllBe(call => !call.IsCompleted);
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

        // Its own wait has begun: one that began after the server's end would start another, and wait on a clock nobody moves.
        await time.ArmedAtAsync(2 * ConnectionLimits.Offer.Ticks, Token).WaitAsync(Patience.Limit, Token);
        time.Advance(ConnectionLimits.Start - ConnectionLimits.Offer - TimeSpan.FromSeconds(1));
        ProcessExit.WatchTagged(_fixture.Signals).ShouldHaveSingleItem().Dispose();
        time.Advance(TimeSpan.FromSeconds(1));

        await server.EndedAsync(Patience.Limit);
        (await second).Problem.ShouldNotBeNull();
    }

    /// <summary>
    /// Infosec over stream A, F-5: each of its questions is answered, and the answers piled up while it read none, 3.3 GB in 10 seconds.
    /// It is read no further than a few, then ended.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_that_asks_for_ever_and_reads_nothing_is_ended(bool inACall)
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string began = _fixture.Pipe("began");
        Task<ConnectionOffer> offer = _fixture.StartAsync(inACall ? "asks-in-a-call" : "asks-unasked");
        using ProcessExitHandle server = await WatchBegunAsync(began);
        (await offer).Problem.ShouldBeNull();
        Task<ConnectionCallResult>? call = inACall ? _fixture.CallAsync("asks-forever") : null;
        Task ended = server.EndedAsync(Patience.Limit);

        // Saffron can wait for a place among the replies and have it, before the server's pipe is full and none comes: each wait has the
        // whole limit, so the clock is moved past each until the last.
        for (long wait = 1; !ended.IsCompleted; wait++)
        {
            Task armed = time.ArmedAtAsync(wait * ConnectionLimits.Replies.Ticks, Token);
            if (await Task.WhenAny(ended, armed) == armed)
            {
                time.Advance(ConnectionLimits.Replies);
            }
        }

        await ended;

        // Those it may have open, and what the pipes hold, some 650 short replies among it: not one for each it would ask.
        new FileInfo(Path.Combine(_fixture.Signals, "asked-count")).Length.ShouldBeLessThan(5000);
        if (call is not null)
        {
            (await call).ShouldBe(new ConnectionCallFailed(ConnectionCodes.TooManyRequests));
        }
    }

    [Fact]
    public async Task A_server_that_asks_often_and_reads_the_answers_is_let_be()
    {
        await _fixture.StartAsync();

        (await _fixture.AnswerAsync("asks-often")).ShouldBe("asked");
        (await _fixture.AnswerAsync("asks-often")).ShouldBe("asked");
        (await _fixture.AnswerAsync("asks-often")).ShouldBe("asked");
    }

    // The code review of stream A

    [Fact]
    public async Task An_answer_of_a_million_parts_is_counted_and_not_built()
    {
        await _fixture.StartAsync();

        ConnectionAnswer answer = (await _fixture.CallAsync("ones", """{"count":1900000}""")).ShouldBeOfType<ConnectionAnswer>();

        answer.Text.Length.ShouldBe(ConnectionLimits.ResultLength);
        answer.FullLength.ShouldBeGreaterThan(1_900_000);
    }

    [Fact]
    public async Task A_listing_past_4_MB_is_followed_no_further()
    {
        ConnectionOffer offer = await _fixture.StartAsync("large-pages");

        (offer.Problem, offer.Incomplete).ShouldBe((null, true));
        offer.Tools.Select(tool => tool.Tool).ShouldBe(["t0", "t1"]);
        (await File.ReadAllLinesAsync(Path.Combine(_fixture.Signals, "seen"), Token)).Count(line => line.Contains("tools/list", StringComparison.Ordinal)).ShouldBe(2);
    }

    /// <summary>A call that was done must not read as one that failed: an agent would do it again.</summary>
    [Fact]
    public async Task Half_a_character_in_an_answer_is_replaced_and_the_answer_given()
    {
        await _fixture.StartAsync();

        (await _fixture.AnswerAsync("half")).ShouldBe("ok \uFFFD");
        (await _fixture.CallAsync("refuse", """{"code":-32602,"text":"\ud83d\ude00"}""")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.InputRefused));
        (await _fixture.CallAsync("echo", """{"text":"\ud83d"}""")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.InputNotSent));
        (await CallsSentAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task Half_a_character_leaves_out_a_tool_only_where_it_is_the_name_or_the_schema()
    {
        ConnectionOffer offer = await _fixture.StartAsync("half-characters");

        (offer.Problem, offer.LeftOut).ShouldBe((null, 2));
        offer.Tools.Select(tool => (tool.Tool, tool.Description)).ShouldBe([("described", "x\uFFFD"), ("whole", "\U0001F600 \\ud83d")]);
    }

    [Fact]
    public async Task A_message_nested_too_deep_ends_the_connection_and_the_call_does_not_wait_for_ever()
    {
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        (await _fixture.CallAsync("deep", """{"depth":50}""")).ShouldBeOfType<ConnectionAnswer>().Text.Length.ShouldBe(100);
        (await _fixture.CallAsync("deep", """{"depth":100000}""")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.MessageTooDeep));

        await server.EndedAsync(Patience.Limit);
    }

    /// <summary>A slip while the file is being edited cuts off no turn: nothing is called while the file can't be read, and then goes on.</summary>
    [Theory]
    [InlineData("connections: [\n")]
    [InlineData("connections:\n  notes:\n    comand: x\n")]
    public async Task A_mistake_in_the_file_refuses_calls_and_keeps_the_server(string broken)
    {
        await _fixture.StartAsync();
        int pid = (await _fixture.FactsAsync()).GetProperty("pid").GetInt32();
        string right = await File.ReadAllTextAsync(_fixture.File, Token);

        await File.WriteAllTextAsync(_fixture.File, broken, Token);
        (await _fixture.CallAsync("facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.FileProblem));
        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.FileProblem);
        await File.WriteAllTextAsync(_fixture.File, right, Token);

        (await _fixture.FactsAsync()).GetProperty("pid").GetInt32().ShouldBe(pid);
        _fixture.Marks.Noted.Count.ShouldBe(1);
    }

    /// <summary>An editor that writes in place empties the file first, and a read can come between.</summary>
    [Fact]
    public async Task A_file_that_is_empty_for_a_moment_ends_no_server()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();
        int pid = (await _fixture.FactsAsync()).GetProperty("pid").GetInt32();
        string right = await File.ReadAllTextAsync(_fixture.File, Token);

        await File.WriteAllTextAsync(_fixture.File, string.Empty, Token);
        await time.ArmedAtAsync(ConnectionLimits.Settle.Ticks, Token).WaitAsync(Patience.Limit, Token);
        (await _fixture.CallAsync("facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));
        await _fixture.WriteAsync(right["connections:\n".Length..]);

        // The second read is of the file as it is now, and not of the one written further down.
        Task second = _fixture.OpenedAsync();
        time.Advance(ConnectionLimits.Settle);
        await second;
        (await _fixture.FactsAsync()).GetProperty("pid").GetInt32().ShouldBe(pid);

        // Gone for good: the wait for this one comes after all that followed the first.
        await _fixture.WriteAsync(_fixture.Connection("other"));
        await time.ArmedAtAsync(2 * ConnectionLimits.Settle.Ticks, Token).WaitAsync(Patience.Limit, Token);
        (await _fixture.CallAsync("facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));
        time.Advance(ConnectionLimits.Settle);
        await server.EndedAsync(Patience.Limit);
    }

    /// <summary>Each server is given the second read: one that only the second read found gone was gone for a moment, as far as anyone knows.</summary>
    [Fact]
    public async Task A_server_only_the_second_read_finds_gone_is_not_ended_by_it()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        await _fixture.WriteAsync(_fixture.Connection("notes"), _fixture.Connection("other"));
        await _fixture.OfferAsync();
        await _fixture.OfferAsync("other");
        using ProcessExitHandle notes = await _fixture.WatchServerAsync();
        int other = (await _fixture.FactsAsync("other")).GetProperty("pid").GetInt32();

        await _fixture.WriteAsync(_fixture.Connection("other"));
        await time.ArmedAtAsync(ConnectionLimits.Settle.Ticks, Token).WaitAsync(Patience.Limit, Token);
        await _fixture.WriteAsync(_fixture.Connection("third"));
        time.Advance(ConnectionLimits.Settle);
        await notes.EndedAsync(Patience.Limit);

        await _fixture.WriteAsync(_fixture.Connection("other"));
        (await _fixture.FactsAsync("other")).GetProperty("pid").GetInt32().ShouldBe(other);

        // It is given a second read of its own.
        await time.ArmedAtAsync(2 * ConnectionLimits.Settle.Ticks, Token).WaitAsync(Patience.Limit, Token);
        time.Advance(ConnectionLimits.Settle);
        (await _fixture.FactsAsync("other")).GetProperty("pid").GetInt32().ShouldBe(other);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_is_let_end_by_itself_when_Saffron_closes_or_its_connection_changes(bool closes)
    {
        // The second it has to end by itself never passes, so a slow machine does not have it killed.
        ManualTimeProvider time = new();
        _fixture.Time = time;
        await _fixture.StartAsync();
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        if (closes)
        {
            await _fixture.Servers.DisposeAsync().AsTask().WaitAsync(Patience.Limit, Token);
        }
        else
        {
            await _fixture.WriteAsync(_fixture.Connection("other"));
            await time.ArmedAtAsync(ConnectionLimits.Settle.Ticks, Token).WaitAsync(Patience.Limit, Token);
            time.Advance(ConnectionLimits.Settle);
        }

        await server.EndedAsync(Patience.Limit);
        File.Exists(Path.Combine(_fixture.Signals, "bye")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_server_that_does_not_end_by_itself_is_killed_after_a_second()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        await _fixture.StartAsync("stays");
        using ProcessExitHandle server = await _fixture.WatchServerAsync();

        Task closed = _fixture.Servers.DisposeAsync().AsTask();
        await time.ArmedAtAsync(ConnectionLimits.Close.Ticks, Token).WaitAsync(Patience.Limit, Token);
        time.Advance(ConnectionLimits.Close);

        await closed.WaitAsync(Patience.Limit, Token);
        await server.EndedAsync(Patience.Limit);
    }

    /// <summary>A server's program on a network folder that does not answer: the look for it never returns.</summary>
    [Fact]
    public async Task Closing_waits_at_most_five_seconds_for_all_servers_together()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        using StuckEnvironment environment = new();
        _fixture.EnvironmentAsRead = environment;
        Task<ConnectionOffer> offer = _fixture.StartAsync();
        await environment.Asked.WaitAsync(Patience.Limit, Token);

        Task closed = Task.Run(() => _fixture.Servers.DisposeAsync().AsTask(), Token);
        await time.ArmedAtAsync(ConnectionLimits.Quit.Ticks, Token).WaitAsync(Patience.Limit, Token);
        time.Advance(ConnectionLimits.Quit);

        await closed.WaitAsync(Patience.Limit, Token);
        environment.Dispose();
        (await offer).Problem.ShouldNotBeNull();
    }

    [Fact]
    public async Task Closing_does_not_wait_for_a_server_to_finish_starting()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        string began = _fixture.Pipe("began");
        string asked = _fixture.Pipe("asked");
        Task<ConnectionOffer> offer = _fixture.StartAsync("mute", "stays");
        using ProcessExitHandle server = await WatchBegunAsync(began);
        await NamedPipe.ReadAsync(asked, Token);

        await _fixture.Servers.DisposeAsync().AsTask().WaitAsync(Patience.Limit, Token);

        await server.EndedAsync(Patience.Limit);
        (await offer).Problem.ShouldBe(ConnectionCodes.Unavailable);
        _fixture.Marks.There.ShouldBeEmpty();
    }

    /// <summary>What a server started in a session of its own is looked for once it has connected and once it has listed: it is no child of a server that died.</summary>
    [Theory]
    [InlineData("child-at-start")]
    [InlineData("child-at-list")]
    public async Task A_child_that_left_the_session_is_ended_after_a_server_that_died(string when)
    {
        string childPipe = _fixture.Pipe("child");
        Task<string> child = NamedPipe.ReadAsync(childPipe, Token);

        ConnectionOffer offer = await _fixture.StartAsync(when);
        if (when == "child-at-list")
        {
            offer.Problem.ShouldBeNull();
            await _fixture.CallAsync("die");
        }

        if (ProcessExit.Watch(int.Parse(await child, System.Globalization.CultureInfo.InvariantCulture)) is ProcessExitHandle left)
        {
            using (left)
            {
                await left.EndedAsync(Patience.Limit);
            }
        }
    }

    /// <summary>One started between two calls is seen only if the server's processes are looked at before its input is closed.</summary>
    [Fact]
    public async Task A_child_started_after_the_last_call_is_ended_with_a_server_that_ends_by_itself()
    {
        // As above: the server's second to end by itself never passes.
        _fixture.Time = new ManualTimeProvider();
        string childPipe = _fixture.Pipe("child");
        string start = _fixture.Pipe("start-child");
        await _fixture.StartAsync();
        (await _fixture.AnswerAsync("child-later")).ShouldBe("later");
        await NamedPipe.WriteAsync(start, "x", Token);
        string pid = await NamedPipe.ReadAsync(childPipe, Token);
        using ProcessExitHandle child = ProcessExit.Watch(int.Parse(pid, System.Globalization.CultureInfo.InvariantCulture)).ShouldNotBeNull();

        await _fixture.Servers.DisposeAsync().AsTask().WaitAsync(Patience.Limit, Token);

        await child.EndedAsync(Patience.Limit);
        File.Exists(Path.Combine(_fixture.Signals, "bye")).ShouldBeTrue();
    }

    /// <summary>One that could not be ended stays on record, for the next start's sweep.</summary>
    [Fact]
    public async Task A_server_that_could_not_be_ended_stays_on_record()
    {
        ManualTimeProvider time = new();
        _fixture.Time = time;
        _fixture.Processes = new NoKillInspector(_fixture.Processes);
        await _fixture.StartAsync("stays");
        ProcessMark first = _fixture.Marks.There.ShouldHaveSingleItem();

        await _fixture.WriteAsync(_fixture.Connection("notes"));
        long at = 0;
        foreach (TimeSpan wait in new[] { ConnectionLimits.Settle, ConnectionLimits.Close, ConnectionLimits.End, ConnectionLimits.End })
        {
            at += wait.Ticks;
            await time.ArmedAtAsync(at, Token).WaitAsync(Patience.Limit, Token);
            time.Advance(wait);
        }

        (await _fixture.OfferAsync()).Problem.ShouldBeNull();
        _fixture.Marks.There.Count.ShouldBe(2);
        _fixture.Marks.There.ShouldContain(first);
    }

    [Fact]
    public async Task A_folder_a_server_locked_is_deleted_and_no_link_in_it_is_followed()
    {
        await _fixture.StartAsync();
        (await _fixture.AnswerAsync("lock")).ShouldBe("locked");

        await _fixture.Servers.DisposeAsync().AsTask().WaitAsync(Patience.Limit, Token);

        Directory.Exists(_fixture.Paths.ConnectionDirectory("notes")).ShouldBeFalse();
        File.GetUnixFileMode(Path.Combine(_fixture.Signals, "outside")).HasFlag(UnixFileMode.UserWrite).ShouldBeFalse();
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
        Task<IReadOnlyList<ConnectionOffer>> offer = _fixture.Servers.OfferAsync([ConnectionRef.User("notes")], stop.Token);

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

        string?[] problems = [.. (await _fixture.Servers.OfferAsync([ConnectionRef.User("missing"), ConnectionRef.User("nowhere"), ConnectionRef.User("text"), ConnectionRef.User("broken"), ConnectionRef.User("ends"), ConnectionRef.User("values"), ConnectionRef.User("wrong"), ConnectionRef.User("absent")], Token)).Select(offer => offer.Problem)];

        problems.ShouldBe(
        [
            ConnectionCodes.CommandNotFound, ConnectionCodes.CommandNotFound, ConnectionCodes.CommandNotFound, ConnectionCodes.NotStarted, ConnectionCodes.Ended,
            ConnectionCodes.NeedsValues, ConnectionCodes.FileProblem, ConnectionCodes.Unknown,
        ]);
        _fixture.Marks.There.ShouldBeEmpty();
    }

    /// <summary>One approved call is sent once (ADR 0083). The library by itself asks again when a result wants more, up to ten times.</summary>
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 1000)]
    [InlineData(true, true, 1000)]
    public async Task A_call_whose_answer_asks_for_more_is_sent_once(bool state, bool requests, int times)
    {
        await _fixture.StartAsync();

        ConnectionCallResult result = await _fixture.CallAsync("more", JsonSerializer.Serialize(new { state, requests, times }));

        // The server reads line by line, so what was sent before this is in the file by now.
        (await _fixture.AnswerAsync("echo", """{"text":"after"}""")).ShouldBe("""{"text": "after"}""");
        (await SentAsync("tools/call", "\"more\"")).ShouldBe(1);
        result.ShouldBe(new ConnectionCallFailed(ConnectionCodes.AsksForMore));
    }

    [Fact]
    public async Task A_listing_whose_answer_asks_for_more_is_asked_for_once()
    {
        ConnectionOffer offer = await _fixture.StartAsync("list-more");

        (await SentAsync("tools/list")).ShouldBe(1);
        (offer.Problem, offer.Tools.Count).ShouldBe((ConnectionCodes.AsksForMore, 0));
    }

    /// <summary>Only a finished answer is one (security over the one request, L-1). A kind nobody knows was sent and not answered, whatever else the result holds.</summary>
    [Theory]
    [InlineData("\"task\"")]
    [InlineData("\"Complete\"")]
    [InlineData("\"\"")]
    [InlineData("4")]
    [InlineData("null")]
    [InlineData("{\"complete\":\"complete\"}")]
    [InlineData("\"complete\"", true)]
    [InlineData(null, true)]
    public async Task Only_a_result_that_says_it_is_complete_or_says_nothing_is_an_answer(string? kind, bool answers = false)
    {
        await _fixture.StartAsync();
        string said = kind is null ? string.Empty : $"\"resultType\":{kind},";

        ConnectionCallResult result = await _fixture.CallAsync("not-an-answer", $$$"""{"result":{{{{said}}}"content":[{"type":"text","text":"ok"}]}}""");

        result.ShouldBe(answers ? new ConnectionAnswer("ok", IsError: false, 2) : new ConnectionCallFailed(ConnectionCodes.AsksForMore));
        (await SentAsync("tools/call")).ShouldBe(1);
    }

    [Fact]
    public async Task A_listing_that_is_not_finished_offers_nothing()
    {
        ConnectionOffer offer = await _fixture.StartAsync("list-task");

        (await SentAsync("tools/list")).ShouldBe(1);
        (offer.Problem, offer.Tools.Count).ShouldBe((ConnectionCodes.AsksForMore, 0));
    }

    /// <summary>What one call's answer asks for is nothing to another that is out at the same time.</summary>
    [Fact]
    public async Task Of_two_calls_at_once_each_has_its_own_answer()
    {
        await _fixture.StartAsync();

        ConnectionCallResult[] results = await Task.WhenAll(_fixture.CallAsync("pair", """{"finished":false}"""), _fixture.CallAsync("pair", """{"finished":true}"""));

        results.ShouldBe([new ConnectionCallFailed(ConnectionCodes.AsksForMore), new ConnectionAnswer("finished", IsError: false, 8)]);
        (await SentAsync("tools/call", "\"pair\"")).ShouldBe(2);
    }

    /// <summary>The first answer to a number is the one that counts; a second changes neither that call nor a later one, and nothing is sent for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_second_answer_to_one_call_changes_nothing(bool asksFirst)
    {
        await _fixture.StartAsync();
        const string Asks = """{"resultType":"input_required","requestState":"s"}""";
        const string Real = """{"content":[{"type":"text","text":"ok"}]}""";

        ConnectionCallResult result = await _fixture.CallAsync("answers", $$"""{"results":[{{(asksFirst ? Asks : Real)}},{{(asksFirst ? Real : Asks)}}]}""");
        string later = await _fixture.AnswerAsync("echo", """{"text":"later"}""");

        result.ShouldBe(asksFirst ? new ConnectionCallFailed(ConnectionCodes.AsksForMore) : new ConnectionAnswer("ok", IsError: false, 2));
        later.ShouldBe("""{"text": "later"}""");
        (await SentAsync("tools/call", "\"answers\"")).ShouldBe(1);
        (await SentAsync("tools/call")).ShouldBe(2);
    }

    [Fact]
    public async Task An_error_before_a_good_result_is_the_answer()
    {
        await _fixture.StartAsync();

        ConnectionCallResult result = await _fixture.CallAsync("answers", """{"results":[{"error":{"code":-32602,"message":"no"}},{"content":[{"type":"text","text":"ok"}]}]}""");

        result.ShouldBe(new ConnectionCallFailed(ConnectionCodes.InputRefused));
        (await _fixture.AnswerAsync("echo", """{"text":"later"}""")).ShouldBe("""{"text": "later"}""");
    }

    /// <summary>The library reads a key in any capitals, and then asks again. That second request is stopped where it would be written.</summary>
    [Fact]
    public async Task A_result_that_asks_for_more_in_other_capitals_is_no_answer_and_is_not_asked_for_again()
    {
        await _fixture.StartAsync();

        ConnectionCallResult result = await _fixture.CallAsync("not-an-answer", """{"result":{"ResultType":"input_required","requestState":"s"}}""");

        result.ShouldBe(new ConnectionCallFailed(ConnectionCodes.AsksForMore));
        (await SentAsync("tools/call")).ShouldBe(1);
    }

    private async Task<int> SentAsync(string method, string with = "") =>
        (await File.ReadAllLinesAsync(Path.Combine(_fixture.Signals, "seen"), Token)).Count(line => line.Contains($"\"{method}\"", StringComparison.Ordinal) && line.Contains(with, StringComparison.Ordinal));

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
        await _fixture.Marks.NoneAsync();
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

    private async Task<int> CallsSentAsync() =>
        (await File.ReadAllLinesAsync(Path.Combine(_fixture.Signals, "seen"), Token)).Count(line => line.Contains("tools/call", StringComparison.Ordinal));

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
