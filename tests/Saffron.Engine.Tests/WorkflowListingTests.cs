using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0013, section 5 (AC-1 to AC-3): workflows in the agent chip's menu, after the agents.</summary>
public sealed class WorkflowListingTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture;
    private readonly string _home;
    private string _projectId = string.Empty;

    public WorkflowListingTests()
    {
        _fixture = new EngineFixture();
        _home = Path.Combine(_fixture.Root, "home");
        _fixture.HomeDirectory = _home;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_home, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Workflows_follow_the_agents_project_first_then_home_by_their_name_with_their_key()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(await AddProjectAsync(), AppIdentity.ProjectFolderName);
        WorkflowFiles.Agent(project, "developer");
        WorkflowFiles.Agent(HomeRoot, "reviewer");
        WorkflowFiles.Workflow(project, "build", "Build it", "developer");
        WorkflowFiles.Workflow(HomeRoot, "review", "Review only", "reviewer");

        IReadOnlyList<AgentChoice> choices = await Threads.ListAgentsAsync(new ProjectSource(_projectId), Token);

        choices.Select(choice => (choice.Kind, choice.Name, choice.Title, choice.Origin, choice.Key, choice.CanChoose)).ShouldBe(
        [
            (AgentChoiceKind.Agent, "assistant", "assistant", AgentOrigin.BuiltIn, "assistant", true),
            (AgentChoiceKind.Agent, "developer", "developer", AgentOrigin.Project, "developer", true),
            (AgentChoiceKind.Agent, "reviewer", "reviewer", AgentOrigin.EveryProject, "reviewer", true),
            (AgentChoiceKind.Workflow, "build", "Build it", AgentOrigin.Project, "workflow:build", true),
            (AgentChoiceKind.Workflow, "review", "Review only", AgentOrigin.EveryProject, "workflow:review", true),
        ]);
    }

    [Fact]
    public async Task A_workflow_that_can_run_carries_its_steps_agents_in_order_and_one_that_cannot_carries_none()
    {
        // DQ-124 (WorkflowRows): the row's second line is its steps' agents joined by an arrow, and "N steps" at its end.
        await _fixture.StartAsync();
        WorkflowFiles.Agent(HomeRoot, "developer");
        WorkflowFiles.Agent(HomeRoot, "reviewer");
        WorkflowFiles.Workflow(HomeRoot, "cycle", "Cycle", "developer", "reviewer", "developer");
        WorkflowFiles.Workflow(HomeRoot, "broken", "Broken", "ghost");

        AgentChoice[] workflows = [.. (await Threads.ListAgentsAsync(new ScratchpadSource(), Token)).Where(choice => choice.Kind == AgentChoiceKind.Workflow)];

        workflows.Select(choice => choice.Name).ShouldBe(["broken", "cycle"]);
        workflows[0].StepAgents.ShouldBeNull();
        workflows[1].StepAgents.ShouldBe(["developer", "reviewer", "developer"]);
    }

    [Fact]
    public async Task A_project_workflow_hides_a_home_one_of_the_same_file_name()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(await AddProjectAsync(), AppIdentity.ProjectFolderName);
        WorkflowFiles.Agent(HomeRoot, "developer");
        WorkflowFiles.Workflow(project, "build", "Project build", "developer");
        WorkflowFiles.Workflow(HomeRoot, "build", "Home build", "developer");

        AgentChoice[] workflows = [.. (await Threads.ListAgentsAsync(new ProjectSource(_projectId), Token)).Where(choice => choice.Kind == AgentChoiceKind.Workflow)];

        workflows.Select(choice => (choice.Origin, choice.Title, choice.CanChoose)).ShouldBe(
            [(AgentOrigin.Project, "Project build", true), (AgentOrigin.EveryProject, "build", false)]);
        workflows[1].Unavailable.ShouldBe("Hidden: this project has a workflow of the same file name.");
    }

    [Fact]
    public async Task A_workflow_with_a_problem_cannot_be_chosen_and_says_the_file_line_and_reason()
    {
        await _fixture.StartAsync();
        WorkflowFiles.Workflow(HomeRoot, "build", "Build", "ghost");

        AgentChoice workflow = (await Threads.ListAgentsAsync(new ScratchpadSource(), Token)).Single(choice => choice.Kind == AgentChoiceKind.Workflow);

        workflow.CanChoose.ShouldBeFalse();
        workflow.Unavailable.ShouldBe($"{AppIdentity.GlobalFolderName}/workflows/build.yml, line 3: The agent ghost cannot be used: ghost: No agent of this name.");
    }

    [Fact]
    public async Task A_workflow_with_a_block_not_run_yet_says_only_why_without_the_file_and_line()
    {
        await _fixture.StartAsync();
        WorkflowFiles.Agent(HomeRoot, "developer");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "gated.yml"), "name: Gated\nsteps:\n  - agent: developer\n  - id: ok\n    gate: { show: [developer.summary] }\n");

        AgentChoice workflow = (await Threads.ListAgentsAsync(new ScratchpadSource(), Token)).Single(choice => choice.Kind == AgentChoiceKind.Workflow);

        workflow.CanChoose.ShouldBeFalse();
        workflow.Title.ShouldBe("Gated");
        // DQ-146: the row says why in the designer's words; the file and line are for a file with a real problem.
        workflow.Unavailable.ShouldBe("Uses a gate block, which this version of Saffron can't run yet.");
    }

    [Fact]
    public async Task An_agent_file_whose_name_is_not_a_name_is_listed_cleaned_and_unavailable_with_a_plain_reason()
    {
        // Infosec L-1: a direction mark in a file name would reorder the row; the name never reaches the row raw.
        await _fixture.StartAsync();
        WorkflowFiles.Agent(HomeRoot, "developer");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "agents", "evil\u202Etxt.md"), "---\nname: evil\ndescription: d\n---\nDo it.\n");

        AgentChoice bad = (await Threads.ListAgentsAsync(new ScratchpadSource(), Token)).Single(choice => choice.Name.StartsWith("evil", StringComparison.Ordinal));

        (bad.Title, bad.Unavailable).ShouldBe(("evil\uFFFDtxt", "evil\uFFFDtxt: The file name isn't lower-case letters, digits and hyphens."));
    }

    [Fact]
    public async Task A_workflow_file_whose_name_is_not_a_name_is_listed_cleaned_and_unavailable_with_a_plain_reason()
    {
        // Infosec L-1.
        await _fixture.StartAsync();
        WorkflowFiles.Agent(HomeRoot, "developer");
        WorkflowFiles.Workflow(HomeRoot, "Build\u202Eit", "Build", "developer");

        AgentChoice bad = (await Threads.ListAgentsAsync(new ScratchpadSource(), Token)).Single(choice => choice.Kind == AgentChoiceKind.Workflow);

        (bad.Title, bad.CanChoose, bad.Unavailable).ShouldBe(("Build\uFFFDit", false, "Build\uFFFDit: The file name isn't lower-case letters, digits and hyphens."));
    }

    [Fact]
    public async Task A_long_file_name_that_is_not_a_name_is_cut_to_sixty_four_characters()
    {
        // Infosec L-1.
        await _fixture.StartAsync();
        WorkflowFiles.Agent(HomeRoot, "UPPER" + new string('x', 100));

        AgentChoice bad = (await Threads.ListAgentsAsync(new ScratchpadSource(), Token)).Single(choice => choice.Name.StartsWith("UPPER", StringComparison.Ordinal));

        bad.Title.ShouldBe("UPPER" + new string('x', 59));
    }

    [Fact]
    public async Task A_workflows_title_and_the_descriptions_draw_hidden_characters_as_replacement_characters()
    {
        // Infosec N-1: the title is echoed in "… is no longer available", so a direction mark never reaches a row raw.
        await _fixture.StartAsync();
        WorkflowFiles.Write(Path.Combine(HomeRoot, "agents", "developer.md"), "---\nname: developer\ndescription: Builds\u202Eit\n---\nDo it.\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "build.yml"), "name: Build\u202Eit\ndescription: Then\u202Ereview\nsteps:\n  - agent: developer\n");

        IReadOnlyList<AgentChoice> choices = await Threads.ListAgentsAsync(new ScratchpadSource(), Token);

        choices.Where(choice => choice.Name is "developer" or "build").Select(choice => (choice.Title, choice.Description)).ShouldBe(
            [("developer", "Builds\uFFFDit"), ("Build\uFFFDit", "Then\uFFFDreview")]);
    }

    private async Task<string> AddProjectAsync()
    {
        string folder = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(folder);
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ProjectId;
        return folder;
    }
}

/// <summary>Agent and workflow files for the workflow tests.</summary>
internal static class WorkflowFiles
{
    public static void Agent(string root, string name, string? returns = null, string? model = null, string? tools = null, string body = "Do the step.")
    {
        string front = $"---\nname: {name}\ndescription: The {name}\n"
            + (model is null ? string.Empty : $"model: {model}\n")
            + (tools is null ? string.Empty : $"tools: {tools}\n")
            + (returns is null ? string.Empty : $"returns:\n{returns}")
            + "---\n";
        Write(Path.Combine(root, "agents", name + ".md"), front + body + "\n");
    }

    public static void Workflow(string root, string file, string name, params string[] agents) =>
        Write(Path.Combine(root, "workflows", file + ".yml"), $"name: {name}\nsteps:\n" + string.Concat(agents.Select(agent => $"  - agent: {agent}\n")));

    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
