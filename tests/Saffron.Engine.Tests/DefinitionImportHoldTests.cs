using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0009 (slice 3c): how a preview is held (ten minutes, one per place, let go when the dialog does not import),
/// and an import that stops part way (review 0001, 3c m-1, m-2, m-3).
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class DefinitionImportHoldTests : IAsyncDisposable
{
    private readonly ManualTimeProvider _time = new();

    private readonly EngineFixture _fixture;

    private readonly string _source;

    public DefinitionImportHoldTests()
    {
        _fixture = new EngineFixture(_time);
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        _source = Path.Combine(_fixture.Root, "source", ".claude");
        Write("agents/developer.md", "---\nname: developer\ndescription: Builds it.\n---\n\nBuild.\n");
        Write("agents/release.md", "---\nname: release\ndescription: Ships it.\n---\n\nShip.\n");
        Write("RULES.md", "# Rules\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string Folder => Path.GetDirectoryName(_source)!;

    public async ValueTask DisposeAsync()
    {
        string agents = Path.Combine(HomeRoot, "agents");
        if (Directory.Exists(agents))
        {
            File.SetUnixFileMode(agents, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        await _fixture.DisposeAsync();
    }

    private void Write(string relative, string text)
    {
        string file = Path.Combine(_source, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private async Task<ImportPreview> PreviewAsync(ThreadSource? into = null) =>
        (await Threads.PreviewImportAsync(into ?? new ScratchpadSource(), Folder, Token)).ShouldBeOfType<ImportPreview>();

    [Fact]
    public async Task A_preview_let_go_without_importing_can_no_longer_be_imported()
    {
        await _fixture.StartAsync();
        ImportPreview preview = await PreviewAsync();

        await Threads.DiscardImportAsync(preview.Id, Token);

        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBe(new ImportFailed(ImportRefusal.PreviewExpired));
        Directory.Exists(HomeRoot).ShouldBeFalse();
    }

    [Fact]
    public async Task A_preview_older_than_ten_minutes_imports_nothing()
    {
        await _fixture.StartAsync();
        ImportPreview preview = await PreviewAsync();

        _time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));

        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBe(new ImportFailed(ImportRefusal.PreviewExpired));
        Directory.Exists(HomeRoot).ShouldBeFalse();
    }

    [Fact]
    public async Task A_preview_ten_minutes_old_still_imports()
    {
        await _fixture.StartAsync();
        ImportPreview preview = await PreviewAsync();

        _time.Advance(TimeSpan.FromMinutes(10));

        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();
    }

    [Fact]
    public async Task A_new_preview_for_the_same_place_lets_go_of_the_one_before_and_not_another_places()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "app");
        Directory.CreateDirectory(project);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        ImportPreview first = await PreviewAsync();
        ImportPreview elsewhere = await PreviewAsync(new ProjectSource(projectId));

        ImportPreview second = await PreviewAsync();

        (await Threads.ImportAsync(first.Id, rewrite: false, Token)).ShouldBe(new ImportFailed(ImportRefusal.PreviewExpired));
        (await Threads.ImportAsync(elsewhere.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();
        (await Threads.ImportAsync(second.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();
    }

    [Fact]
    public async Task An_import_that_stops_part_way_names_what_was_written_and_keeps_its_origin()
    {
        await _fixture.StartAsync();
        string agents = Path.Combine(HomeRoot, "agents");
        Directory.CreateDirectory(agents);
        File.SetUnixFileMode(agents, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        ImportPreview preview = await PreviewAsync();

        ImportResult result = await Threads.ImportAsync(preview.Id, rewrite: false, Token);

        // The skill went in before the agents' folder refused a file: the result says so, and a later import can update it.
        ImportPartial partial = result.ShouldBeOfType<ImportPartial>();
        partial.Agents.ShouldBeEmpty();
        partial.Skills.ShouldBe(["engineering-rules"]);
        _fixture.Column("SELECT kind || ' ' || target FROM definition_import")
            .ShouldBe(["skill " + Path.Combine(HomeRoot, "skills", "engineering-rules")]);
    }

    [Fact]
    public async Task What_an_import_that_stopped_left_behind_is_removed_by_the_next()
    {
        await _fixture.StartAsync();
        string agents = Path.Combine(HomeRoot, "agents");
        string skills = Path.Combine(HomeRoot, "skills");
        Directory.CreateDirectory(agents);
        Directory.CreateDirectory(Path.Combine(skills, ".import-left", "rules"));
        await File.WriteAllTextAsync(Path.Combine(agents, ".import-left"), "half", Token);
        await File.WriteAllTextAsync(Path.Combine(skills, ".import-left", "rules", "a.md"), "half", Token);

        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: false, Token);

        Directory.EnumerateFileSystemEntries(agents).Select(Path.GetFileName).Order().ShouldBe(["developer.md", "release.md"]);
        Directory.EnumerateFileSystemEntries(skills).Select(Path.GetFileName).ShouldBe(["engineering-rules"]);
    }
}
