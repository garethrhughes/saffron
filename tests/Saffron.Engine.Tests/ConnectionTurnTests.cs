using System.Text.Json;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Bridge;
using Saffron.Core.Connections;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0039, stream B: which turns are offered a connection's tools, what a turn says it goes without, and which calls
/// are the turn's (<see cref="ConnectionCallTests"/> has what becomes of them). The servers are a fake; <see cref="ConnectionRealServerTests"/> has a real one.
/// </summary>
public sealed class ConnectionTurnTests : IAsyncDisposable
{
    private const string Mark = "mark-3b90";
    private const string Done = """{"summary":"Done"}""";

    private readonly EngineFixture _fixture = new();
    private readonly List<CommandReply> _replies = [];
    private readonly FakeConnectionServers _servers = new();
    private string _projectId = string.Empty;

    public ConnectionTurnTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.SaffronRoot = Path.Combine(_fixture.Root, "defaults");
        _fixture.ConnectionServers = _ => _servers;
        Directory.CreateDirectory(HomeRoot);
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "plain", "  summary: { type: text }\n");
        WorkflowFiles.Agent(_fixture.SaffronRoot, "shipped", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    private string Project => Path.Combine(_fixture.Root, "projects", "app");

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync()
    {
        // A wait nothing else would end: the test is red then, and its clean-up must not hang.
        _servers.Hold?.TrySetResult();
        return _fixture.DisposeAsync();
    }

    // --- who has a connection

    /// <summary>AC-1: the file's <c>agents</c> name each with its root, and a server is asked for only when the agent whose turn it is was given it.</summary>
    [Fact]
    public async Task Each_agent_is_offered_the_connections_that_name_it_and_no_other_is_asked_for()
    {
        Connections(("one", "[assistant]"), ("two", "[home:reviewer]"), ("three", "[saffron:shipped, assistant]"), ("four", "[]"));
        await StartAsync();

        await RunAsync(FakeTurn.Reply("Hi."));
        await RunAsync(FakeTurn.Returning(Done), "reviewer");
        await RunAsync(FakeTurn.Returning(Done), "shipped");
        await RunAsync(FakeTurn.Returning(Done), "plain");

        Offered().ShouldBe(["one__find,three__find", "two__find", "three__find", ""]);
        _servers.Asked.ShouldBe(["one,three", "two", "three"]);
    }

    /// <summary>ADR 0083, point 5: a repository cannot take a connection by naming an agent of its own as one of the user's or Saffron's.</summary>
    [Theory]
    [InlineData("reviewer")]
    [InlineData("shipped")]
    public async Task A_projects_agent_of_the_same_name_has_none(string name)
    {
        Connections(("one", "[home:reviewer, saffron:shipped, assistant]"));
        await StartAsync();
        await RunAsync(FakeTurn.Returning(Done), name);
        WorkflowFiles.Agent(Path.Combine(Project, AppIdentity.ProjectFolderName), name, "  summary: { type: text }\n");

        await RunAsync(FakeTurn.Returning(Done), name);

        Offered().ShouldBe(["one__find", ""]);
    }

    [Fact]
    public async Task Each_step_of_a_workflow_has_its_own_agents_connections()
    {
        Connections(("one", "[home:reviewer]"), ("two", "[home:plain]"), ("three", "[assistant]"));
        WorkflowFiles.Workflow(HomeRoot, "flow", "Flow", "reviewer", "plain", "shipped");
        await StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));

        await RunAsync(FakeTurn.Returning(Done), "workflow:flow");

        Offered().ShouldBe(["one__find", "two__find", ""]);
    }

    /// <summary>AC-3: with nothing granted, or no file, the turn is as it was before there were connections.</summary>
    [Fact]
    public async Task A_turn_with_no_connection_asks_no_server_and_opens_the_same_run()
    {
        await StartAsync();

        await RunAsync(new FakeTurn().Session().Host((host, _) =>
        {
            host.OpenBridge(new RunId("r1"), new NoHandler()).Dispose();
            return Task.CompletedTask;
        }).Emit(new TurnCompleted()));

        _servers.Asked.ShouldBeEmpty();
        _fixture.Provider.Requests.ShouldHaveSingleItem().ConnectionTools.ShouldBeEmpty();
        _fixture.Hub.Runs.ShouldHaveSingleItem().Tools.ShouldBeEmpty();
        Lines().ShouldBeEmpty();
    }

    // --- what is offered

    [Fact]
    public async Task The_provider_and_the_runs_bridge_get_the_same_tools_without_those_turned_off()
    {
        Connections(("notes", "[assistant]\n    tools:\n      send.mail: off"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [Tool("notes", "find"), Tool("notes", "send.mail")], null);
        await StartAsync();

        await RunAsync(new FakeTurn().Session().Host((host, _) =>
        {
            host.OpenBridge(new RunId("r1"), new NoHandler()).Dispose();
            return Task.CompletedTask;
        }).Emit(new TurnCompleted()));

        OfferedTool offered = _fixture.Provider.Requests.ShouldHaveSingleItem().ConnectionTools.ShouldHaveSingleItem();
        (offered.Name, offered.Description).ShouldBe(("notes__find", "Finds " + Mark));
        _fixture.Hub.Runs.ShouldHaveSingleItem().Tools.ShouldBe([offered]);
        Lines().ShouldBeEmpty();
    }

    /// <summary>A reply asked for again is the same turn: the tools are those of its start, less the ones the runtime dropped, and no server is asked again.</summary>
    [Fact]
    public async Task A_reply_asked_for_again_keeps_the_turns_tools_less_those_dropped()
    {
        Connections(("notes", "[home:reviewer]\n    tools:\n      find: allow"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [Tool("notes", "find"), Tool("notes", "list")], null);
        await StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host((host, cancellationToken) =>
        {
            return host.DropConnectionToolsAsync(["notes__list"], cancellationToken).AsTask();
        }).CallConnection("c1", "notes__list", "{}", _replies).Emit(new OutputReturned("{}")).Emit(new TurnCompleted()));

        await RunAsync(new FakeTurn().Session().CallConnection("c2", "notes__find", "{}", _replies).CallConnection("c3", "notes__list", "{}", _replies)
            .Emit(new OutputReturned(Done)).Emit(new TurnCompleted()), "reviewer");

        Offered().ShouldBe(["notes__find,notes__list", "notes__find"]);
        _servers.Asked.Count.ShouldBe(1);
        _replies.Select(reply => reply.Allowed).ShouldBe([false, true, false]);
    }

    // --- what is left out

    [Fact]
    public async Task A_connection_that_is_late_is_said_in_one_line_each_turn_and_the_turn_goes_on()
    {
        Connections(("notes", "[assistant]"), ("mail", "[assistant]"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [], ConnectionCodes.Late);
        await StartAsync();

        ThreadId thread = await RunAsync(FakeTurn.Reply("Hi."));
        await AgainAsync(thread, FakeTurn.Reply("Again."));

        Offered().ShouldBe(["mail__find", "mail__find"]);
        const string Line = "Connection notes left out. It wasn't ready in time for this turn.";
        (await RowsAsync(thread)).ShouldBe(["user", Line, "agent", "user", Line, "agent"]);
        Lines().ShouldBe(["""{"connection":"notes","code":"late"}""", """{"connection":"notes","code":"late"}"""]);

        await _fixture.RestartAsync();
        (await RowsAsync(thread)).ShouldBe(["user", Line, "agent", "user", Line, "agent"]);
        (await LogRowAsync(thread)).ShouldBe("code=late");
    }

    /// <summary>What does not pass by itself is said once, and again only when it is another.</summary>
    [Fact]
    public async Task Tools_left_out_are_said_once_in_a_thread_until_the_number_changes()
    {
        Connections(("notes", "[assistant]"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [Tool("notes", "find"), Tool("notes", "bad") with { InputSchema = JsonElement.Parse("{}") }], null);
        await StartAsync();

        ThreadId thread = await RunAsync(FakeTurn.Reply("Hi."));
        await AgainAsync(thread, FakeTurn.Reply("Again."));
        Lines().ShouldBe(["""{"connection":"notes","code":"tools_left_out","tools":1}"""]);
        (await LogRowAsync(thread)).ShouldBe("code=tools_left_out tools=1");

        _servers.Offers["notes"] = _servers.Offers["notes"] with { LeftOut = 1 };
        await AgainAsync(thread, FakeTurn.Reply("Third."));

        Lines().Count.ShouldBe(2);
        (await RowsAsync(thread))[^2].ShouldBe("Connection notes: 2 of its tools aren't offered.");
    }

    /// <summary>A step whose agent has other connections says nothing about this one, so the next step that has it does not say it again.</summary>
    [Fact]
    public async Task Tools_left_out_are_said_once_in_a_workflow_whose_other_steps_have_other_connections()
    {
        Connections(("notes", "[home:reviewer]"), ("mail", "[home:plain]"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [Tool("notes", "find")], null) { LeftOut = 2 };
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Flow\nsteps:\n  - { id: one, agent: reviewer }\n  - { id: two, agent: plain }\n  - { id: three, agent: reviewer }\n");
        await StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Done));

        await RunAsync(FakeTurn.Returning(Done), "workflow:flow");

        Offered().ShouldBe(["notes__find", "mail__find", "notes__find"]);
        Lines().Count.ShouldBe(1);
    }

    /// <summary>What was put right and goes wrong again is news again: tools left out, or the file.</summary>
    [Fact]
    public async Task Tools_that_came_back_and_are_left_out_again_are_said_again()
    {
        Connections(("notes", "[assistant]"));
        ConnectionOffer whole = new(ConnectionRef.User("notes"), [Tool("notes", "find")], null);
        _servers.Offers["notes"] = whole with { LeftOut = 1 };
        await StartAsync();

        ThreadId thread = await RunAsync(FakeTurn.Reply("Hi."));
        _servers.Offers["notes"] = whole;
        await AgainAsync(thread, FakeTurn.Reply("Again."));
        Lines().Count.ShouldBe(1);
        _servers.Offers["notes"] = whole with { LeftOut = 1 };
        await AgainAsync(thread, FakeTurn.Reply("Third."));

        const string said = """{"connection":"notes","code":"tools_left_out","tools":1}""";
        Lines().ShouldBe([said, said]);
    }

    [Fact]
    public async Task A_file_problem_that_was_fixed_and_comes_back_is_said_again()
    {
        string file = Path.Combine(HomeRoot, ConnectionsFile.FileName);
        WorkflowFiles.Write(file, "connections: [\n");
        await StartAsync();

        ThreadId thread = await RunAsync(FakeTurn.Reply("Hi."));
        Connections(("notes", "[assistant]"));
        await AgainAsync(thread, FakeTurn.Reply("Again."));
        Lines().Count.ShouldBe(1);
        WorkflowFiles.Write(file, "connections: [\n");
        await AgainAsync(thread, FakeTurn.Reply("Third."));

        const string said = """{"code":"file_problem"}""";
        Lines().ShouldBe([said, said]);
    }

    /// <summary>The runtime left out a tool of one connection: what was said of another's still stands, in this turn and the next.</summary>
    [Fact]
    public async Task A_tool_the_runtime_did_not_take_leaves_what_was_said_of_another_connection()
    {
        Connections(("notes", "[assistant]"), ("mail", "[assistant]"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [Tool("notes", "find")], null) { LeftOut = 2 };
        _servers.Offers["mail"] = new(ConnectionRef.User("mail"), [Tool("mail", "send")], null);
        await StartAsync();

        ThreadId thread = await RunAsync(new FakeTurn().Session()
            .Host((host, cancellationToken) => host.DropConnectionToolsAsync(["mail__send"], cancellationToken).AsTask()).Emit(new TurnCompleted()));
        await AgainAsync(thread, FakeTurn.Reply("Again."));

        Lines().ShouldBe(["""{"connection":"notes","code":"tools_left_out","tools":2}""", """{"connection":"mail","code":"tools_left_out","tools":1}"""]);
    }

    /// <summary>A turn that did not get the connection learned nothing of its tools: what was said of them still stands.</summary>
    [Fact]
    public async Task Tools_left_out_are_not_said_again_after_a_turn_the_connection_was_late_for()
    {
        Connections(("notes", "[assistant]"));
        ConnectionOffer offer = new(ConnectionRef.User("notes"), [Tool("notes", "find")], null) { LeftOut = 1 };
        _servers.Offers["notes"] = offer;
        await StartAsync();

        ThreadId thread = await RunAsync(FakeTurn.Reply("Hi."));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [], ConnectionCodes.Late);
        await AgainAsync(thread, FakeTurn.Reply("Again."));
        _servers.Offers["notes"] = offer;
        await AgainAsync(thread, FakeTurn.Reply("Third."));

        Lines().ShouldBe(["""{"connection":"notes","code":"tools_left_out","tools":1}""", """{"connection":"notes","code":"late"}"""]);
    }

    /// <summary>
    /// AC-5: what the runtime did not take is said for each connection, with those already left out. The thread's later turns are not offered
    /// it again, so it is said once; described in another way it is another tool, and is.
    /// </summary>
    [Fact]
    public async Task Tools_the_runtime_did_not_take_are_said_with_those_left_out_and_not_offered_again()
    {
        Connections(("notes", "[assistant]"), ("mail", "[assistant]"), ("good", "[assistant]"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [Tool("notes", "find"), Tool("notes", "list"), Tool("notes", "odd")], null) { LeftOut = 1 };
        _servers.Offers["mail"] = new(ConnectionRef.User("mail"), [Tool("mail", "send")], null);
        await StartAsync();

        ThreadId thread = await RunAsync(new FakeTurn().Session()
            .Host((host, cancellationToken) => host.DropConnectionToolsAsync(["notes__list", "mail__send", "notes__odd", "never__offered"], cancellationToken).AsTask())
            .Emit(new TurnCompleted()));

        string[] said =
        [
            """{"connection":"notes","code":"tools_left_out","tools":1}""", """{"connection":"notes","code":"tools_left_out","tools":3}""", """{"connection":"mail","code":"tools_left_out","tools":1}""",
        ];
        Lines().ShouldBe(said);

        _servers.Offers["mail"] = new(ConnectionRef.User("mail"), [Tool("mail", "send") with { Definition = "another" }], null);
        await AgainAsync(thread, FakeTurn.Reply("Again."));

        Offered().ShouldBe(["notes__find,notes__list,notes__odd,mail__send,good__find", "notes__find,mail__send,good__find"]);
        Lines().ShouldBe(said);
    }

    /// <summary>With the servers' side broken the turn goes on without it, as with a server that is.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failure_to_ask_the_servers_leaves_the_connections_out_and_the_turn_goes_on(bool cancelled)
    {
        Connections(("notes", "[assistant]"), ("mail", "[assistant]"));
        _servers.Failure = cancelled ? new OperationCanceledException(Mark) : new InvalidOperationException(Mark);
        await StartAsync();

        await RunAsync(FakeTurn.Reply("Hi."));
        await _fixture.CloseAsync();

        Offered().ShouldBe([""]);
        Lines().ShouldBe(["""{"connection":"notes","code":"unavailable"}""", """{"connection":"mail","code":"unavailable"}"""]);
        EngineFixture.FilesContaining(_fixture.LogDirectory, _servers.Failure.GetType().Name).ShouldNotBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, Mark).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_file_with_a_problem_is_said_once_and_only_to_an_agent_that_could_have_a_connection()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, ConnectionsFile.FileName), $"connections:\n  {Mark}: [\n");
        WorkflowFiles.Agent(Path.Combine(Project, AppIdentity.ProjectFolderName), "local", "  summary: { type: text }\n");
        await StartAsync();

        await RunAsync(FakeTurn.Returning(Done), "local");
        Lines().ShouldBeEmpty();
        ThreadId thread = await RunAsync(FakeTurn.Reply("Hi."));
        await AgainAsync(thread, FakeTurn.Reply("Again."));

        Lines().ShouldBe(["""{"code":"file_problem"}"""]);
        (await RowsAsync(thread)).ShouldBe(["user", "The connections file has a problem, so a connection may be missing.", "agent", "user", "agent"]);
    }

    /// <summary>ADR 0083: a file in a project is not used, whatever it says, and the thread says a connection may be missing; without a file there is none to miss.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_where_agents_can_write_gives_nothing_and_is_said_if_it_is_there(bool there)
    {
        if (there)
        {
            Connections(("notes", "[assistant]"));
        }

        await StartAsync();

        // Saffron takes neither folder as a project, but one added earlier can come to be a link to it.
        string other = Directory.CreateDirectory(Path.Combine(_fixture.Root, "projects", "other")).FullName;
        (await _fixture.Engine.Workspace.AddProjectAsync(other, Token)).ShouldBeOfType<ProjectAdded>();
        Directory.Delete(other);
        Directory.CreateSymbolicLink(other, HomeRoot);

        await RunAsync(FakeTurn.Reply("Hi."));

        Offered().ShouldBe([""]);
        _servers.Asked.ShouldBeEmpty();
        Lines().ShouldBe(there ? ["""{"code":"file_problem"}"""] : []);
    }

    [Fact]
    public async Task A_stop_while_the_servers_are_waited_for_stops_the_turn_before_the_provider_starts()
    {
        ThreadId thread = await WaitingAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await Threads.PauseAsync(thread, Token);

        await view.WaitForStateAsync(ThreadState.Stopped);
        _fixture.Provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_thread_deleted_while_the_servers_are_waited_for_is_gone_and_no_provider_starts()
    {
        ThreadId thread = await WaitingAsync();

        await Threads.DeleteAsync(thread, Token);

        _fixture.Provider.Requests.ShouldBeEmpty();
        _fixture.Column("SELECT id FROM thread").ShouldBeEmpty();
        _fixture.Column("SELECT seq FROM event").ShouldBeEmpty();
    }

    [Fact]
    public async Task Quit_while_the_servers_are_waited_for_ends_the_turn_and_the_thread_goes_on_when_opened_again()
    {
        ThreadId thread = await WaitingAsync();

        _servers.Hold = null;
        await _fixture.RestartAsync();

        _servers.Asked.Count.ShouldBe(1);
        _fixture.Provider.Requests.ShouldBeEmpty();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Stopped);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hi."));
        (await Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);
        Offered().ShouldBe(["notes__find"]);
    }

    /// <summary>The wait for servers is part of the turn: it holds its slot (feature 0037), and the next thread asks when it has one.</summary>
    [Fact]
    public async Task With_a_cap_of_one_the_next_thread_is_queued_while_the_servers_are_waited_for()
    {
        ThreadId first = await WaitingAsync(cap: 1);
        ThreadId second = await _fixture.StartThreadAsync("Two");
        await using ThreadView view = _fixture.Observe(second);
        await view.WaitForStateAsync(ThreadState.Queued);
        _servers.Asked.Count.ShouldBe(1);

        _fixture.Provider.Enqueue(FakeTurn.Reply("One."));
        _fixture.Provider.Enqueue(FakeTurn.Reply("Two."));
        _servers.Hold!.SetResult();

        await view.WaitForStateAsync(ThreadState.Done);
        await using ThreadView other = _fixture.Observe(first);
        await other.WaitForStateAsync(ThreadState.Done);
        _servers.Asked.ShouldBe(["notes", "notes"]);
    }

    // --- which calls are the turn's

    /// <summary>A name that was not offered, one that is off included, is refused as any tool that is not granted, and no server is asked.</summary>
    [Fact]
    public async Task A_name_that_was_not_offered_is_refused_and_no_server_is_asked()
    {
        Connections(("notes", "[assistant]\n    tools:\n      find: allow\n      send: off"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [Tool("notes", "find"), Tool("notes", "send")], null);
        await StartAsync();

        ThreadId thread = await RunAsync(new FakeTurn().Session()
            .CallConnection("c1", "notes__send", "{}", _replies).CallConnection("c2", "find", "{}", _replies).CallConnection("c3", "notes__Find", "{}", _replies).Emit(new TurnCompleted()));

        _replies.Count.ShouldBe(3);
        _replies.ShouldAllBe(reply => reply.IsError && !reply.Allowed && reply.Text == PermissionMessages.NotGranted);
        _servers.Refusals.ShouldBeEmpty();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Items.OfType<ToolCallItem>().Count() == 3);
        view.Items.OfType<ToolCallItem>().ShouldAllBe(call => call.Status == ToolCallStatus.Denied);
    }

    /// <summary>
    /// Infosec over stream B, L-2 and M-1 (ADR 0083, amendment 2, "Always ask me"): a call is decided on the agent whose turn was offered the
    /// tool, and a tool on Allow asks where the repository wrote the workflow, and so the agent's task.
    /// </summary>
    [Theory]
    [InlineData("reviewer", null, false)]
    [InlineData("reviewer", "home", false)]
    [InlineData("reviewer", "project", true)]
    [InlineData("shipped", "home", false)]
    [InlineData("shipped", "saffron", false)]
    [InlineData("shipped", "project", true)]
    [InlineData(null, null, false)]
    public async Task A_projects_workflow_always_asks_and_any_other_call_has_the_files_switch(string? agent, string? workflow, bool asks)
    {
        Connections(("notes", "[assistant, home:reviewer, saffron:shipped]\n    tools:\n      find: allow\n      gone: off"));
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [Tool("notes", "find"), Tool("notes", "gone")], null);
        if (workflow is not null)
        {
            WorkflowFiles.Workflow(workflow == "home" ? HomeRoot : workflow == "saffron" ? _fixture.SaffronRoot! : Path.Combine(Project, AppIdentity.ProjectFolderName), "flow", "Flow", agent!);
        }

        await StartAsync();
        FakeTurn turn = new FakeTurn().Session().CallConnection("c1", "notes__find", "{}", _replies);
        _fixture.Provider.Enqueue((agent is null ? turn : turn.Emit(new OutputReturned(Done))).Emit(new TurnCompleted()));
        ThreadId thread = (await Threads.StartAsync(new ProjectSource(_projectId), "Do it", new Placement(WorkspaceKind.Checkout, null), workflow is null ? agent : "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        if (asks)
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.Deny, null, Token)).ShouldBe(AnswerResult.Accepted);
        }

        await view.WaitForStateAsync(ThreadState.Done);

        Offered().ShouldBe(["notes__find"]);
        _servers.Sent.Count.ShouldBe(asks ? 0 : 1);
    }

    // --- hostile text

    /// <summary>AC-3: what a server wrote goes to the model as a tool's definition and is in no event, no log and no file; its tool's name in no log.</summary>
    [Fact]
    public async Task What_a_server_wrote_is_in_no_log_and_no_event()
    {
        Connections(("notes", "[assistant]"), ("id-" + Mark, "[assistant]"));
        ConnectionTool tool = Tool("notes", "tool-" + Mark);
        _servers.Offers["notes"] = new(ConnectionRef.User("notes"), [tool, Tool("notes", "bad-" + Mark) with { InputSchema = JsonElement.Parse($$"""{"{{Mark}}":1}""") }], null);
        _servers.Offers["id-" + Mark] = new(ConnectionRef.User("id-" + Mark), [], "the server said " + Mark);
        await StartAsync();

        await RunAsync(new FakeTurn().Session().CallConnection("c1", "not-" + tool.OfferedName, $$"""{"q":"input-{{Mark}}"}""", _replies).Emit(new TurnCompleted()));
        await _fixture.CloseAsync();

        _replies.ShouldHaveSingleItem().Text.ShouldBe(PermissionMessages.NotGranted);
        EngineFixture.FilesContaining(_fixture.LogDirectory, Mark).ShouldBeEmpty();
        _fixture.Column("SELECT payload_json FROM event").ShouldNotContain(payload => payload.Contains("Finds " + Mark, StringComparison.Ordinal) || payload.Contains("schema-" + Mark, StringComparison.Ordinal));
        _fixture.Column("SELECT kind FROM event WHERE payload_json LIKE '%" + Mark + "%' ORDER BY seq").ShouldBe(["connection_left_out", "tool_call"]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'connection_left_out' AND payload_json LIKE '%server said%'").ShouldBeEmpty();
    }

    private static ConnectionTool Tool(string connection, string tool) =>
        FakeConnectionServers.Tool(connection, tool, "Finds " + Mark, $$"""{"type":"object","title":"schema-{{Mark}}"}""");

    private void Connections(params (string Id, string Agents)[] connections) =>
        WorkflowFiles.Write(Path.Combine(HomeRoot, ConnectionsFile.FileName), "connections:\n" + string.Concat(connections.Select(connection => $"  {connection.Id}:\n    command: /opt/server\n    agents: {connection.Agents}\n")));

    private async Task StartAsync()
    {
        Directory.CreateDirectory(Project);
        await _fixture.StartAsync();
        _projectId = (await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ShouldBeOfType<ProjectAdded>().ProjectId;
    }

    /// <summary>A started engine and a thread whose turn waits for its servers.</summary>
    private async Task<ThreadId> WaitingAsync(int? cap = null)
    {
        Connections(("notes", "[assistant]"));
        _servers.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await StartAsync();
        if (cap is int most)
        {
            await _fixture.Engine.RunSettings.SetRunningCapAsync(most, Token);
        }

        ThreadId thread = await _fixture.StartThreadAsync();
        await _servers.Waiting.Task.WaitAsync(Patience.Limit, Token);
        _servers.Stop.CanBeCanceled.ShouldBeTrue("the wait has to end with the turn");
        return thread;
    }

    /// <summary>A thread in the project with <paramref name="agent"/>, or the assistant; back once its turn is over and committed.</summary>
    private async Task<ThreadId> RunAsync(FakeTurn turn, string? agent = null)
    {
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = (await Threads.StartAsync(new ProjectSource(_projectId), "Do it", new Placement(WorkspaceKind.Checkout, null), agent, Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    private async Task AgainAsync(ThreadId thread, FakeTurn turn)
    {
        _fixture.Provider.Enqueue(turn);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        int answered = view.Items.OfType<AgentMessageItem>().Count();
        (await Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Items.OfType<AgentMessageItem>().Count() > answered && seen.Header?.State == ThreadState.Done);
    }

    /// <summary>The newest such row of the thread's event log, as it is shown.</summary>
    private async Task<string> LogRowAsync(ThreadId thread)
    {
        EventLogRow row = (await Threads.ReadOlderEventsAsync(thread, long.MaxValue, 200, Token)).Rows.Last(row => row.Kind == "connection_left_out");
        return string.Join(' ', row.Fields.Select(field => $"{field.Name}={field.Value}"));
    }

    private IEnumerable<string> Offered() => _fixture.Provider.Requests.Select(request => string.Join(',', request.ConnectionTools.Select(tool => tool.Name)));

    private List<string> Lines() => _fixture.Column("SELECT payload_json FROM event WHERE kind = 'connection_left_out' ORDER BY seq");

    private async Task<string[]> RowsAsync(ThreadId thread)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return [.. view.Items.Select(item => item switch
        {
            UserMessageItem => "user",
            AgentMessageItem => "agent",
            ConnectionLeftOutItem left => left.Text,
            _ => item.GetType().Name,
        })];
    }

    private sealed class NoHandler : IBridgeHandler
    {
        public ValueTask<BridgeReply> HandleAsync(JsonElement arguments, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
