using System.Runtime.Versioning;
using System.Text.Json;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Connections;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Mcp;
using Saffron.Platform.Linux.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0039, end to end but for the CLI: the user's file, the engine, stream A's servers and its test server as a real
/// process. The provider is the fake one.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class ConnectionRealServerTests : IAsyncDisposable
{
    private const string Mark = "mark-7c12";

    private readonly EngineFixture _fixture = new();
    private readonly string _signals;
    private WebFront? _front;

    public ConnectionRealServerTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.ConnectionServers = host => new McpConnectionServers(
            host with { Processes = new ProcFsProcessInspector() }, new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin", ["HOME"] = "/home/someone" });
        _signals = Directory.CreateDirectory(Path.Combine(_fixture.Root, "signals")).FullName;
    }

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        if (_front is not null)
        {
            await _front.DisposeAsync();
        }
    }

    /// <summary>Feature 0042, AC-14: the same server, as a program of Saffron's and behind an address.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_servers_tools_are_offered_in_the_turn_and_a_call_is_made_and_answered(bool web)
    {
        await File.WriteAllTextAsync(Path.Combine(_signals, "said"), "Reads " + Mark, TestContext.Current.CancellationToken);
        Connection(web);
        await File.AppendAllTextAsync(ConnectionsPath, "    tools:\n      echo: allow\n", TestContext.Current.CancellationToken);
        List<CommandReply> replies = [];
        _fixture.Provider.Enqueue(new FakeTurn().Session().CallConnection("c1", "notes__echo", """{"text":"hello"}""", replies).Emit(new TurnCompleted()));
        await _fixture.StartAsync();

        await _fixture.RunThreadAsync();
        await _fixture.CloseAsync();

        IReadOnlyList<OfferedTool> offered = _fixture.Provider.Requests.ShouldHaveSingleItem().ConnectionTools;
        offered.Single(tool => tool.Name == "notes__facts").Description.ShouldBe("Reads " + Mark);
        offered.Single(tool => tool.Name == "notes__echo").InputSchema.GetRawText().ShouldContain("properties");
        CommandReply reply = replies.ShouldHaveSingleItem();
        (reply.Allowed, reply.IsError).ShouldBe((true, false));
        reply.Text.ShouldContain("\n```\n{\"text\": \"hello\"}\n```\n");
        string?[] sent = [.. Methods()];
        sent.ShouldContain("tools/list");
        sent.Count(method => method == "tools/call").ShouldBe(1);
        _fixture.Column("SELECT payload_json FROM event").ShouldNotContain(payload => payload.Contains(Mark, StringComparison.Ordinal));
        EngineFixture.FilesContaining(_fixture.LogDirectory, Mark).ShouldBeEmpty();
    }

    /// <summary>AC-14: the gates before a call stand for both kinds: a tool that asks is sent nothing before the user's answer, nor after a no, and one that is off never.</summary>
    [Theory]
    [InlineData(false, ApprovalAnswer.AllowOnce)]
    [InlineData(true, ApprovalAnswer.AllowOnce)]
    [InlineData(false, ApprovalAnswer.Deny)]
    [InlineData(true, ApprovalAnswer.Deny)]
    public async Task A_tool_that_asks_is_sent_nothing_before_a_yes(bool web, ApprovalAnswer answer)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The servers are for Linux.");
        CancellationToken token = TestContext.Current.CancellationToken;
        Connection(web);
        await File.AppendAllTextAsync(ConnectionsPath, "    tools:\n      facts: \"off\"\n", token);
        List<CommandReply> replies = [];
        _fixture.Provider.Enqueue(new FakeTurn().Session().CallConnection("c1", "notes__echo", """{"text":"hello"}""", replies).Emit(new TurnCompleted()));
        await _fixture.StartAsync();
        await using ThreadView view = _fixture.Observe(await _fixture.StartThreadAsync());

        await view.WaitForAsync(seen => seen.Approval is not null);
        Methods().ShouldNotContain("tools/call");
        (await _fixture.Engine.Threads.AnswerAsync(view.Header!.Id, view.Approval!.RequestSeq, answer, null, token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);

        bool yes = answer == ApprovalAnswer.AllowOnce;
        replies.ShouldHaveSingleItem().Allowed.ShouldBe(yes);
        Methods().Count(method => method == "tools/call").ShouldBe(yes ? 1 : 0);
        _fixture.Provider.Requests.ShouldHaveSingleItem().ConnectionTools.ShouldNotContain(tool => tool.Name == "notes__facts");
    }

    /// <summary>
    /// Feature 0040, AC-13: a value from the page to a server's environment and through a turn. The keychain and that environment are the only
    /// places that have it: not a file of Saffron's or the user's, the database, a log line, an event, or what the agent was given.
    /// </summary>
    [Fact]
    public async Task A_value_the_user_enters_is_in_the_servers_environment_and_nowhere_else()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The servers are for Linux.");
        const string canary = "made-up-value-d08c";
        CancellationToken token = TestContext.Current.CancellationToken;
        Connection();
        await File.AppendAllTextAsync(ConnectionsPath, "    tools:\n      echo: allow\n", token);
        List<CommandReply> replies = [];
        _fixture.Provider.Enqueue(new FakeTurn().Session().CallConnection("c1", "notes__echo", """{"text":"hello"}""", replies).Emit(new TurnCompleted()));
        await _fixture.StartAsync();
        IConnectionSettings page = _fixture.Engine.Connections;
        int pid = 0;
        await foreach (ConnectionsState state in page.ObserveAsync(token))
        {
            ConnectionRow row = state.Groups[0].Connections.ShouldHaveSingleItem();
            JsonSerializer.Serialize(state).ShouldNotContain(canary);
            if (row.Values.Count == 0)
            {
                ConnectionChange saved = await page.SaveValueAsync(state.Groups[0].Version, row.Ref, "NOTES_KEY", new SecretText(canary), token);
                saved.Outcome.ShouldBe(ConnectionChangeOutcome.Done);
                (await page.RestartAsync(saved.Version!, row.Ref, cutOffCalls: false, token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
            }
            else if (row.ToolsListed)
            {
                row.State.ShouldBe(ConnectionRunState.Running);
                pid = int.Parse(_fixture.Column("SELECT pid FROM live_process").ShouldHaveSingleItem(), System.Globalization.CultureInfo.InvariantCulture);
                break;
            }
        }

        (await File.ReadAllTextAsync($"/proc/{pid}/environ", token)).Split('\0').ShouldContain("NOTES_KEY=" + canary);
        (await File.ReadAllTextAsync($"/proc/{pid}/cmdline", token)).ShouldNotContain(canary);
        await _fixture.RunThreadAsync();
        _fixture.Column("SELECT pid FROM live_process").ShouldBe([pid.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        await _fixture.CloseAsync();

        replies.ShouldHaveSingleItem().ShouldSatisfyAllConditions(reply => reply.Allowed.ShouldBeTrue(), reply => reply.Text.ShouldNotContain(canary));
        _fixture.Provider.Requests.ShouldHaveSingleItem().ConnectionTools.Select(tool => tool.ToString()).ShouldNotContain(text => text.Contains(canary));
        EngineFixture.FilesContaining(_fixture.Root, canary).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "NOTES_KEY").ShouldBeEmpty();
    }

    /// <summary>
    /// Feature 0040, AC-18 to AC-23, with the files on the disk and a real process: nothing starts before the user accepts, a file written while a call
    /// runs ends the server with no turn or press, and the call is marked as one that may have taken effect.
    /// </summary>
    [Fact]
    public async Task A_projects_server_runs_once_accepted_and_ends_when_its_file_is_written()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The servers are for Linux.");
        CancellationToken token = TestContext.Current.CancellationToken;
        string project = Directory.CreateDirectory(Path.Combine(_fixture.Root, "projects", "site")).FullName;
        string file = Path.Combine(project, AppIdentity.ProjectFolderName, ConnectionsFile.FileName);
        string[] arguments = ["-I", Path.Combine(AppContext.BaseDirectory, "Servers", "server.py"), _signals];
        WorkflowFiles.Write(file, $"connections:\n  notes:\n    command: /usr/bin/python3\n    args: {JsonSerializer.Serialize(arguments)}\n");
        string reached = Path.Combine(_signals, "reached");
        NamedPipe.Make(reached);
        await _fixture.StartAsync();
        string id = (await _fixture.Engine.Workspace.AddProjectAsync(project, token)).ShouldBeOfType<ProjectAdded>().ProjectId;
        ConnectionRef notes = new(id, "notes");
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hi."));
        ThreadId first = await StartAsync();
        await using (ThreadView before = _fixture.Observe(first))
        {
            await before.WaitForStateAsync(ThreadState.Done);
        }

        File.Exists(Path.Combine(_signals, "seen")).ShouldBeFalse();
        string digest = Core.Definitions.DefinitionStore.Hash(await File.ReadAllBytesAsync(file, token));
        (await _fixture.Engine.ProjectConnections.AcceptAsync(id, digest, token)).ShouldBe(ConnectionChange.Done);
        (await _fixture.Engine.Connections.SetAgentAsync(digest, notes, ConnectionAgentRef.Assistant, given: true, token)).ShouldBe(ConnectionChange.Done);
        _fixture.Column("SELECT pid FROM live_process").ShouldBeEmpty();
        List<CommandReply> replies = [];
        _fixture.Provider.Enqueue(new FakeTurn().Session().CallConnection("c1", "notes__never", "{}", replies).Emit(new TurnCompleted()));
        await using ThreadView view = _fixture.Observe(await StartAsync());
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await _fixture.Engine.Threads.AnswerAsync(view.Header!.Id, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, null, token)).ShouldBe(AnswerResult.Accepted);
        await NamedPipe.ReadAsync(reached, token);

        WorkflowFiles.Write(file, "connections:\n  notes:\n    command: /usr/bin/true\n");

        await view.WaitForStateAsync(ThreadState.Done);
        replies.ShouldHaveSingleItem().IsError.ShouldBeTrue();
        view.ToolCalls.Single().Tail.ShouldNotBeNull().ShouldContain("may have taken effect");
        await _fixture.CommittedAsync(() => _fixture.Column("SELECT pid FROM live_process").Count == 0, "the server's end");

        async Task<ThreadId> StartAsync() =>
            (await _fixture.Engine.Threads.StartAsync(new ProjectSource(id), "Do it", new Placement(WorkspaceKind.Checkout, null), token)).ShouldBeOfType<ThreadStarted>().Id;
    }

    [Fact]
    public async Task What_a_server_describes_badly_is_left_out_and_counted()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The servers are for Linux.");
        Connection("odd");
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hi."));
        await _fixture.StartAsync();

        await _fixture.RunThreadAsync();

        _fixture.Provider.Requests.ShouldHaveSingleItem().ConnectionTools.Select(tool => tool.Name).ShouldBe(["notes__good", ConnectionToolNames.For("notes", "send.mail")]);
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'connection_left_out'").ShouldBe(["""{"connection":"notes","code":"tools_left_out","tools":11}"""]);
    }

    /// <summary>ADR 0083, amendment 1: a server given a project's folder is not started, and the thread says why with nothing of the folder.</summary>
    [Theory]
    [InlineData(ConnectionCodes.FolderNotAllowed, false)]
    [InlineData(ConnectionCodes.FolderMayBeCode, true)]
    public async Task A_connection_refused_for_its_folder_is_left_out_and_the_thread_says_why(string code, bool asCode)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The servers are for Linux.");
        CancellationToken token = TestContext.Current.CancellationToken;
        string project = Directory.CreateDirectory(Path.Combine(_fixture.Root, "projects", Mark)).FullName;
        string script = Path.Combine(AppContext.BaseDirectory, "Servers", "server.py");
        ConnectionWith(asCode ? [project, script, _signals] : ["-I", script, _signals, project]);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hi."));
        await _fixture.StartAsync();
        (await _fixture.Engine.Workspace.AddProjectAsync(project, token)).ShouldBeOfType<ProjectAdded>();

        ThreadId thread = await _fixture.RunThreadAsync();

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
            string said = view.Items.OfType<ConnectionLeftOutItem>().ShouldHaveSingleItem().Text;
            said.ShouldBe("Connection notes left out. " + ConnectionCodes.Sentence(code));
            said.ShouldNotContain(Mark);
        }

        await _fixture.CloseAsync();
        _fixture.Provider.Requests.ShouldHaveSingleItem().ConnectionTools.ShouldBeEmpty();
        File.Exists(Path.Combine(_signals, "seen")).ShouldBeFalse();
        string payload = _fixture.Column("SELECT payload_json FROM event WHERE kind = 'connection_left_out'").ShouldHaveSingleItem()!;
        payload.ShouldBe($$"""{"connection":"notes","code":"{{code}}"}""");
    }

    private void Connection(bool web)
    {
        if (!web)
        {
            Connection();
            return;
        }

        _front = new WebFront("/usr/bin/python3", ["-I", Path.Combine(AppContext.BaseDirectory, "Servers", "server.py"), _signals]);
        WorkflowFiles.Write(ConnectionsPath, $"connections:\n  notes:\n    url: {_front.Address}\n    agents: [assistant]\n");
    }

    private void Connection(params string[] words) => ConnectionWith(["-I", Path.Combine(AppContext.BaseDirectory, "Servers", "server.py"), _signals, .. words]);

    private string ConnectionsPath => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName, ConnectionsFile.FileName);

    private void ConnectionWith(string[] arguments) => WorkflowFiles.Write(
        ConnectionsPath,
        $"connections:\n  notes:\n    command: /usr/bin/python3\n    args: {JsonSerializer.Serialize(arguments)}\n    agents: [assistant]\n");

    /// <summary>Every message the server was sent.</summary>
    private IEnumerable<string?> Methods() => File.ReadLines(Path.Combine(_signals, "seen")).Select(line => JsonElement.Parse(line).GetProperty("method").GetString());
}
