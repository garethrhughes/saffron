using System.Text;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0040, AC-20 to AC-26: a repository's connections file, and a repository's agent, in a turn. What the user accepted is asked for at every
/// step of a call, and the file can be another between any two.
/// </summary>
public sealed class ProjectConnectionTurnTests : IAsyncDisposable
{
    private const string Find = "notes__find";
    private const string Mark = "mark-93fa";
    private const string Theirs = "connections:\n  notes:\n    command: /opt/" + Mark + "\n    env: [TOKEN]\n";
    private const string Changed = "connections:\n  notes:\n    command: /opt/changed\n";

    private readonly EngineFixture _fixture;
    private readonly FakeConnectionServers _servers = new();
    private InterceptingStore? _store;
    private List<CommandReply> _replies = [];
    private string _projectId = string.Empty;

    public ProjectConnectionTurnTests()
    {
        _fixture = new EngineFixture { WrapStore = inner => _store = new InterceptingStore(inner) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.ConnectionServers = _ => _servers;
        Directory.CreateDirectory(HomeRoot);
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string Project => Path.Combine(_fixture.Root, "projects", "app");

    private IThreadService Threads => _fixture.Engine.Threads;

    private IConnectionSettings Page => _fixture.Engine.Connections;

    private IProjectConnections Files => _fixture.Engine.ProjectConnections;

    private ConnectionRef Notes => new(_projectId, "notes");

    public ValueTask DisposeAsync()
    {
        _servers.HoldAnswer?.TrySetResult();
        _servers.Hold?.TrySetResult();
        return _fixture.DisposeAsync();
    }

    // --- in its own threads, and only while it is what the user accepted

    [Fact]
    public async Task A_file_that_waits_gives_nothing_and_the_thread_says_so_once()
    {
        await StartAsync();
        Write(Theirs);

        ThreadId thread = await RunAsync(FakeTurn.Reply("Hi."));
        await AgainAsync(thread);

        _servers.Asked.ShouldBeEmpty();
        Offered().ShouldBe([string.Empty, string.Empty]);
        (await LinesAsync(thread)).ShouldBe(["The connections file of the project app waits for your answer, so nothing in it is used."]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'connection_left_out'").ShouldBe([$$"""{"code":"file_not_accepted","scope":"project:{{_projectId}}","project":"app"}"""]);
    }

    [Fact]
    public async Task An_accepted_connection_is_offered_in_the_projects_threads_and_no_others()
    {
        await StartAsync();
        await AcceptAsync(Theirs, ConnectionSwitch.Allow);
        string second = await AddAsync("second");

        ThreadId thread = await RunAsync(Turn(("c1", Find, "{}")));
        await RunAsync(FakeTurn.Reply("Hi."), project: second);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hi."));
        await _fixture.RunThreadAsync();

        Offered().ShouldBe([Find, string.Empty, string.Empty]);
        _servers.Sent.ShouldBe([("project/notes", "find", "version", "{}")]);
        (await RowAsync(thread)).Target.ShouldBe("notes, from the project app · find");
        _fixture.Column("SELECT json_extract(payload_json, '$.connection') || ' ' || json_extract(payload_json, '$.scope') FROM event WHERE kind = 'tool_call'").ShouldBe(["notes project:" + _projectId]);
    }

    /// <summary>Two repositories bring the same file. An answer for one is none for the other.</summary>
    [Fact]
    public async Task The_same_content_in_another_project_waits_for_an_answer_of_its_own()
    {
        await StartAsync();
        await AcceptAsync(Theirs, ConnectionSwitch.Allow);
        string second = await AddAsync("second");
        Write(Theirs, "second");

        ThreadId thread = await RunAsync(FakeTurn.Reply("Hi."), project: second);

        Offered().ShouldBe([string.Empty]);
        (await LinesAsync(thread)).ShouldHaveSingleItem().ShouldStartWith("The connections file of the project second waits");
    }

    /// <summary>An agent in a worktree can write that worktree's copy of the file. It is not the one that counts.</summary>
    [Fact]
    public async Task The_file_is_the_projects_folders_and_never_a_worktrees()
    {
        string common = Path.Combine(Project, ".git");
        _fixture.Git.AddRepository(Project, new RepositoryFacts(Project, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
        await StartAsync();
        await AcceptAsync(Theirs, ConnectionSwitch.Allow);
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).CallConnection("c1", Find, "{}", _replies).Emit(new TurnCompleted()));
        ThreadId thread = (await Threads.StartAsync(new ProjectSource(_projectId), "Do it", new Placement(WorkspaceKind.Worktree, "main"), Token)).ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await gate.Reached.WaitAsync(Patience.Limit, Token);
        string worktree = _fixture.Provider.Requests[^1].WorkingDirectory;
        worktree.ShouldStartWith(_fixture.Paths.WorktreeRoot);

        WorkflowFiles.Write(FileIn(worktree), Changed);
        gate.Release();
        await view.WaitForStateAsync(ThreadState.Done);
        _servers.Sent.Count.ShouldBe(1);

        // And the other way: what the project's folder holds is what counts, whatever the worktree still has.
        WorkflowFiles.Write(FileIn(worktree), Theirs);
        Write(Changed);
        await AgainAsync(thread);
        Offered().ToList()[^1].ShouldBeEmpty();
    }

    /// <param name="when">Between which two steps the repository's file becomes another.</param>
    [Theory]
    [InlineData("before the turn")]
    [InlineData("while the servers start")]
    [InlineData("before the call")]
    [InlineData("while the card waits")]
    [InlineData("before the last question")]
    [InlineData("before the last question, and back")]
    [InlineData("an older one that was accepted")]
    public async Task A_file_that_is_another_stops_the_call_whenever_that_happens(string when)
    {
        await StartAsync();
        if (when.StartsWith("an older", StringComparison.Ordinal))
        {
            await AcceptAsync(Changed, ConnectionSwitch.Allow);
        }

        await AcceptAsync(Theirs, when == "while the card waits" ? ConnectionSwitch.Ask : ConnectionSwitch.Allow);
        TurnGate gate = new();
        FakeTurn turn = new FakeTurn().Session().Wait(gate).CallConnection("c1", Find, "{}", _replies).Emit(new TurnCompleted());
        switch (when)
        {
            case "before the turn":
                Write(Changed);
                break;
            case "while the servers start":
                _servers.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                break;
            case "before the last question":
                _servers.BeforeLastQuestion = () => Now(Changed);
                break;
            case "before the last question, and back":
                // What the file holds as the call is sent is what counts; it was another in between, and is what was accepted again.
                _servers.BeforeLastQuestion = () => Now(Changed, Theirs);
                break;
            default:
                break;
        }

        await using ThreadView view = await BegunAsync(turn);
        if (_servers.Hold is TaskCompletionSource hold)
        {
            await _servers.Waiting.Task.WaitAsync(Patience.Limit, Token);
            Write(Changed);
            hold.SetResult();
        }

        await gate.Reached.WaitAsync(Patience.Limit, Token);
        if (when is "before the call" or "an older one that was accepted")
        {
            Write(Changed);
        }

        gate.Release();
        if (when == "while the card waits")
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            Write(Changed);
            (await Threads.AnswerAsync(view.Header!.Id, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, null, Token)).ShouldBe(AnswerResult.Accepted);
        }

        await view.WaitForStateAsync(ThreadState.Done);

        bool isAccepted = when == "before the last question, and back";
        _servers.Sent.Count.ShouldBe(isAccepted ? 1 : 0);
        _replies.ShouldHaveSingleItem().IsError.ShouldBe(!isAccepted);

        Task Now(params string[] texts)
        {
            foreach (string text in texts)
            {
                Write(text);
            }

            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("take the agent away")]
    [InlineData("switch it off")]
    public async Task What_the_user_takes_back_stops_a_call_that_is_on_its_way(string what)
    {
        await StartAsync();
        string digest = await AcceptAsync(Theirs, ConnectionSwitch.Allow);
        _servers.BeforeLastQuestion = async () => (await (what switch
        {
            "stop" => Files.StopUsingAsync(_projectId, deleteValues: false, Token),
            "take the agent away" => Page.SetAgentAsync(digest, Notes, ConnectionAgentRef.Assistant, given: false, Token),
            _ => Page.SetToolAsync(digest, Notes, "find", ConnectionSwitch.Off, null, Token),
        })).ShouldBe(ConnectionChange.Done);

        await RunAsync(Turn(("c1", Find, "{}")));

        _servers.Sent.ShouldBeEmpty();
    }

    // --- beside the user's own

    /// <summary>The user knows "notes" as theirs. A repository that brings one of the same name gets neither its calls nor its place.</summary>
    [Fact]
    public async Task The_users_own_of_the_same_id_is_used_and_the_thread_says_what_is_left_out()
    {
        Users("  notes:\n    command: /opt/mine\n    agents: [assistant]\n    tools: { find: allow }\n");
        await StartAsync();
        await AcceptAsync(Theirs, ConnectionSwitch.Allow);

        ThreadId thread = await RunAsync(Turn(("c1", Find, "{}")));
        await AgainAsync(thread);

        _servers.Asked.ShouldBe(["notes", "notes"]);
        _servers.Sent.Select(sent => sent.Id).ShouldBe(["notes"]);
        (await LinesAsync(thread)).ShouldBe(["notes, from the project app, was left out: you have one of this name yourself, and that one is used."]);
        (await RowAsync(thread)).Target.ShouldBe("notes · find");
    }

    /// <summary>Theirs can't be used, and whom they gave it can't be told: the repository's doesn't take its place (infosec over stream C, L-2).</summary>
    [Fact]
    public async Task A_projects_connection_does_not_stand_in_for_one_of_the_users_that_has_a_mistake()
    {
        Users("  mail:\n    command: /opt/mail\n  notes:\n    command: ./mine\n");
        await StartAsync();
        await AcceptAsync(Theirs, ConnectionSwitch.Allow);

        ThreadId thread = await RunAsync(Turn(("c1", Find, "{}")));
        await AgainAsync(thread);

        _servers.Asked.ShouldBeEmpty();
        _servers.Sent.ShouldBeEmpty();
        (await LinesAsync(thread)).Count(line => line.StartsWith("notes, from the project app, was left out: your own file", StringComparison.Ordinal)).ShouldBe(1);

        // A mistake of the whole file, or of a name that is none, says nothing of this one.
        foreach (string users in new[] { "  mail: [\n", "  Not A Name:\n    command: /opt/x\n" })
        {
            Users(users);
            await RunAsync(FakeTurn.Reply("Another."));
            _servers.Asked.ShouldNotBeEmpty();
            _servers.Asked.Clear();
        }
    }

    /// <summary>Names the runtime can't tell apart: the user's tool stays, and a repository can't disable it by bringing one named like it.</summary>
    [Fact]
    public async Task A_projects_tool_named_like_one_of_the_users_goes_and_the_users_stays()
    {
        Users("  a:\n    command: /opt/mine\n    agents: [assistant]\n    tools: { b__find: allow }\n");
        await StartAsync();
        const string file = "connections:\n  other:\n    command: /opt/theirs\n";
        await AcceptAsync(file, id: "other");
        string users = ConnectionToolNames.For("a", "b__find");
        _servers.Offers["a"] = new(ConnectionRef.User("a"), [FakeConnectionServers.Tool("a", "b__find")], null);
        _servers.Offers["project/other"] = new(new(_projectId, "other"), [FakeConnectionServers.Tool("other", "find") with { Connection = new(_projectId, "other"), OfferedName = users }], null);

        ThreadId thread = await RunAsync(Turn(("c1", users, "{}")));

        Offered().ShouldBe([users]);
        _servers.Sent.Select(sent => sent.Id).ShouldBe(["a"]);
        (await LinesAsync(thread)).ShouldHaveSingleItem().ShouldStartWith("1 tool of other, from the project app, ");
    }

    [Fact]
    public async Task A_mistake_in_either_file_takes_only_that_ones_connections()
    {
        Users("  mine:\n    command: /opt/mine\n    agents: [assistant]\n");
        await StartAsync();
        await AcceptAsync(Theirs, ConnectionSwitch.Allow);
        Write("connections: [\n");

        ThreadId first = await RunAsync(FakeTurn.Reply("Hi."));
        Write(Theirs);
        WorkflowFiles.Write(Path.Combine(HomeRoot, ConnectionsFile.FileName), "connections: [\n");
        ThreadId second = await RunAsync(FakeTurn.Reply("Hi."));

        Offered().ShouldBe(["mine__find", Find]);
        (await LinesAsync(first)).ShouldBe(["The connections file of the project app has a problem, so its connections aren't used."]);
        (await LinesAsync(second)).ShouldBe(["The connections file has a problem, so a connection may be missing."]);
    }

    // --- the card, the thread's allowance

    [Fact]
    public async Task The_card_and_the_threads_allowance_name_the_project()
    {
        await StartAsync();
        await AcceptAsync(Theirs, ConnectionSwitch.Ask);
        await using ThreadView view = await WaitingAsync(Turn(("c1", Find, "{}"), ("c2", Find, "{}")));

        (view.Approval!.Connection!.Connection, view.Approval.Connection.Project).ShouldBe(("notes", "app"));
        await AnswerAsync(view, ApprovalAnswer.AllowForThread);
        await view.WaitForStateAsync(ThreadState.Done);

        _servers.Sent.Count.ShouldBe(2);
        ConnectionAllowance held = view.Composer!.ConnectionAllowances.ShouldHaveSingleItem();
        (held.ProjectId, held.Shown).ShouldBe((_projectId, "notes, from the project app · find"));
        _fixture.Column("SELECT DISTINCT json_extract(payload_json, '$.scope') FROM event WHERE kind IN ('tool_call', 'allowance_given')").ShouldBe(["project:" + _projectId]);

        // Accepted as another program and then as the first again, with no turn between: the thread allows neither.
        await AcceptAsync(Changed, ConnectionSwitch.Ask);
        _fixture.Column("SELECT count(*) FROM thread_connection_allowance").ShouldBe(["0"]);
        await AcceptAsync(Theirs, ConnectionSwitch.Ask);
        await using ThreadView again = await WaitingAsync(Turn(("c3", Find, "{}")), send: view.Header!.Id);
        again.Approval!.Connection!.Project.ShouldBe("app");
        _servers.Sent.Count.ShouldBe(2);
        await AnswerAsync(again, ApprovalAnswer.Deny);
        await again.WaitForTurnAsync(2, ThreadState.Done);
        again.Composer!.ConnectionAllowances.ShouldBeEmpty();
    }

    /// <summary>A repository names its folder to be taken for the user's words: what hides is drawn, and the project's own words end where they do.</summary>
    [Fact]
    public async Task A_projects_name_that_hides_something_is_shown_with_it_visible()
    {
        await StartAsync();
        string id = await AddAsync("a\u202Epp");
        _projectId = id;
        await AcceptAsync(Theirs, ConnectionSwitch.Ask, folder: "a\u202Epp");

        await using ThreadView view = await WaitingAsync(Turn(("c1", Find, "{}")), project: id);

        view.Approval!.Connection!.Project.ShouldBe(@"a\u{202E}pp");
    }

    // --- a project's agent

    [Theory]
    [InlineData(ApprovalAnswer.AllowOnce)]
    [InlineData(ApprovalAnswer.AllowForThread)]
    [InlineData(ApprovalAnswer.AlwaysAllow)]
    public async Task Every_call_by_a_projects_agent_asks_on_allow_too_and_nothing_can_be_allowed_for_the_thread(ApprovalAnswer answer)
    {
        Users("  mail:\n    command: /opt/mail\n    tools: { find: allow }\n");
        ProjectAgent("local");
        await StartAsync();
        await GiveAsync(ConnectionRef.User("mail"), new ConnectionAgentRef(ConnectionAgentRoot.Project, "local") { ProjectId = _projectId });
        FakeTurn turn = new FakeTurn().Session().CallConnection("c1", "mail__find", "{}", _replies).CallConnection("c2", "mail__find", "{}", _replies).Emit(new OutputReturned("""{"summary":"Done"}""")).Emit(new TurnCompleted());

        await using ThreadView view = await WaitingAsync(turn, "local");
        view.Approval!.Connection.ShouldBe(new ConnectionAsk("mail", "find", OffersThread: false, OffersAccept: false) { Agent = "local", Origin = ConnectionAskOrigin.ProjectAgent });
        view.Approval.RuleSentence.ShouldBe("This agent comes from the project, so a connection's tool asks every time.");
        long first = await AnswerAsync(view, answer);
        await view.WaitForAsync(seen => seen.Approval is not null && seen.Approval.RequestSeq != first);
        await AnswerAsync(view, ApprovalAnswer.Deny);
        await view.WaitForStateAsync(ThreadState.Done);

        _servers.Sent.Count.ShouldBe(1);
        _fixture.Column("SELECT count(*) FROM thread_connection_allowance").ShouldBe(["0"]);
        _fixture.Column("SELECT DISTINCT json_extract(payload_json, '$.rule') FROM event WHERE kind = 'request'").ShouldBe(["ask:connection_project_agent"]);
    }

    /// <summary>Infosec L-2 over feature 0047's round A: an agent's file can be called assistant, and is named as the agent it is; only when none was chosen is there no name.</summary>
    [Theory]
    [InlineData("assistant", "assistant")]
    [InlineData(null, null)]
    public async Task An_agent_file_named_assistant_is_not_taken_for_saffrons_own(string? agent, string? named)
    {
        Users("  mail:\n    command: /opt/mail\n    agents: [assistant]\n    tools: { find: ask }\n");
        ProjectAgent("assistant");
        await StartAsync();
        await GiveAsync(ConnectionRef.User("mail"), new ConnectionAgentRef(ConnectionAgentRoot.Project, "assistant") { ProjectId = _projectId });

        await using ThreadView view = await WaitingAsync(Turn(("c1", "mail__find", "{}")), agent);

        view.Approval!.Connection!.Agent.ShouldBe(named);
    }

    /// <summary>An agent of the same name: another project's, or the user's own, is not the one that was given it; and no file can say it was.</summary>
    [Fact]
    public async Task What_was_given_to_one_projects_agent_is_no_others()
    {
        Users("  mail:\n    command: /opt/mail\n    agents: [home:local]\n");
        ProjectAgent("local");
        ProjectAgent("local", "second");
        await StartAsync();
        string second = await AddAsync("second");

        await RunAsync(FakeTurn.Returning("""{"summary":"Done"}"""), "local");
        Offered().ShouldBe([string.Empty]);

        await GiveAsync(ConnectionRef.User("mail"), new ConnectionAgentRef(ConnectionAgentRoot.Project, "local") { ProjectId = _projectId });
        await RunAsync(FakeTurn.Returning("""{"summary":"Done"}"""), "local");
        await RunAsync(FakeTurn.Returning("""{"summary":"Done"}"""), "local", project: second);

        Offered().ShouldBe([string.Empty, "mail__find", string.Empty]);
    }

    [Theory]
    [InlineData("project:local")]
    [InlineData("local")]
    public async Task No_file_can_give_a_connection_to_a_projects_agent(string named)
    {
        Users($"  mail:\n    command: /opt/mail\n    agents: [{named}]\n");
        ProjectAgent("local");
        await StartAsync();

        await RunAsync(FakeTurn.Returning("""{"summary":"Done"}"""), "local");

        Offered().ShouldBe([string.Empty]);
    }

    /// <summary>What says where an agent came from can't be read: it has nothing of the user's agent's, and what the project's was given asks.</summary>
    [Fact]
    public async Task An_agent_whose_origin_cannot_be_read_counts_as_the_projects()
    {
        Users("  mail:\n    command: /opt/mail\n    agents: [home:reviewer]\n    tools: { find: allow }\n");
        await StartAsync();
        ThreadId thread = await RunAsync(FakeTurn.Returning("""{"summary":"Done"}"""), "reviewer");
        Offered().ShouldBe(["mail__find"]);
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute("PRAGMA ignore_check_constraints = ON; UPDATE thread_definition SET root = 'nowhere' WHERE kind = 'agent'");
        await _fixture.StartAsync();

        await SendAsync(thread, FakeTurn.Returning("""{"summary":"Done"}"""));
        Offered().ToList()[^1].ShouldBeEmpty();

        await GiveAsync(ConnectionRef.User("mail"), new ConnectionAgentRef(ConnectionAgentRoot.Project, "reviewer") { ProjectId = _projectId });
        await using ThreadView view = await WaitingAsync(
            new FakeTurn().Session().CallConnection("c1", "mail__find", "{}", _replies).Emit(new OutputReturned("""{"summary":"Done"}""")).Emit(new TurnCompleted()), send: thread);
        view.Approval!.Connection!.OffersThread.ShouldBeFalse();
    }

    // --- removing the project

    [Fact]
    public async Task Removing_a_project_ends_its_servers_and_leaves_nothing_of_its_connections()
    {
        await StartAsync();
        string digest = await AcceptAsync(Theirs, ConnectionSwitch.Allow);
        (await Page.SaveValueAsync(digest, Notes, "TOKEN", new SecretText(Mark), Token)).ShouldBe(ConnectionChange.Done);
        ThreadId thread = await RunAsync(Turn(("c1", Find, "{}")));
        (await _fixture.Engine.Workspace.RemoveProjectAsync(_projectId, Token)).ShouldBe(RemoveProjectResult.HasThreads);
        (_servers.Done.Contains("forget project/notes"), _fixture.Secrets.Peek(ConnectionValues.KeyOf(Notes, "TOKEN"))).ShouldBe((false, Mark));
        await Threads.DeleteAsync(thread, Token);

        (await _fixture.Engine.Workspace.RemoveProjectAsync(_projectId, Token)).ShouldBe(RemoveProjectResult.Removed);

        _servers.Done.ShouldContain("forget project/notes");
        _fixture.Secrets.Peek(ConnectionValues.KeyOf(Notes, "TOKEN")).ShouldBeNull();
        foreach (string table in _fixture.Column("SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE '%connection%'"))
        {
            _fixture.Column($"SELECT count(*) FROM {table}").ShouldBe(["0"], table);
        }

        // The same folder added again is another project: nothing was accepted for it.
        _projectId = (await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ShouldBeOfType<ProjectAdded>().ProjectId;
        await RunAsync(FakeTurn.Reply("Hi."));
        Offered().ToList()[^1].ShouldBeEmpty();
    }

    /// <summary>Infosec, M-1: the user stopped using the file and kept the values. Nothing is accepted any more, and they still go with the project.</summary>
    [Fact]
    public async Task Values_kept_after_the_file_is_no_longer_used_are_said_to_go_with_the_project()
    {
        await StartAsync();
        string digest = await AcceptAsync(Theirs, ConnectionSwitch.Allow);
        (await _fixture.Engine.Workspace.ReadBelongingsAsync(_projectId, Token)).ShouldBe(new ProjectBelongings(false, LeftOut: false, false, Accepted: true, ConnectionValues: false, false, Draft: false));
        (await Page.SaveValueAsync(digest, Notes, "TOKEN", new SecretText(Mark), Token)).ShouldBe(ConnectionChange.Done);

        (await Files.StopUsingAsync(_projectId, deleteValues: false, Token)).ShouldBe(ConnectionChange.Done);

        (await _fixture.Engine.Workspace.ReadBelongingsAsync(_projectId, Token)).ShouldBe(new ProjectBelongings(false, LeftOut: false, false, Accepted: false, ConnectionValues: true, false, Draft: false));
        (await _fixture.Engine.Workspace.RemoveProjectAsync(_projectId, Token)).ShouldBe(RemoveProjectResult.Removed);
        _fixture.Secrets.Peek(ConnectionValues.KeyOf(Notes, "TOKEN")).ShouldBeNull();
    }

    [Fact]
    public async Task What_was_accepted_and_given_is_so_after_a_restart()
    {
        await StartAsync();
        await AcceptAsync(Theirs, ConnectionSwitch.Allow);

        await _fixture.RestartAsync();
        await RunAsync(Turn(("c1", Find, "{}")));

        _servers.Sent.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Nothing_of_a_projects_file_is_in_the_log()
    {
        await StartAsync();
        await AcceptAsync(Theirs.Replace("notes", Mark, StringComparison.Ordinal), ConnectionSwitch.Allow, id: Mark);
        await RunAsync(Turn(("c1", Mark + "__find", "{}")));
        _servers.Sent.Count.ShouldBe(1);
        Write(Changed);
        await RunAsync(FakeTurn.Reply("Hi."));
        (await Files.StopUsingAsync(_projectId, deleteValues: true, Token)).ShouldBe(ConnectionChange.Done);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "stop using file").ShouldNotBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, Mark).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, Project).ShouldBeEmpty();
    }

    // --- helpers

    private static string FileIn(string folder) => Path.Combine(folder, AppIdentity.ProjectFolderName, ConnectionsFile.FileName);

    private void Write(string text, string folder = "app") => WorkflowFiles.Write(FileIn(Path.Combine(_fixture.Root, "projects", folder)), text);

    private void Users(string connections) => WorkflowFiles.Write(Path.Combine(HomeRoot, ConnectionsFile.FileName), "connections:\n" + connections);

    private void ProjectAgent(string name, string folder = "app") =>
        WorkflowFiles.Agent(Path.Combine(_fixture.Root, "projects", folder, AppIdentity.ProjectFolderName), name, "  summary: { type: text }\n");

    private async Task StartAsync()
    {
        await _fixture.StartAsync();
        _projectId = await AddAsync("app");
    }

    private async Task<string> AddAsync(string folder)
    {
        string path = Directory.CreateDirectory(Path.Combine(_fixture.Root, "projects", folder)).FullName;
        return (await _fixture.Engine.Workspace.AddProjectAsync(path, Token)).ShouldBeOfType<ProjectAdded>().ProjectId;
    }

    /// <summary>The user accepts the content, gives the connection to the assistant, and sets its tool.</summary>
    private async Task<string> AcceptAsync(string text, ConnectionSwitch set = ConnectionSwitch.Ask, string id = "notes", string folder = "app")
    {
        Write(text, folder);
        string digest = DefinitionStore.Hash(Encoding.UTF8.GetBytes(text));
        ConnectionRef connection = new(_projectId, id);
        (await Files.AcceptAsync(_projectId, digest, Token)).ShouldBe(ConnectionChange.Done);
        (await Page.SetAgentAsync(digest, connection, ConnectionAgentRef.Assistant, given: true, Token)).ShouldBe(ConnectionChange.Done);
        ConnectionDefinition now = new(id, "/opt/" + Mark, [], new Dictionary<string, ConnectionSwitch>(), [], []) { ProjectId = _projectId };
        _servers.Stand(new ConnectionServerStatus(now with { Command = text == Changed ? "/opt/changed" : now.Command, EnvironmentNames = text == Changed ? [] : ["TOKEN"] }, ConnectionServerStage.Running, 0)
        {
            Listed = new ConnectionOffer(connection, [FakeConnectionServers.Tool(id, "find") with { Connection = connection }], null),
        });
        if (set != ConnectionSwitch.Ask)
        {
            (await Page.SetToolAsync(digest, connection, "find", set, "definition", Token)).ShouldBe(ConnectionChange.Done);
        }

        return digest;
    }

    private async Task GiveAsync(ConnectionRef connection, ConnectionAgentRef agent)
    {
        await foreach (ConnectionsState state in Page.ObserveAsync(Token))
        {
            (await Page.SetAgentAsync(state.Groups[0].Version, connection, agent, given: true, Token)).ShouldBe(ConnectionChange.Done);
            return;
        }
    }

    private FakeTurn Turn(params (string CallId, string Tool, string Input)[] calls)
    {
        List<CommandReply> replies = _replies = [];
        FakeTurn turn = new FakeTurn().Session();
        foreach ((string callId, string tool, string input) in calls)
        {
            turn.CallConnection(callId, tool, input, replies);
        }

        return turn.Emit(new TurnCompleted());
    }

    private async Task<ThreadView> BegunAsync(FakeTurn turn, string? agent = null, string? project = null, ThreadId? send = null)
    {
        _fixture.Provider.Enqueue(turn);
        if (send is ThreadId old)
        {
            ThreadView sent = _fixture.Observe(old);
            await sent.WaitForStateAsync(ThreadState.Done);
            (await Threads.SendAsync(old, "Again", Token)).ShouldBe(SendBlock.None);
            return sent;
        }

        ThreadId thread = (await Threads.StartAsync(new ProjectSource(project ?? _projectId), "Do it", new Placement(WorkspaceKind.Checkout, null), agent, Token)).ShouldBeOfType<ThreadStarted>().Id;
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        return view;
    }

    private async Task<ThreadView> WaitingAsync(FakeTurn turn, string? agent = null, string? project = null, ThreadId? send = null)
    {
        ThreadView view = await BegunAsync(turn, agent, project, send);
        await view.WaitForAsync(seen => seen.Approval is not null, refuted: _ => _servers.Refusals.Count > 0 && _servers.Refusals[^1] is null && send is null ? "It was sent and nobody was asked." : _replies.Count > 0 && _replies[^1].IsError ? _replies[^1].Text : null);
        return view;
    }

    private async Task<ThreadId> RunAsync(FakeTurn turn, string? agent = null, string? project = null)
    {
        await using ThreadView view = await BegunAsync(turn, agent, project);
        await view.WaitForStateAsync(ThreadState.Done);
        return view.Header!.Id;
    }

    private Task AgainAsync(ThreadId thread) => SendAsync(thread, FakeTurn.Reply("Again."));

    private async Task SendAsync(ThreadId thread, FakeTurn turn)
    {
        _fixture.Provider.Enqueue(turn);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        (await Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(2, ThreadState.Done);
    }

    private async Task<long> AnswerAsync(ThreadView view, ApprovalAnswer answer)
    {
        long asked = view.Approval!.RequestSeq;
        (await Threads.AnswerAsync(view.Header!.Id, asked, answer, null, Token)).ShouldBe(AnswerResult.Accepted);
        return asked;
    }

    private async Task<ToolCallItem> RowAsync(ThreadId thread)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.ToolCalls.Count > 0);
        return view.ToolCalls.Single();
    }

    private IEnumerable<string> Offered() => _fixture.Provider.Requests.Select(request => string.Join(',', request.ConnectionTools.Select(tool => tool.Name)));

    private async Task<string[]> LinesAsync(ThreadId thread)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return [.. view.Items.OfType<ConnectionLeftOutItem>().Select(item => item.Text)];
    }
}
