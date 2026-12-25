using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Workspace;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0042, AC-24, AC-25 and AC-31, as the engine puts it together. The rules are tested in <c>Saffron.Core.Tests</c>.</summary>
public sealed class ConnectionImportTests : IAsyncDisposable
{
    private const string File = """{"mcpServers":{"notes":{"command":"/opt/notes","env":{"TOKEN":"made-up-value-17aa"}}}}""";

    private readonly EngineFixture _fixture = new();
    private readonly FakeConnectionServers _servers = new();

    public ConnectionImportTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.ConnectionServers = _ => _servers;
        Directory.CreateDirectory(Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IConnectionImport Import => _fixture.Engine.ConnectionImport;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    /// <summary>The system's own opener says what a file is: opening a pipe nobody writes to would wait for good (its tests are with the platform's).</summary>
    [Fact]
    public async Task What_the_system_says_is_no_regular_file_is_not_read()
    {
        await _fixture.StartAsync();
        string pipe = Path.Combine(_fixture.Root, "settings.json");
        await System.IO.File.WriteAllTextAsync(pipe, File, Token);
        _fixture.Files.NotRegular(pipe);

        ConnectionImportRead read = await Import.ReadAsync(pipe, Token);

        read.Import.ShouldBeNull();
        read.Reason.ShouldNotBeNull().ShouldContain("regular file");
    }

    [Fact]
    public async Task What_is_in_a_project_is_said_to_be_an_agents_and_can_be_added_all_the_same()
    {
        await _fixture.StartAsync();
        string project = Directory.CreateDirectory(Path.Combine(_fixture.Root, "projects", "app")).FullName;
        (await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ShouldBeOfType<ProjectAdded>();
        string file = Path.Combine(project, ".mcp.json");
        await System.IO.File.WriteAllTextAsync(file, File, Token);

        ConnectionImport import = (await Import.ReadAsync(file, Token)).Import.ShouldNotBeNull();
        import.AgentsCanWrite.ShouldBeTrue();
        string version = await VersionAsync();
        ConnectionImportResult added = await Import.AddAsync(import.Id, version, [new ImportChoice(0, "notes")], Token);

        added.Change.IsDone.ShouldBeTrue();
        added.Added.ShouldHaveSingleItem().NeedsValues.ShouldBeEmpty();
        _servers.Asked.ShouldBeEmpty();
        (await System.IO.File.ReadAllTextAsync(file, Token)).ShouldBe(File);
        (await System.IO.File.ReadAllTextAsync(Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName, ConnectionsFile.FileName), Token)).ShouldNotContain("made-up");
        _fixture.Column("SELECT value_json FROM setting WHERE key LIKE 'connections.value.%'").ShouldHaveSingleItem().ShouldNotContain("made-up");
    }

    private async Task<string> VersionAsync()
    {
        await foreach (ConnectionsState state in _fixture.Engine.Connections.ObserveAsync(Token))
        {
            return state.Groups[0].Version;
        }

        throw new InvalidOperationException("No state.");
    }
}
