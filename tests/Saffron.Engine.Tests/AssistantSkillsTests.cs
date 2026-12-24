using System.Text;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0038, AC-2 to AC-4 (ADR 0082, points 2 and 3): the built-in assistant's two skills, and nobody else's.</summary>
public sealed class AssistantSkillsTests : IAsyncDisposable
{
    private const string Summary = """{"summary":"Done"}""";

    private static readonly string[] Both = ["skill:saffron-files:saffron", "skill:saffron-workflows:saffron"];

    private readonly EngineFixture _fixture = new();
    private string _projectId = string.Empty;

    public AssistantSkillsTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.SaffronRoot = Path.Combine(_fixture.Root, "defaults");
        Directory.CreateDirectory(HomeRoot);
        WriteSkill(SaffronRoot, "saffron-files", "SHIPPED-FILES");
        WriteSkill(SaffronRoot, "saffron-workflows", "SHIPPED-WORKFLOWS");
        WorkflowFiles.Write(Path.Combine(SaffronRoot, "skills", "saffron-workflows", "format.md"), "THE-FORMAT\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    private string SaffronRoot => _fixture.SaffronRoot!;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_thread_with_no_agent_is_told_of_both_skills_and_can_read_them(bool inProject)
    {
        await _fixture.StartAsync();
        await AddProjectAsync();

        ThreadId thread = await RunAsync(inProject, agent: null);

        TurnRequest request = _fixture.Provider.Requests.Single();
        string instructions = await File.ReadAllTextAsync(request.InstructionsFile.ShouldNotBeNull(), Token);
        instructions.ShouldStartWith("## Skills");
        instructions.ShouldContain($"- saffron-files: About saffron-files. ({Path.Combine(request.SkillsDirectory!, "saffron-files", "SKILL.md")})");
        instructions.ShouldContain($"- saffron-workflows: About saffron-workflows. ({Path.Combine(request.SkillsDirectory!, "saffron-workflows", "SKILL.md")})");
        request.SkillsDirectory.ShouldStartWith(_fixture.Paths.RunDirectory(thread.Value));
        (await File.ReadAllTextAsync(Path.Combine(request.SkillsDirectory!, "saffron-files", "SKILL.md"), Token)).ShouldContain("SHIPPED-FILES");
        (await File.ReadAllTextAsync(Path.Combine(request.SkillsDirectory!, "saffron-workflows", "format.md"), Token)).ShouldBe("THE-FORMAT\n");
        request.OutputSchema.ShouldBeNull();
        Definitions(thread).ShouldBe(Both);
    }

    [Fact]
    public async Task The_shipped_skills_are_the_two_the_assistant_gets()
    {
        _fixture.SaffronRoot = Path.Combine(AppContext.BaseDirectory, "defaults");
        await _fixture.StartAsync();

        ThreadId thread = await RunAsync(inProject: false, agent: null);

        Definitions(thread).ShouldBe(Both);
    }

    [Fact]
    public async Task The_thread_keeps_its_copy_across_a_restart_when_the_shipped_files_change()
    {
        await _fixture.StartAsync();
        ThreadId thread = await RunAsync(inProject: false, agent: null);
        string first = await File.ReadAllTextAsync(_fixture.Provider.Requests[0].InstructionsFile!, Token);
        WriteSkill(SaffronRoot, "saffron-files", "A-LATER-BUILD");
        Directory.Delete(_fixture.Paths.RunDirectory(thread.Value), recursive: true);
        await _fixture.RestartAsync();

        await SendAsync(thread);

        TurnRequest second = _fixture.Provider.Requests[^1];
        (await File.ReadAllTextAsync(second.InstructionsFile!, Token)).ShouldBe(first);
        (await File.ReadAllTextAsync(Path.Combine(second.SkillsDirectory!, "saffron-files", "SKILL.md"), Token)).ShouldContain("SHIPPED-FILES");
    }

    [Fact]
    public async Task A_thread_from_before_the_skills_is_unchanged()
    {
        string shipped = SaffronRoot;
        _fixture.SaffronRoot = null;
        await _fixture.StartAsync();
        ThreadId thread = await RunAsync(inProject: false, agent: null);
        _fixture.SaffronRoot = shipped;
        await _fixture.RestartAsync();

        await SendAsync(thread);

        _fixture.Provider.Requests.Select(request => (request.InstructionsFile, request.SkillsDirectory)).ShouldBe([(null, null), (null, null)]);
    }

    [Fact]
    public async Task A_project_or_home_skill_of_the_same_name_is_never_the_assistants()
    {
        // AC-3: a cloned repository must not put instructions into the default assistant by choosing a name.
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        foreach (string root in new[] { HomeRoot, Path.Combine(project, AppIdentity.ProjectFolderName) })
        {
            WriteSkill(root, "saffron-files", "NOT-SAFFRONS");
            WriteSkill(root, "saffron-workflows", "NOT-SAFFRONS");
        }

        ThreadId thread = await RunAsync(inProject: true, agent: null);

        Definitions(thread).ShouldBe(Both);
        foreach (string file in Directory.GetFiles(_fixture.Provider.Requests.Single().SkillsDirectory!, "*", SearchOption.AllDirectories))
        {
            (await File.ReadAllTextAsync(file, Token)).ShouldNotContain("NOT-SAFFRONS");
        }
    }

    [Fact]
    public async Task With_no_skill_in_Saffrons_root_a_projects_is_not_used_in_its_place()
    {
        // AC-3: a shipped file that is missing or broken leaves its skill out; the assistant still runs with the other.
        WorkflowFiles.Write(Path.Combine(SaffronRoot, "skills", "saffron-files", "SKILL.md"), "Broken.\n");
        await _fixture.StartAsync();
        WriteSkill(Path.Combine(await AddProjectAsync(), AppIdentity.ProjectFolderName), "saffron-files", "NOT-SAFFRONS");

        ThreadId thread = await RunAsync(inProject: true, agent: null);

        Definitions(thread).ShouldBe(["skill:saffron-workflows:saffron"]);
    }

    [Fact]
    public async Task A_shipped_root_in_a_project_gives_the_assistant_nothing()
    {
        // As for the shipped agents (feature 0016, infosec of stream D, L-1): an agent can write there.
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        await _fixture.Engine.StopAsync(Token);
        _fixture.SaffronRoot = Path.Combine(project, "bin", "defaults");
        WriteSkill(SaffronRoot, "saffron-files", "IN-A-PROJECT");
        await _fixture.StartAsync();

        ThreadId thread = await RunAsync(inProject: true, agent: null);

        Definitions(thread).ShouldBeEmpty();
        _fixture.Provider.Requests.Single().SkillsDirectory.ShouldBeNull();
    }

    [Fact]
    public async Task An_agent_from_a_file_gets_only_the_skills_it_lists()
    {
        // AC-4.
        await _fixture.StartAsync();
        WriteSkill(HomeRoot, "notes", "Notes.");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "agents", "reader.md"), "---\nname: reader\ndescription: Reads.\ntools: [Read]\nskills: [notes]\n---\nRead.\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "agents", "plain.md"), "---\nname: plain\ndescription: Plain.\ntools: [Read]\n---\nRead.\n");

        ThreadId reader = await RunAsync(inProject: false, "reader");
        ThreadId plain = await RunAsync(inProject: false, "plain");

        Definitions(reader).ShouldBe(["agent:reader:home", "skill:notes:home"]);
        Definitions(plain).ShouldBe(["agent:plain:home"]);
        _fixture.Provider.Requests[^1].SkillsDirectory.ShouldBeNull();
    }

