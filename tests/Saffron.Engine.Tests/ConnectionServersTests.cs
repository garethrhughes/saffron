using System.Text.Json;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0039, stream A: what the engine does for the servers behind connections. The servers themselves are
/// <c>Saffron.Mcp</c>'s and tested there; here they are a fake that notes what it is given and when it is ended.
/// </summary>
public sealed class ConnectionServersTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();
    private readonly List<string> _ended = [];
    private ConnectionHost? _host;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_servers_are_ended_at_quit_while_the_store_still_takes_that_their_process_is_gone()
    {
        _fixture.ConnectionServers = Servers;
        await _fixture.StartAsync();
        ProcessMark mark = new(new RunId("connection-1"), 4242, 4242, 77, "boot-0001");
        await _host.ShouldNotBeNull().Marks.NoteAsync(mark, Token);
        _fixture.Column("SELECT run_id || '/' || thread_id || '/' || pid || '/' || session_id || '/' || start_ticks || '/' || boot_id FROM live_process")
            .ShouldBe(["connection-1//4242/4242/77/boot-0001"]);

        await _fixture.Engine.StopAsync(Token);

        _ended.ShouldBe(["ended, 1 row before and 0 after"]);
    }

    [Fact]
    public async Task An_engine_that_never_became_ready_ends_them_too()
    {
        _fixture.ConnectionServers = Servers;
        _fixture.Create();

        await _fixture.Engine.StopAsync(Token);

        _ended.Count.ShouldBe(1);
    }

    /// <summary>AC-13: what a crash left of a server is ended by the sweep that ends a runtime's, though no thread owns it.</summary>
    [Fact]
    public async Task A_servers_process_that_outlived_a_crash_is_killed_at_the_next_start_and_its_folder_is_gone()
    {
        const uint Me = 1000;
        await _fixture.StartAsync();
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute("INSERT INTO live_process VALUES ('connection-1', '', 500, 500, 1000, 'boot-0001', 1)");
        _fixture.Processes.Add(new ProcessFacts(Environment.ProcessId, 1, Environment.ProcessId, Environment.ProcessId, Me, 1));
        _fixture.Processes.Add(new ProcessFacts(501, 1, 500, 500, Me, 1001));
        string folder = _fixture.Paths.ConnectionDirectory("notes");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "left"), "x", Token);

        // As a server can leave it.
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        await _fixture.StartAsync();

        _fixture.Processes.IsAlive(501).ShouldBeFalse();
        _fixture.Column("SELECT count(*) FROM live_process").ShouldBe(["0"]);
        Directory.Exists(_fixture.Paths.ConnectionRoot).ShouldBeFalse();
    }

    [Fact]
    public async Task Deleting_a_thread_leaves_a_servers_process_alone()
    {
        const uint Me = 1000;
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync("Hello");
        _fixture.Processes.Add(new ProcessFacts(Environment.ProcessId, 1, Environment.ProcessId, Environment.ProcessId, Me, 1));
        _fixture.Processes.Add(new ProcessFacts(700, 1, 700, 700, Me, 50));
        await _fixture.Store.WriteAsync(new WriteCommand([new NoteLiveProcess(new LiveProcessRecord("connection-1", string.Empty, 700, 700, 50, "boot-0001", DateTimeOffset.UnixEpoch))], Flush: true), Token);

        await _fixture.Engine.Threads.DeleteAsync(thread, Token);

        _fixture.Processes.IsAlive(700).ShouldBeTrue();
        _fixture.Column("SELECT count(*) FROM live_process").ShouldBe(["1"]);
    }

    /// <summary>Windows and macOS until slice 9: no connection runs, and nothing is thrown for asking.</summary>
    [Fact]
    public async Task Where_a_head_gives_no_servers_every_connection_is_refused()
    {
        await using UnavailableConnectionServers none = new();
        none.CanRun.ShouldBeFalse();
        using JsonDocument input = JsonDocument.Parse("{}");

        ConnectionOffer offer = (await none.OfferAsync([ConnectionRef.User("notes")], Token)).ShouldHaveSingleItem();
        (offer.Connection.Id, offer.Tools.Count, offer.Problem).ShouldBe(("notes", 0, ConnectionCodes.Unavailable));
        (await none.CallAsync(ConnectionRef.User("notes"), "search", "version", input.RootElement, _ => Task.FromResult<string?>(null), _ => { }, Token)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Unavailable));
    }

    /// <summary>
    /// Infosec over stream A, F-1: a project added before Saffron refused such a folder is still there and still works, and the file is
    /// then one its agents can write, so it gives no connection.
    /// </summary>
    [Fact]
    public async Task A_project_already_added_at_Saffrons_folder_in_home_stays_and_takes_the_connections_away()
    {
        string folder = await WriteConnectionsAsync();
        await _fixture.StartAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new InsertProject(Project(folder))], Flush: true), Token);
        _fixture.ConnectionServers = Servers;

        await _fixture.RestartAsync();

        ConnectionsRead read = await _host.ShouldNotBeNull().Definitions.ReadAsync(projectId: null, Token);
        (read.Connections.Count, read.Problems.Count).ShouldBe((0, 1));
        (await _fixture.Engine.Workspace.RemoveProjectAsync("old", Token)).ShouldBe(RemoveProjectResult.Removed);
        (await _host.Definitions.ReadAsync(projectId: null, Token)).Connections.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_project_added_while_servers_run_tells_them_and_takes_the_connections_away()
    {
        await WriteConnectionsAsync("around/home");
        _fixture.ConnectionServers = Servers;
        await _fixture.StartAsync();
        int told = 0;
        _host.ShouldNotBeNull().Agents.Changed += () => told++;
        (await _host.Definitions.ReadAsync(projectId: null, Token)).Connections.Count.ShouldBe(1);

        (await _fixture.Engine.Workspace.AddProjectAsync(Path.Combine(_fixture.Root, "around"), Token)).ShouldBeOfType<ProjectAdded>();

        told.ShouldBe(1);
        (await _host.Definitions.ReadAsync(projectId: null, Token)).Connections.ShouldBeEmpty();
    }

    /// <summary>Feature 0040, AC-11: a project's agents can have made what is there, so it is not Saffron's to delete, and at start the projects are known before Saffron looks.</summary>
    [Fact]
    public async Task At_start_nothing_is_cleared_where_a_projects_agents_can_write()
    {
        string left = Path.Combine(await WriteConnectionsAsync("around/home"), ".connections-0123456789abcdef0123456789abcdef");
        await _fixture.StartAsync();
        (await _fixture.Engine.Workspace.AddProjectAsync(Path.Combine(_fixture.Root, "around"), Token)).ShouldBeOfType<ProjectAdded>();
        await File.WriteAllTextAsync(left, "connections: {}", Token);

        await _fixture.RestartAsync();

        File.Exists(left).ShouldBeTrue();
    }

    [Fact]
    public async Task The_worktrees_and_the_Scratchpads_are_agents_folders_too()
    {
        _fixture.ConnectionServers = Servers;
        await _fixture.StartAsync();

        AgentFolders agents = _host.ShouldNotBeNull().Agents;
        agents.Reach(Path.Combine(_fixture.Paths.WorktreeRoot, "p", "t", "server.py")).ShouldBeTrue();
        agents.Reach(Path.Combine(_fixture.Paths.ScratchRoot, "t", "server.py")).ShouldBeTrue();
        agents.Reach(Path.Combine(_fixture.Root, "server.py")).ShouldBeFalse();
    }

    private async Task<string> WriteConnectionsAsync(string home = "home")
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, home);
        string folder = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, ConnectionsFile.FileName), "connections:\n  good:\n    command: good\n", Token);
        return folder;
    }

    private ProjectRecord Project(string folder)
    {
        FileIdentity identity = _fixture.Files.Read(folder).ShouldNotBeNull();
        return new ProjectRecord("old", folder, "old", identity.Device, identity.Inode, 0, DateTimeOffset.UnixEpoch);
    }

    private FakeServers Servers(ConnectionHost host)
    {
        _host = host;
        return new FakeServers(async () =>
        {
            if (!File.Exists(_fixture.Paths.DatabaseFile))
            {
                _ended.Add("ended");
                return;
            }

            string before = _fixture.Column("SELECT count(*) FROM live_process").Single();
            await host.Marks.ForgetAsync(new RunId("connection-1"));
            _ended.Add($"ended, {before} row before and {_fixture.Column("SELECT count(*) FROM live_process").Single()} after");
        });
    }

    private sealed class FakeServers(Func<Task> ended) : IConnectionServers
    {
        public bool CanRun => true;

        public string? WhereIs(string command) => null;

        public string? UsualPlaceOf(string command) => null;

        public Task<IReadOnlyList<ConnectionOffer>> OfferAsync(IReadOnlyCollection<ConnectionRef> connections, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ConnectionCallResult> CallAsync(ConnectionRef connection, string tool, string version, JsonElement input, Func<CancellationToken, Task<string?>> refusal, Action<ConnectionCallResult> outcome, CancellationToken cancellationToken) => throw new NotSupportedException();

        public event Action? Changed
        {
            add { }
            remove { }
        }

        public IReadOnlyList<ConnectionServerStatus> Statuses => [];

        public Task<bool> RestartAsync(ConnectionRef connection, bool cutOffCalls, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Excuse(ConnectionRef connection, string code)
        {
        }

        public void ValuesChanged(ConnectionRef connection) => throw new NotSupportedException();

        public Task EndAsync(ConnectionRef connection, bool forget, CancellationToken cancellationToken) => throw new NotSupportedException();

        public async ValueTask DisposeAsync() => await ended();
    }
}
