using System.Runtime.Versioning;
using System.Text.Json;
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

    public ConnectionRealServerTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.ConnectionServers = host => new McpConnectionServers(
            host with { Processes = new ProcFsProcessInspector() }, new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin", ["HOME"] = "/home/someone" });
        _signals = Directory.CreateDirectory(Path.Combine(_fixture.Root, "signals")).FullName;
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_servers_tools_are_offered_in_the_turn_and_a_call_is_made_and_answered()
    {
        await File.WriteAllTextAsync(Path.Combine(_signals, "said"), "Reads " + Mark, TestContext.Current.CancellationToken);
        Connection();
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

    private void Connection(params string[] words) => ConnectionWith(["-I", Path.Combine(AppContext.BaseDirectory, "Servers", "server.py"), _signals, .. words]);

    private string ConnectionsPath => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName, ConnectionsFile.FileName);

    private void ConnectionWith(string[] arguments) => WorkflowFiles.Write(
        ConnectionsPath,
        $"connections:\n  notes:\n    command: /usr/bin/python3\n    args: {JsonSerializer.Serialize(arguments)}\n    agents: [assistant]\n");

    /// <summary>Every message the server was sent.</summary>
    private IEnumerable<string?> Methods() => File.ReadLines(Path.Combine(_signals, "seen")).Select(line => JsonElement.Parse(line).GetProperty("method").GetString());
}
