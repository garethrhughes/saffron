using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0009 (slice 3c): a preview that writes nothing, an import into the project's or the home <c>.saffron/</c>,
/// importing again, the origin kept, and a run of an imported agent (AC-1, AC-6 to AC-8, AC-10, against the engine).
/// </summary>
public sealed class DefinitionImportTests : IAsyncDisposable
{
    private const string Marker = "IMPORT-MARKER-51c3";

    private readonly EngineFixture _fixture = new();

    private readonly string _source;

    public DefinitionImportTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        _source = Path.Combine(_fixture.Root, "source", ".claude");
        Write("agents/developer.md", $"---\nname: developer\ndescription: Builds it.\ntools: Read, Edit, WebFetch\n---\n\n{Marker}. Read [rules](../RULES.md). Then git push.\n");
        Write("agents/release.md", "---\nname: release\ndescription: Ships it.\n---\n\nShip.\n");
        Write("agents/jira-feature.md", "---\nname: jira-feature\ndescription: Drives.\n---\n\nDrive.\n");
        Write("RULES.md", "# Rules\n\nCompare with `<base>...HEAD`.\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private void Write(string relative, string text)
    {
        string file = Path.Combine(_source, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private async Task<ImportPreview> PreviewAsync(ThreadSource? into = null) =>
        (await Threads.PreviewImportAsync(into ?? new ScratchpadSource(), Path.GetDirectoryName(_source)!, Token)).ShouldBeOfType<ImportPreview>();

    [Fact]
    public async Task The_preview_writes_nothing_and_says_what_an_import_would_do()
    {
        await _fixture.StartAsync();

        ImportPreview preview = await PreviewAsync();

        preview.From.ShouldBe("source");
        preview.Into.ShouldBe(ImportTarget.EveryProject);
        preview.Agents.ShouldBe(["developer", "release"]);
        preview.Skills.ShouldBe(["engineering-rules"]);
        preview.ConflictLines.ShouldBe(2);
        preview.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.Orchestrator, "jira-feature"));
        preview.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.ToolsLeftOut, "developer", "WebFetch"));
        preview.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.SummaryOnly, "release"));
        Directory.Exists(HomeRoot).ShouldBeFalse();
    }

    [Theory]
    [InlineData("tools: Grep, Glob, Bash")]
    [InlineData("disallowedTools: Read, Write, Edit")]
    public async Task An_imported_agent_without_read_loads_without_the_shared_skill(string line)
    {
        // Review of the 0001 fixes, item 1 (feature 0009 AC-2, what is written loads): Read is never added, so the shared
        // skill is left off and the preview says so.
        Write("agents/scout.md", $"---\nname: scout\ndescription: Looks around.\n{line}\n---\n\nLook. Read [rules](../RULES.md).\n");
        await _fixture.StartAsync();
        ImportPreview preview = await PreviewAsync();
        preview.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.SharedSkillLeftOut, "scout"));

        (await Threads.ImportAsync(preview.Id, rewrite: true, Token)).ShouldBeOfType<ImportDone>();

        IReadOnlyList<AgentChoice> agents = await Threads.ListAgentsAsync(new ScratchpadSource(), Token);
        agents.Single(agent => agent.Name == "scout").CanChoose.ShouldBeTrue();
        string scout = await File.ReadAllTextAsync(Path.Combine(HomeRoot, "agents", "scout.md"), Token);
        scout.ShouldNotContain("skills:");
        scout.ShouldNotContain("Read,");
    }

    [Theory]
    [InlineData("tools: Write, Grep", "tools: [Grep, Write]")]
    [InlineData("disallowedTools: Read", "tools: [Grep, Glob, Edit, Write, Bash]")]
    public async Task An_imported_agent_that_writes_without_read_is_written_as_it_is_and_shows_its_problem(string line, string written)
    {
        // Feature 0032, AC-3 (ADR 0073, point 2): the preview says so, the file is written with the source's tools, Read is
        // never added, and the agent then shows the load problem.
        Write("agents/scout.md", $"---\nname: scout\ndescription: Looks around.\n{line}\n---\n\nLook.\n");
        await _fixture.StartAsync();
        ImportPreview preview = await PreviewAsync();
        preview.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.WritesWithoutRead, "scout"));
        preview.Agents.ShouldContain("scout");

        (await Threads.ImportAsync(preview.Id, rewrite: true, Token)).ShouldBeOfType<ImportDone>();

        string scout = await File.ReadAllTextAsync(Path.Combine(HomeRoot, "agents", "scout.md"), Token);
        scout.ShouldContain(written + "\n");
        AgentChoice choice = (await Threads.ListAgentsAsync(new ScratchpadSource(), Token)).Single(agent => agent.Name == "scout");
        choice.Unavailable.ShouldNotBeNull().ShouldEndWith("An agent that can write or edit files needs Read too: add Read to tools.");
    }

    [Fact]
    public async Task The_previews_names_are_cleaned_of_hidden_characters_before_they_leave_the_engine()
    {
        // Infosec L-5: a tag character (outside the BMP), a line separator and a bidi isolate in the folder's name and a
        // tool's name are drawn as U+FFFD, by the rule the diff and the permission card share.
        await _fixture.StartAsync();
        string folder = Path.Combine(_fixture.Root, "sou\U000E0041rce\u2028x");
        string agent = Path.Combine(folder, ".claude", "agents", "builder.md");
        Directory.CreateDirectory(Path.GetDirectoryName(agent)!);
        await File.WriteAllTextAsync(agent, "---\nname: builder\ndescription: Builds it.\ntools: Read, Web\u2066Fetch\n---\n\nBuild.\n", Token);

        ImportPreview preview = (await Threads.PreviewImportAsync(new ScratchpadSource(), folder, Token)).ShouldBeOfType<ImportPreview>();

        preview.From.ShouldBe("sou\uFFFDrce\uFFFDx");
        preview.Notices.Single(notice => notice.Kind == ImportNoticeKind.ToolsLeftOut).Detail.ShouldBe("Web\uFFFDFetch");
    }

    [Fact]
    public async Task The_preview_names_the_shared_skill_and_each_file_with_conflicting_lines()
    {
        await _fixture.StartAsync();

        ImportPreview preview = await PreviewAsync();

        preview.SharedSkill.ShouldBe("engineering-rules");
        preview.Notices.Where(notice => notice.Kind == ImportNoticeKind.ConflictingLines).ShouldBe(
            [new ImportNotice(ImportNoticeKind.ConflictingLines, "engineering-rules", "1"), new ImportNotice(ImportNoticeKind.ConflictingLines, "developer", "1")],
            ignoreOrder: true);
    }

    [Fact]
    public async Task An_import_into_the_home_folder_is_offered_to_a_thread_and_runs()
    {
        await _fixture.StartAsync();
        ImportPreview preview = await PreviewAsync();

        ImportDone done = (await Threads.ImportAsync(preview.Id, rewrite: true, Token)).ShouldBeOfType<ImportDone>();
        done.Agents.Order().ShouldBe(["developer", "release"]);
        done.Skills.ShouldBe(["engineering-rules"]);

        IReadOnlyList<AgentChoice> agents = await Threads.ListAgentsAsync(new ScratchpadSource(), Token);
        agents.Where(agent => agent.Origin == AgentOrigin.EveryProject).Select(agent => (agent.Name, agent.CanChoose)).ShouldBe([("developer", true), ("release", true)]);
        string developer = await File.ReadAllTextAsync(Path.Combine(HomeRoot, "agents", "developer.md"), Token);
        developer.ShouldContain("tools: [Read, Edit]");
        developer.ShouldContain("> **In Saffron.**");
        developer.ShouldContain("](engineering-rules/RULES.md)");
        (await File.ReadAllTextAsync(Path.Combine(HomeRoot, "skills", "engineering-rules", "RULES.md"), Token)).ShouldContain("Compare with `HEAD`.");

        // The imported developer runs and returns its declared JSON (AC-11 against the fake provider).
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Done","files_changed":[],"tests":"not_run","touches_security":false,"pr_draft":[]}"""));
        StartThreadResult started = await Threads.StartAsync(new ScratchpadSource(), "Change nothing", new Placement(WorkspaceKind.Scratchpad, null), "developer", Token);
        await using ThreadView view = _fixture.Observe(started.ShouldBeOfType<ThreadStarted>().Id);
        await view.WaitForStateAsync(ThreadState.Done);
        view.Items.OfType<ReturnedItem>().ShouldHaveSingleItem().Fields.Count.ShouldBe(5);
        _fixture.Provider.Requests[0].GrantedTools.ShouldBe(["Read", "Edit"]);
    }

    [Fact]
    public async Task Import_as_written_adds_no_note_and_changes_no_line()
    {
        await _fixture.StartAsync();

        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: false, Token);

        string developer = await File.ReadAllTextAsync(Path.Combine(HomeRoot, "agents", "developer.md"), Token);
        developer.ShouldNotContain("In Saffron.");
        (await File.ReadAllTextAsync(Path.Combine(HomeRoot, "skills", "engineering-rules", "RULES.md"), Token)).ShouldContain("<base>...HEAD");
    }

    [Fact]
    public async Task Into_a_project_the_files_go_to_its_folder_and_the_origin_is_kept()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "app");
        Directory.CreateDirectory(project);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;

        ImportPreview preview = await PreviewAsync(new ProjectSource(projectId));
        preview.Into.ShouldBe(ImportTarget.Project);
        preview.ProjectName.ShouldBe("app");
        await Threads.ImportAsync(preview.Id, rewrite: false, Token);

        File.Exists(Path.Combine(project, AppIdentity.ProjectFolderName, "agents", "developer.md")).ShouldBeTrue();
        string root = Path.Combine(project, AppIdentity.ProjectFolderName) + Path.DirectorySeparatorChar;
        _fixture.Column("SELECT kind || ' ' || target || ' ' || rewritten FROM definition_import ORDER BY target")
            .Select(row => row.Replace(root, string.Empty, StringComparison.Ordinal))
            .ShouldBe(["agent agents/developer.md 0", "agent agents/release.md 0", "skill skills/engineering-rules 0"]);
        _fixture.Column("SELECT source FROM definition_import WHERE kind = 'agent' ORDER BY target")
            .ShouldBe([Path.Combine(_source, "agents", "developer.md"), Path.Combine(_source, "agents", "release.md")]);
    }

    [Fact]
    public async Task Each_origin_keeps_the_sources_hash_the_written_hash_and_the_time()
    {
        // AC-8: the source file and its hash, the written file's hash, and the time, for each file written.
        await _fixture.StartAsync();
        long before = _fixture.Time.GetUtcNow().ToUnixTimeMilliseconds();

        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: true, Token);

        string target = Path.Combine(HomeRoot, "agents", "release.md");
        string source = Path.Combine(_source, "agents", "release.md");
        string row = _fixture.Column($"SELECT source_hash || ' ' || written_hash || ' ' || rewritten || ' ' || imported_at FROM definition_import WHERE target = '{target}'").ShouldHaveSingleItem();
        string[] columns = row.Split(' ');
        columns[0].ShouldBe(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(source, Token))));
        columns[1].ShouldBe(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(target, Token))));
        columns[2].ShouldBe("1");
        long.Parse(columns[3], System.Globalization.CultureInfo.InvariantCulture).ShouldBeInRange(before, _fixture.Time.GetUtcNow().ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task An_import_never_writes_in_the_folder_it_reads()
    {
        await _fixture.StartAsync();
        Dictionary<string, string> before = Directory.EnumerateFiles(_source, "*", SearchOption.AllDirectories).ToDictionary(file => file, File.ReadAllText);

        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: true, Token);

        Directory.EnumerateFiles(_source, "*", SearchOption.AllDirectories).ToDictionary(file => file, File.ReadAllText).ShouldBe(before, ignoreOrder: true);
    }

    [Fact]
    public async Task The_origin_of_a_file_gone_from_its_root_is_forgotten_at_the_next_import()
    {
        // Data inventory, "Import origins": the row goes when the next import into that root finds its target gone.
        await _fixture.StartAsync();
        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: false, Token);
        File.Delete(Path.Combine(HomeRoot, "agents", "release.md"));
        File.Delete(Path.Combine(_source, "agents", "release.md"));
        Write("agents/developer.md", "---\nname: developer\ndescription: Builds it, newer.\n---\n\nNewer.\n");

        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: false, Token);

        _fixture.Column("SELECT target FROM definition_import ORDER BY target")
            .Select(target => Path.GetRelativePath(HomeRoot, target).Replace(Path.DirectorySeparatorChar, '/'))
            .ShouldBe(["agents/developer.md", "skills/engineering-rules"]);
    }

    [Fact]
    public async Task Importing_again_updates_an_unchanged_file_and_keeps_a_changed_or_foreign_one()
    {
        await _fixture.StartAsync();
        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: false, Token);
        await File.AppendAllTextAsync(Path.Combine(HomeRoot, "agents", "release.md"), "\nMine.\n", Token);
        Write("agents/reviewer.md", "---\nname: reviewer\ndescription: Reviews.\n---\n\nReview.\n");
        await File.WriteAllTextAsync(Path.Combine(HomeRoot, "agents", "reviewer.md"), "---\nname: reviewer\ndescription: My own.\n---\n\nMine.\n", Token);
        Write("agents/developer.md", "---\nname: developer\ndescription: Builds it, newer.\n---\n\nNewer.\n");

        ImportPreview again = await PreviewAsync();

        again.Agents.ShouldBe(["developer"]);
        again.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.KeptChanged, "release"));
        again.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.KeptNotImported, "reviewer"));
        await Threads.ImportAsync(again.Id, rewrite: false, Token);
        (await File.ReadAllTextAsync(Path.Combine(HomeRoot, "agents", "developer.md"), Token)).ShouldContain("Builds it, newer.");
        (await File.ReadAllTextAsync(Path.Combine(HomeRoot, "agents", "release.md"), Token)).ShouldContain("Mine.");
        (await File.ReadAllTextAsync(Path.Combine(HomeRoot, "agents", "reviewer.md"), Token)).ShouldContain("My own.");
    }

    [Fact]
    public async Task Import_again_of_the_shared_skill_updates_that_skill_and_nothing_else()
    {
        // Review 0001, 3e step 2 M-1: the shared skill's recorded source is the whole folder, which also holds agents.
        await _fixture.StartAsync();
        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: false, Token);
        Write("RULES.md", "# Rules\n\nNewer rules.\n");
        Write("agents/developer.md", "---\nname: developer\ndescription: Builds it, newer.\n---\n\nNewer.\n");
        DefinitionRef shared = new(DefinitionKind.Skill, "engineering-rules", AgentOrigin.EveryProject);

        ImportPreview again = (await Threads.PreviewImportAgainAsync(new ScratchpadSource(), shared, Token)).ShouldBeOfType<ImportPreview>();
        again.Agents.ShouldBeEmpty();
        again.Skills.ShouldBe(["engineering-rules"]);
        (await Threads.ImportAsync(again.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        (await File.ReadAllTextAsync(Path.Combine(HomeRoot, "skills", "engineering-rules", "RULES.md"), Token)).ShouldContain("Newer rules.");
        (await File.ReadAllTextAsync(Path.Combine(HomeRoot, "agents", "developer.md"), Token)).ShouldNotContain("newer");
    }

    [Fact]
    public async Task Import_again_from_a_folder_that_no_longer_holds_the_skill_is_refused_and_writes_nothing()
    {
        await _fixture.StartAsync();
        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: false, Token);
        File.Delete(Path.Combine(_source, "RULES.md"));
        DefinitionRef shared = new(DefinitionKind.Skill, "engineering-rules", AgentOrigin.EveryProject);

        ImportRefused refused = (await Threads.PreviewImportAgainAsync(new ScratchpadSource(), shared, Token)).ShouldBeOfType<ImportRefused>();

        refused.Detail.ShouldBe("The source no longer holds the skill engineering-rules.");
    }

    [Fact]
    public async Task Import_again_of_a_skill_from_the_folders_skills_updates_that_skill_and_nothing_else()
    {
        Write("skills/talk/SKILL.md", "---\nname: talk\ndescription: Talk less.\n---\n\nFew words.\n");
        await _fixture.StartAsync();
        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: false, Token);
        Write("skills/talk/SKILL.md", "---\nname: talk\ndescription: Talk less.\n---\n\nFewer words.\n");
        DefinitionRef talk = new(DefinitionKind.Skill, "talk", AgentOrigin.EveryProject);

        ImportPreview again = (await Threads.PreviewImportAgainAsync(new ScratchpadSource(), talk, Token)).ShouldBeOfType<ImportPreview>();
        again.Agents.ShouldBeEmpty();
        again.Skills.ShouldBe(["talk"]);
        (await Threads.ImportAsync(again.Id, rewrite: false, Token)).ShouldBeOfType<ImportDone>();

        (await File.ReadAllTextAsync(Path.Combine(HomeRoot, "skills", "talk", "SKILL.md"), Token)).ShouldContain("Fewer words.");
    }

    [Fact]
    public async Task A_skill_in_the_folders_skills_whose_name_is_not_its_folders_is_not_imported()
    {
        // So Import again never meets a skills/<folder>/ skill whose name: differs from its folder: the first import refuses it.
        Write("skills/talk/SKILL.md", "---\nname: caveman\ndescription: Talk less.\n---\n\nFew words.\n");
        await _fixture.StartAsync();

        ImportPreview preview = await PreviewAsync();

        preview.Skills.ShouldBe(["engineering-rules"]);
        preview.Notices.ShouldContain(notice => notice.Kind == ImportNoticeKind.Problem && notice.Name == "talk");
    }

    [Fact]
    public async Task A_source_changed_since_the_preview_writes_nothing()
    {
        await _fixture.StartAsync();
        ImportPreview preview = await PreviewAsync();
        Write("agents/release.md", "---\nname: release\ndescription: Ships it, changed.\n---\n\nShip.\n");

        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBe(new ImportFailed(ImportRefusal.SourceChanged));
        (await Threads.ImportAsync(preview.Id, rewrite: false, Token)).ShouldBe(new ImportFailed(ImportRefusal.PreviewExpired));
        Directory.Exists(HomeRoot).ShouldBeFalse();
    }

    [Fact]
    public async Task A_linked_target_is_refused_and_nothing_is_written_through_it()
    {
        await _fixture.StartAsync();
        string elsewhere = Path.Combine(_fixture.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(HomeRoot);
        Directory.CreateSymbolicLink(Path.Combine(HomeRoot, "agents"), elsewhere);

        (await Threads.PreviewImportAsync(new ScratchpadSource(), Path.GetDirectoryName(_source)!, Token)).ShouldBe(new ImportRefused(ImportRefusal.TargetUnwritable));
        Directory.EnumerateFileSystemEntries(elsewhere).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_folder_with_nothing_to_import_says_so()
    {
        await _fixture.StartAsync();
        string empty = Path.Combine(_fixture.Root, "empty");
        Directory.CreateDirectory(empty);

        // The folder the person picked, as their path, so the dialog can say where it looked (DQ-106; it was the folder's
        // own name under DQ-87). Outside the home folder it is the whole path.
        (await Threads.PreviewImportAsync(new ScratchpadSource(), empty, Token)).ShouldBe(new ImportRefused(ImportRefusal.NothingToImport, empty));
    }

    [Fact]
    public async Task No_content_or_path_reaches_a_log()
    {
        await _fixture.StartAsync();
        await Threads.ImportAsync((await PreviewAsync()).Id, rewrite: true, Token);
        await _fixture.Engine.StopAsync(Token);

        foreach (string file in Directory.EnumerateFiles(_fixture.LogDirectory))
        {
            string log = await File.ReadAllTextAsync(file, Token);
            log.ShouldNotContain(Marker);
            log.ShouldNotContain(_source);
            log.ShouldContain("Imported {Agents} agents");
        }
    }
}