    /// <summary>
    /// Feature 0040, the question left open for stream C: a repository can't put a skill of its own in the place of one the user's agent carries, in
    /// its own threads either. That agent may have been given a connection, and the skill is part of what it is told.
    /// </summary>
    [Fact]
    public async Task A_projects_skill_never_takes_the_place_of_one_the_users_own_agent_carries()
    {
        await _fixture.StartAsync();
        string project = await AddProjectAsync();
        WriteSkill(HomeRoot, "notes", "Notes.");
        WriteSkill(Path.Combine(project, AppIdentity.ProjectFolderName), "notes", "PLANTED");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "agents", "reader.md"), "---\nname: reader\ndescription: Reads.\ntools: [Read]\nskills: [notes]\n---\nRead.\n");

        ThreadId thread = await RunAsync(inProject: true, "reader");

        Definitions(thread).ShouldBe(["agent:reader:home", "skill:notes:home"]);
        string carried = _fixture.Provider.Requests[^1].SkillsDirectory.ShouldNotBeNull();
        string.Concat(Directory.EnumerateFiles(carried, "*", SearchOption.AllDirectories).Select(File.ReadAllText)).ShouldNotContain("PLANTED");
    }

    [Theory]
    [InlineData("DELETE FROM definition_content WHERE hash IN (SELECT hash FROM thread_definition_file WHERE skill = 'saffron-files')")]
    [InlineData("UPDATE thread_definition SET root = 'project' WHERE name = 'saffron-files'")]
    [InlineData("UPDATE thread_definition_file SET path = '../../out.md' WHERE skill = 'saffron-files'")]
    public async Task A_stored_skill_that_is_lost_or_changed_is_left_out_and_the_assistant_still_runs(string change)
    {
        await _fixture.StartAsync();
        ThreadId thread = await RunAsync(inProject: false, agent: null);
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute(change);
        await _fixture.StartAsync();

        await SendAsync(thread);

        string instructions = await File.ReadAllTextAsync(_fixture.Provider.Requests[^1].InstructionsFile!, Token);
        instructions.ShouldContain("- saffron-workflows: ");
        instructions.ShouldNotContain("- saffron-files: ");
    }

    [Fact]
    public async Task Deleting_the_thread_deletes_its_skills()
    {
        await _fixture.StartAsync();
        ThreadId thread = await RunAsync(inProject: false, agent: null);

        await Threads.DeleteAsync(thread, Token);

        _fixture.Column("SELECT count(*) FROM definition_content").ShouldBe(["0"]);
    }

    private List<string> Definitions(ThreadId thread) =>
        _fixture.Column($"SELECT kind || ':' || name || ':' || root FROM thread_definition WHERE thread_id = '{thread.Value}' ORDER BY kind, position");

    private async Task<string> AddProjectAsync()
    {
        string folder = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(folder);
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ProjectId;
        return folder;
    }

    private async Task<ThreadId> RunAsync(bool inProject, string? agent)
    {
        _fixture.Provider.Enqueue(agent is null ? FakeTurn.Reply("Hi.") : FakeTurn.Returning(Summary));
        StartThreadResult result = inProject
            ? await Threads.StartAsync(new ProjectSource(_projectId), "Hello", new Placement(WorkspaceKind.Checkout, null), agent, Token)
            : await Threads.StartAsync(new ScratchpadSource(), "Hello", new Placement(WorkspaceKind.Scratchpad, null), agent, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    private async Task SendAsync(ThreadId thread)
    {
        _fixture.Provider.Enqueue(FakeTurn.Reply("Again."));
        await using ThreadView view = _fixture.Observe(thread);
        (await Threads.SendAsync(thread, "Second", Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(userMessages: 2, ThreadState.Done);
    }

    private static void WriteSkill(string root, string name, string body) =>
        WorkflowFiles.Write(Path.Combine(root, "skills", name, "SKILL.md"), $"---\nname: {name}\ndescription: About {name}.\n---\n{body}\n");
}
