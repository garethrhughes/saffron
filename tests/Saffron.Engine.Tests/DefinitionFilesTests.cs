using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0010 (slice 3d): the Agents and skills destination's files against the engine: listed for a place, opened as
/// text, saved only when Saffron's parser loads them and never over a change made on disk (AC-2 to AC-4, AC-7, AC-9).
/// </summary>
public sealed class DefinitionFilesTests : IAsyncDisposable
{
    private const string Developer = "---\nname: developer\ndescription: Builds it.\nmodel: fake-large\ntools: [Read, Edit]\n---\n\nBuild it.\n";

    private readonly EngineFixture _fixture = new();

    public DefinitionFilesTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        Write("agents/developer.md", Developer);
        Write("agents/broken.md", "no front matter\n");
        Write("skills/ci-local/SKILL.md", "---\nname: ci-local\ndescription: Run CI.\n---\n\nRun it.\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private static readonly ThreadSource Place = new ScratchpadSource();

    private static readonly DefinitionRef DeveloperRef = new(DefinitionKind.Agent, "developer", AgentOrigin.EveryProject);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private void Write(string relative, string text)
    {
        string file = Path.Combine(HomeRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(HomeRoot, relative.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public async Task The_place_lists_its_agents_with_their_models_and_problems_and_its_skills()
    {
        await _fixture.StartAsync();

        DefinitionCatalog catalog = await Threads.ListDefinitionsAsync(Place, Token);

        catalog.ProjectName.ShouldBeNull();
        catalog.Agents.Select(row => (row.Ref.Name, row.Model, row.Problem is null)).ShouldBe([("broken", null, false), ("developer", "fake-large", true)]);
        catalog.Skills.ShouldHaveSingleItem().Ref.ShouldBe(new DefinitionRef(DefinitionKind.Skill, "ci-local", AgentOrigin.EveryProject));
    }

    /// <summary>Review 0001, 3d M1: a row says whether its problem is the hiding, which a save does not clear, or a load problem.</summary>
    [Fact]
    public async Task A_row_hidden_by_the_projects_of_the_same_name_says_so_and_a_broken_row_does_not()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(project);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        string projectRoot = Path.Combine(project, AppIdentity.ProjectFolderName);
        Directory.CreateDirectory(Path.Combine(projectRoot, "agents"));
        File.WriteAllText(Path.Combine(projectRoot, "agents", "developer.md"), Developer);
        Directory.CreateDirectory(Path.Combine(projectRoot, "skills", "ci-local"));
        File.WriteAllText(Path.Combine(projectRoot, "skills", "ci-local", "SKILL.md"), "---\nname: ci-local\ndescription: Run CI.\n---\n\nRun it.\n");

        DefinitionCatalog catalog = await Threads.ListDefinitionsAsync(new ProjectSource(projectId), Token);

        catalog.Agents.Select(row => (row.Ref.Name, row.Ref.Origin, row.Hidden, row.Problem is null)).ShouldBe(
            [("developer", AgentOrigin.Project, false, true), ("broken", AgentOrigin.EveryProject, false, false), ("developer", AgentOrigin.EveryProject, true, false)],
            ignoreOrder: true);
        catalog.Skills.Select(row => (row.Ref.Origin, row.Hidden)).ShouldBe([(AgentOrigin.Project, false), (AgentOrigin.EveryProject, true)]);
    }

    [Fact]
    public async Task A_file_opens_as_its_text_with_its_shown_path_and_version()
    {
        await _fixture.StartAsync();

        DefinitionDocument document = (await Threads.ReadDefinitionAsync(Place, DeveloperRef, Token)).ShouldNotBeNull();

        document.Text.ShouldBe(Developer);
        document.ShownPath.ShouldBe($"~/{AppIdentity.GlobalFolderName}/agents/developer.md");
        document.Problem.ShouldBeNull();
        DefinitionDocument skill = (await Threads.ReadDefinitionAsync(Place, new DefinitionRef(DefinitionKind.Skill, "ci-local", AgentOrigin.EveryProject), Token)).ShouldNotBeNull();
        skill.ShownPath.ShouldEndWith("/skills/ci-local/SKILL.md");
        (await Threads.ReadDefinitionAsync(Place, new DefinitionRef(DefinitionKind.Agent, "broken", AgentOrigin.EveryProject), Token))!.Problem!.ShouldContain("line 1");
        (await Threads.ReadDefinitionAsync(Place, DeveloperRef with { Name = "../escape" }, Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_file_that_does_not_load_opens_with_the_line_its_problem_names()
    {
        Write("skills/long/SKILL.md", "---\nname: long\ndescription: " + new string('d', 1025) + "\n---\n\nBody.\n");
        await _fixture.StartAsync();

        DefinitionDocument document = (await Threads.ReadDefinitionAsync(Place, new DefinitionRef(DefinitionKind.Skill, "long", AgentOrigin.EveryProject), Token))!;

        (document.Problem is not null, document.ProblemLine).ShouldBe((true, 3));
    }

    [Fact]
    public async Task Save_writes_only_text_that_loads_and_never_over_a_change_on_disk()
    {
        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadDefinitionAsync(Place, DeveloperRef, Token))!;

        DefinitionNotSaved problem = (await Threads.SaveDefinitionAsync(Place, DeveloperRef, "---\nname: developer\n---\n", document.Version, Token)).ShouldBeOfType<DefinitionNotSaved>();
        problem.Reason.ShouldBe(DefinitionSaveRefusal.Problem);
        // The line apart from the reason, so the editor can mark it (DQ-88).
        problem.Line.ShouldNotBeNull();
        problem.Detail.ShouldNotBeNull().ShouldNotContain("developer.md");
        Read("agents/developer.md").ShouldBe(Developer);

        string edited = Developer.Replace("Build it.", "Build it well.", StringComparison.Ordinal);
        DefinitionSaved saved = (await Threads.SaveDefinitionAsync(Place, DeveloperRef, edited, document.Version, Token)).ShouldBeOfType<DefinitionSaved>();
        Read("agents/developer.md").ShouldBe(edited);
        saved.Version.ShouldNotBe(document.Version);

        // The version saved against is now stale: the next save with it is refused, and the file kept.
        File.WriteAllText(Path.Combine(HomeRoot, "agents", "developer.md"), Developer + "\nChanged elsewhere.\n");
        (await Threads.SaveDefinitionAsync(Place, DeveloperRef, edited, saved.Version, Token)).ShouldBe(new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk));
        Read("agents/developer.md").ShouldEndWith("Changed elsewhere.\n");
        Directory.GetFiles(Path.Combine(HomeRoot, "agents")).Length.ShouldBe(2);
    }

    [Fact]
    public async Task A_new_name_moves_the_file_unless_that_name_is_taken()
    {
        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadDefinitionAsync(Place, DeveloperRef, Token))!;
        Write("agents/builder.md", Developer.Replace("name: developer", "name: builder", StringComparison.Ordinal));

        (await Threads.SaveDefinitionAsync(Place, DeveloperRef, Developer.Replace("name: developer", "name: builder", StringComparison.Ordinal), document.Version, Token))
            .ShouldBe(new DefinitionNotSaved(DefinitionSaveRefusal.NameTaken));
        File.Delete(Path.Combine(HomeRoot, "agents", "builder.md"));

        DefinitionSaved saved = (await Threads.SaveDefinitionAsync(Place, DeveloperRef, Developer.Replace("name: developer", "name: maker", StringComparison.Ordinal), document.Version, Token))
            .ShouldBeOfType<DefinitionSaved>();
        saved.Ref.ShouldBe(DeveloperRef with { Name = "maker" });
        File.Exists(Path.Combine(HomeRoot, "agents", "developer.md")).ShouldBeFalse();
        Read("agents/maker.md").ShouldContain("name: maker");
    }

    [Fact]
    public async Task A_link_is_never_written_through()
    {
        await _fixture.StartAsync();
        string outside = Path.Combine(_fixture.Root, "outside.md");
        File.WriteAllText(outside, Developer);
        File.CreateSymbolicLink(Path.Combine(HomeRoot, "agents", "linked.md"), outside);
        DefinitionRef linked = DeveloperRef with { Name = "linked" };

        (await Threads.ReadDefinitionAsync(Place, linked, Token)).ShouldBeNull();
        DefinitionSaveResult result = await Threads.SaveDefinitionAsync(Place, linked, Developer.Replace("name: developer", "name: linked", StringComparison.Ordinal), "any", Token);
        result.ShouldBe(new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable));
        File.ReadAllText(outside).ShouldBe(Developer);
    }

    [Fact]
    public async Task New_agent_makes_the_next_free_name_from_a_template_that_loads()
    {
        await _fixture.StartAsync();

        DefinitionSaved first = (await Threads.NewAgentAsync(Place, Token)).ShouldBeOfType<DefinitionSaved>();
        DefinitionSaved second = (await Threads.NewAgentAsync(Place, Token)).ShouldBeOfType<DefinitionSaved>();

        (first.Ref.Name, second.Ref.Name).ShouldBe(("new-agent", "new-agent-2"));
        (await Threads.ReadDefinitionAsync(Place, second.Ref, Token))!.Problem.ShouldBeNull();
        (await Threads.ListAgentsAsync(Place, Token)).ShouldContain(agent => agent.Name == "new-agent-2" && agent.CanChoose);
    }

    /// <summary>Review 0001, 3d n2 (AC-9): a new agent or skill that is not made counts as a refusal, by its reason only.</summary>
    [Fact]
    public async Task A_new_agent_or_skill_not_made_is_logged_by_its_reason_without_a_path()
    {
        string outside = Path.Combine(_fixture.Root, "outside-agents");
        Directory.CreateDirectory(outside);
        Directory.Delete(Path.Combine(HomeRoot, "agents"), recursive: true);
        Directory.CreateSymbolicLink(Path.Combine(HomeRoot, "agents"), outside);
        await _fixture.StartAsync();

        (await Threads.NewAgentAsync(Place, Token)).ShouldBe(new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable));
        (await Threads.NewSkillAsync(Place, Token)).ShouldBe(new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable));
        await _fixture.Engine.StopAsync(Token);

        string log = string.Concat(await Task.WhenAll(Directory.EnumerateFiles(_fixture.LogDirectory).Select(file => File.ReadAllTextAsync(file, Token))));
        log.Split('\n').Count(line => line.Contains("A definition file was not saved", StringComparison.Ordinal)
            && line.Contains("\"Reason\":\"Unwritable\"", StringComparison.Ordinal)).ShouldBe(2);
        log.ShouldNotContain(outside);
        log.ShouldNotContain(HomeRoot);
        Directory.EnumerateFileSystemEntries(outside).ShouldBeEmpty();
    }

