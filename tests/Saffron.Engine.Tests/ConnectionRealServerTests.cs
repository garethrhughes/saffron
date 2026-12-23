using System.Runtime.Versioning;
using System.Text.Json;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Connections;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Mcp;
using Saffron.Platform.Linux.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0039, stream B, end to end but for the CLI: the user's file, the engine, stream A's servers and its test server as a real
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
    public async Task A_servers_tools_are_offered_in_the_turn_and_no_call_reaches_it()
    {
        await File.WriteAllTextAsync(Path.Combine(_signals, "said"), "Reads " + Mark, TestContext.Current.CancellationToken);
        Connection();
        List<CommandReply> replies = [];
        _fixture.Provider.Enqueue(new FakeTurn().Session().CallConnection("c1", "notes__echo", """{"text":"hello"}""", replies).Emit(new TurnCompleted()));
        await _fixture.StartAsync();

        await _fixture.RunThreadAsync();
        await _fixture.CloseAsync();

        IReadOnlyList<OfferedTool> offered = _fixture.Provider.Requests.ShouldHaveSingleItem().ConnectionTools;
        offered.Single(tool => tool.Name == "notes__facts").Description.ShouldBe("Reads " + Mark);
        offered.Single(tool => tool.Name == "notes__echo").InputSchema.GetRawText().ShouldContain("properties");
        replies.ShouldHaveSingleItem().ShouldBe(new CommandReply("Saffron can't use a connection's tools yet. Nothing was sent.", IsError: true, Allowed: false));
        string?[] sent = [.. Methods()];
        sent.ShouldContain("tools/list");
        sent.ShouldNotContain("tools/call");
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

    private void Connection(params string[] words) => WorkflowFiles.Write(
        Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName, ConnectionsFile.FileName),
        $"connections:\n  notes:\n    command: /usr/bin/python3\n    args: {JsonSerializer.Serialize((string[])["-I", Path.Combine(AppContext.BaseDirectory, "Servers", "server.py"), _signals, .. words])}\n    agents: [assistant]\n");

    /// <summary>Every message the server was sent.</summary>
    private IEnumerable<string?> Methods() => File.ReadLines(Path.Combine(_signals, "seen")).Select(line => JsonElement.Parse(line).GetProperty("method").GetString());
}
