using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0032, AC-2 (ADR 0073): an agent that can write or edit files but not read them is not offered or run anywhere an
/// agent is listed or started: the agent chip, Agents and skills, the skills manager's Add, a workflow's step, a start by name.
/// </summary>
public sealed class WritingAgentNeedsReadTests : IAsyncDisposable
{
    private const string Reason = "An agent that can write or edit files needs Read too: add Read to tools.";

    private readonly EngineFixture _fixture = new();

    public WritingAgentNeedsReadTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        WorkflowFiles.Agent(HomeRoot, "fixer", tools: "[Write]");
        WorkflowFiles.Agent(HomeRoot, "editor", tools: "[Read, Edit]");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "skills", "caveman", "SKILL.md"), "---\nname: caveman\ndescription: Talk less.\n---\n\nFew words.\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ScratchpadSource Place { get; } = new();

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_agent_chip_does_not_offer_it_and_says_why()
    {
        await _fixture.StartAsync();

        IReadOnlyList<AgentChoice> choices = await Threads.ListAgentsAsync(Place, Token);

        AgentChoice fixer = choices.Single(choice => choice.Name == "fixer");
        fixer.CanChoose.ShouldBeFalse();
        fixer.Unavailable.ShouldBe($"{AppIdentity.GlobalFolderName}/agents/fixer.md, line 4: {Reason}");
        choices.Single(choice => choice.Name == "editor").CanChoose.ShouldBeTrue();
    }

    [Fact]
    public async Task A_thread_is_not_started_with_it_by_name()
    {
        await _fixture.StartAsync();

        StartThreadResult result = await Threads.StartAsync(Place, "Fix it.", null, "fixer", Token);

        result.ShouldBeOfType<AgentRefused>().Reason.ShouldContain(Reason);
        _fixture.Provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Try_in_a_thread_does_not_start_it_from_the_folder_it_was_chosen_in()
    {
        // Try in a thread and the chip start through the overload that carries the origin (ADR 0054, point 3).
        await _fixture.StartAsync();

        StartThreadResult result = await Threads.StartAsync(Place, "Fix it.", null, "fixer", AgentOrigin.EveryProject, Token);

        result.ShouldBeOfType<AgentRefused>().Reason.ShouldContain(Reason);
        _fixture.Provider.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Agents_and_skills_shows_it_with_its_problem()
    {
        await _fixture.StartAsync();

        DefinitionCatalog catalog = await Threads.ListDefinitionsAsync(Place, Token);

        catalog.Agents.Single(row => row.Ref.Name == "fixer").Problem.ShouldBe($"{AppIdentity.GlobalFolderName}/agents/fixer.md, line 4: {Reason}");
        catalog.Agents.Single(row => row.Ref.Name == "editor").Problem.ShouldBeNull();
    }

    [Fact]
    public async Task The_skills_managers_Add_does_not_offer_it_nor_add_to_it()
    {
        await _fixture.StartAsync();
        DefinitionRef caveman = new(DefinitionKind.Skill, "caveman", AgentOrigin.EveryProject);

        SkillFolder page = (await Threads.ReadSkillAsync(Place, caveman, Token)).ShouldNotBeNull();

        page.CanCarry.ShouldBe(["editor"]);
        page.NoRead.ShouldBeNull();
        (await Threads.AddSkillToAgentAsync(Place, caveman, "fixer", Token)).ShouldBeOfType<DefinitionNotSaved>();
    }

    [Fact]
    public async Task A_workflow_naming_it_in_a_step_has_a_problem_on_that_step_naming_the_agent()
    {
        WorkflowFiles.Workflow(HomeRoot, "fix", "Fix", "editor", "fixer");
        await _fixture.StartAsync();

        AgentChoice workflow = (await Threads.ListAgentsAsync(Place, Token)).Single(choice => choice.Kind == AgentChoiceKind.Workflow);

        workflow.CanChoose.ShouldBeFalse();
        workflow.Unavailable.ShouldBe(
            $"{AppIdentity.GlobalFolderName}/workflows/fix.yml, line 4: The agent fixer cannot be used: {AppIdentity.GlobalFolderName}/agents/fixer.md, line 4: {Reason}");
    }
}