    [Fact]
    public async Task No_content_or_path_reaches_a_log()
    {
        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadDefinitionAsync(Place, DeveloperRef, Token))!;
        await Threads.SaveDefinitionAsync(Place, DeveloperRef, Developer + "\nSECRET-3d-MARKER\n", document.Version, Token);
        await Threads.SaveDefinitionAsync(Place, DeveloperRef, "SECRET-3d-MARKER", "stale", Token);

        await _fixture.Engine.StopAsync(Token);

        string log = string.Concat(await Task.WhenAll(Directory.EnumerateFiles(_fixture.LogDirectory).Select(file => File.ReadAllTextAsync(file, Token))));
        log.ShouldNotContain("SECRET-3d-MARKER");
        log.ShouldNotContain(HomeRoot);
        log.ShouldContain("A definition file was saved");
        log.ShouldContain("A definition file was not saved");
    }

    [Fact]
    public async Task An_agent_edited_through_the_destination_runs_with_its_new_instructions_slice_3d_exit()
    {
        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadDefinitionAsync(Place, DeveloperRef, Token))!;
        string edited = Developer.Replace("Build it.", "EDITED-IN-3D: build it in one commit.", StringComparison.Ordinal);
        (await Threads.SaveDefinitionAsync(Place, DeveloperRef, edited, document.Version, Token)).ShouldBeOfType<DefinitionSaved>();

        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"Done"}"""));
        StartThreadResult started = await Threads.StartAsync(Place, "Change nothing", new Placement(WorkspaceKind.Scratchpad, null), "developer", Token);
        await using ThreadView view = _fixture.Observe(started.ShouldBeOfType<ThreadStarted>().Id);
        await view.WaitForStateAsync(ThreadState.Done);

        (await File.ReadAllTextAsync(_fixture.Provider.Requests[0].InstructionsFile!, Token)).ShouldContain("EDITED-IN-3D: build it in one commit.");
        _fixture.Provider.Requests[0].GrantedTools.ShouldBe(["Read", "Edit"]);
    }

    [Fact]
    public async Task A_skill_saves_in_place_and_leaves_no_temporary_file_infosec_3d_L1()
    {
        await _fixture.StartAsync();
        DefinitionRef skill = new(DefinitionKind.Skill, "ci-local", AgentOrigin.EveryProject);
        DefinitionDocument document = (await Threads.ReadDefinitionAsync(Place, skill, Token))!;
        string edited = document.Text + "\nAnd check it.\n";

        (await Threads.SaveDefinitionAsync(Place, skill, edited, document.Version, Token)).ShouldBeOfType<DefinitionSaved>();
        (await Threads.SaveDefinitionAsync(Place, skill, edited.Replace("name: ci-local", "name: other", StringComparison.Ordinal), "stale", Token))
            .ShouldBeOfType<DefinitionNotSaved>().Reason.ShouldBe(DefinitionSaveRefusal.Problem);

        Read("skills/ci-local/SKILL.md").ShouldBe(edited);
        Directory.GetFiles(Path.Combine(HomeRoot, "skills", "ci-local")).Select(Path.GetFileName).ShouldBe(["SKILL.md"]);
    }

    [Theory]
    [InlineData("developer\n")]
    [InlineData("../developer")]
    [InlineData("agents/developer")]
    public async Task A_name_Saffron_would_not_write_reaches_no_path_infosec_3d_I2(string name)
    {
        await _fixture.StartAsync();
        DefinitionRef odd = DeveloperRef with { Name = name };

        (await Threads.ReadDefinitionAsync(Place, odd, Token)).ShouldBeNull();
        (await Threads.SaveDefinitionAsync(Place, odd, Developer, "any", Token)).ShouldBe(new DefinitionNotSaved(DefinitionSaveRefusal.Gone));
        Read("agents/developer.md").ShouldBe(Developer);
    }

    [Fact]
    public async Task A_rename_keeps_the_old_file_when_it_changed_after_it_was_opened_infosec_3d_L4()
    {
        await _fixture.StartAsync();
        DefinitionDocument document = (await Threads.ReadDefinitionAsync(Place, DeveloperRef, Token))!;
        File.WriteAllText(Path.Combine(HomeRoot, "agents", "developer.md"), Developer + "\nChanged elsewhere.\n");

        // The version check refuses first; the old file is never deleted unread.
        (await Threads.SaveDefinitionAsync(Place, DeveloperRef, Developer.Replace("name: developer", "name: maker", StringComparison.Ordinal), document.Version, Token))
            .ShouldBe(new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk));
        Read("agents/developer.md").ShouldEndWith("Changed elsewhere.\n");
        File.Exists(Path.Combine(HomeRoot, "agents", "maker.md")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_pipe_named_like_an_agent_is_never_opened_infosec_3d_L3()
    {
        // A real pipe, which statx calls not regular (StatxFileIdentityReaderTests holds that); the fake is told so here.
        Assert.SkipUnless(OperatingSystem.IsLinux(), "mkfifo is Linux here.");
        string pipe = Path.Combine(HomeRoot, "agents", "pipe.md");
        using (System.Diagnostics.Process fifo = System.Diagnostics.Process.Start("mkfifo", pipe))
        {
            await fifo.WaitForExitAsync(Token);
        }

        _fixture.Files.NotRegular(pipe);

        await _fixture.StartAsync();
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(TimeSpan.FromSeconds(20));

        (await Threads.ReadDefinitionAsync(Place, DeveloperRef with { Name = "pipe" }, Token).WaitAsync(limit.Token)).ShouldBeNull();
        (await Threads.ListDefinitionsAsync(Place, Token).WaitAsync(limit.Token)).Agents.Single(row => row.Ref.Name == "pipe").Problem.ShouldNotBeNull();
    }
}
