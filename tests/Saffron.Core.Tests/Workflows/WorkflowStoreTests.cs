using Saffron.Core.Definitions;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0013, sections 3 and 5 (AC-1 to AC-3): workflows listed from two roots, their agents loaded, and the problems.</summary>
public sealed class WorkflowStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-workflows-").FullName;
    private readonly DefinitionStore _store = new(new YamlDotNetReader());
    private readonly DefinitionRoot _project;
    private readonly DefinitionRoot _home;

    public WorkflowStoreTests()
    {
        _project = new DefinitionRoot(DefinitionRootKind.Project, Path.Combine(_folder, "project", ".saffron"));
        _home = new DefinitionRoot(DefinitionRootKind.Home, Path.Combine(_folder, "home", ".saffron"));
    }

    private IReadOnlyList<DefinitionRoot> Both => [_project, _home];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Workflows_from_both_roots_are_listed_by_name_and_the_project_wins_a_file()
    {
        WriteAgent(_project, "developer");
        WriteAgent(_home, "reviewer");
        WriteWorkflow(_project, "build", "Build it", "developer");
        WriteWorkflow(_home, "build", "Home build", "reviewer");
        WriteWorkflow(_home, "review", "Review only", "reviewer");

        IReadOnlyList<WorkflowListing> listed = await _store.ListWorkflowsAsync(Both, Token);

        listed.Select(listing => (listing.File, listing.Root, listing.Title, listing.Description, listing.State, listing.Problem)).ShouldBe(
        [
            ("build", DefinitionRootKind.Project, "Build it", (string?)null, WorkflowListingState.Ready, (DefinitionProblem?)null),
            ("build", DefinitionRootKind.Home, null, null, WorkflowListingState.Hidden, null),
            ("review", DefinitionRootKind.Home, "Review only", null, WorkflowListingState.Ready, null),
        ]);
        // DQ-124: a workflow that can run lists its steps' agents in order; a hidden one lists none.
        listed.Select(listing => listing.StepAgents).ShouldBe([["developer"], null, ["reviewer"]]);
    }

    [Fact]
    public async Task A_loaded_workflow_carries_each_agent_it_names_once_with_its_skills()
    {
        Write(_project, "skills/rules/SKILL.md", "---\nname: rules\ndescription: Rules\n---\nBody\n");
        WriteAgent(_project, "developer", "tools: [Read]\nskills: [rules]\n");
        WriteAgent(_project, "reviewer");
        WriteWorkflow(_project, "loop", "Loop", "developer", "reviewer", "developer");

        WorkflowLoad load = await _store.LoadWorkflowAsync(Both, "loop", Token);

        LoadedWorkflow workflow = load.Workflow.ShouldNotBeNull();
        workflow.Root.ShouldBe(DefinitionRootKind.Project);
        workflow.Hash.ShouldBe(DefinitionStore.Hash(workflow.Bytes));
        workflow.Agents.Select(agent => agent.Agent.Name).ShouldBe(["developer", "reviewer"]);
        workflow.Agents[0].Skills.Single().Skill.Name.ShouldBe("rules");
        workflow.Workflow.Steps.Cast<AgentBlock>().Select(step => step.StepId).ShouldBe(["developer", "reviewer", "developer-2"]);
    }

    [Fact]
    public async Task A_missing_agent_is_the_workflows_problem_on_its_steps_line()
    {
        WriteWorkflow(_project, "build", "Build", "ghost");

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        listing.State.ShouldBe(WorkflowListingState.Problem);
        listing.Title.ShouldBe("Build");
        listing.Problem!.File.ShouldBe(".saffron/workflows/build.yml");
        listing.Problem.Line.ShouldBe(3);
        listing.Problem.Reason.ShouldBe("The agent ghost cannot be used: ghost: No agent of this name.");
    }

    [Fact]
    public async Task A_workflow_with_a_block_not_run_yet_is_listed_not_yet_with_its_line()
    {
        WriteAgent(_project, "developer");
        Write(_project, "workflows/gated.yml", "name: Gated\nsteps:\n  - agent: developer\n  - call: other\n");

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();
        WorkflowLoad load = await _store.LoadWorkflowAsync(Both, "gated", Token);

        listing.State.ShouldBe(WorkflowListingState.NotYet);
        listing.Problem!.Line.ShouldBe(4);
        listing.Problem.Reason.ShouldBe("Uses a call block, which this version of Saffron can't run yet.");
        load.Workflow.ShouldBeNull();
        load.NotYet.ShouldBeTrue();
    }

    [Fact]
    public async Task A_headline_naming_a_text_field_is_a_problem_at_its_reports_line()
    {
        // Review of 3206997, Minor 5: a headline shows a closed set of values, so it names a one_of or boolean field.
        WriteAgent(_home, "developer");
        Write(_home, "workflows/headed.yml",
            "name: Headed\nsteps:\n  - agent: developer\n  - report:\n      headline: { title: Build, field: developer.summary }\n");

        WorkflowListing listing = (await _store.ListWorkflowsAsync([_home], Token)).Single();

        (listing.Problem!.Line, listing.Problem.Reason).ShouldBe(
            ((int?)4, "developer.summary is not a one_of or boolean field that developer returns, so a headline cannot name it."));
    }

    [Fact]
    public async Task A_pull_requests_body_naming_a_field_its_step_does_not_return_is_a_problem_at_the_publish_steps_line()
    {
        // Feature 0035, AC-4: the workflow is listed with the problem and cannot be loaded, so it cannot be chosen.
        WriteAgent(_home, "developer", "returns:\n  summary: { type: text }\n");
        Write(_home, "workflows/published.yml",
            "name: Published\nsteps:\n  - agent: developer\n  - id: pr\n    publish:\n      pull_request: { body_from: developer.pr_draft }\n");

        WorkflowListing listing = (await _store.ListWorkflowsAsync([_home], Token)).Single();
        WorkflowLoad load = await _store.LoadWorkflowAsync([_home], "published", Token);

        (listing.State, listing.Problem?.Line, listing.Problem?.Reason).ShouldBe(
            (WorkflowListingState.Problem, (int?)4, "body_from names developer.pr_draft, which developer does not return."));
        load.Workflow.ShouldBeNull();
    }

    [Fact]
    public async Task A_pull_requests_body_naming_a_field_its_step_returns_is_ready()
    {
        WriteAgent(_home, "developer", "returns:\n  summary: { type: text }\n");
        Write(_home, "workflows/published.yml",
            "name: Published\nsteps:\n  - agent: developer\n  - id: pr\n    publish:\n      pull_request: { body_from: developer.summary }\n");

        WorkflowListing listing = (await _store.ListWorkflowsAsync([_home], Token)).Single();

        (listing.State, listing.Problem).ShouldBe((WorkflowListingState.Ready, (DefinitionProblem?)null));
    }

    [Fact]
    public async Task A_step_given_thread_diff_and_a_literal_run_and_a_report_are_ready_with_no_commands_file()
    {
        // Feature 0016, AC-8: thread.diff is given; a literal run needs no file and no project.
        WriteAgent(_home, "developer");
        WriteAgent(_home, "reviewer");
        Write(_home, "workflows/diffed.yml",
            "name: Diffed\nsteps:\n  - agent: developer\n  - id: tests\n    run: dotnet test\n  - agent: reviewer\n    with:\n      changes: [thread.task, thread.diff]\n  - report: {}\n");

        WorkflowListing listing = (await _store.ListWorkflowsAsync([_home], Token)).Single();
        WorkflowLoad load = await _store.LoadWorkflowAsync([_home], "diffed", Token);

        listing.State.ShouldBe(WorkflowListingState.Ready);
        load.Workflow!.Commands.ShouldBeNull();
    }

    [Fact]
    public async Task A_workflow_naming_a_project_command_carries_the_projects_commands_file()
    {
        // Feature 0016, section 6 and AC-7: a home workflow runs the project's commands, read from the project's own root.
        WriteAgent(_home, "developer");
        WriteChecked(_home);
        string text = "# The project's commands.\ncheck: dotnet build && dotnet test\nformat: dotnet format\n";
        Write(_project, "commands.yml", text);

        WorkflowLoad load = await _store.LoadWorkflowAsync(Both, "checked", Token);
        WorkflowLoad fromHome = await _store.LoadWorkflowAsync(Both, "checked", DefinitionRootKind.Home, Token);

        LoadedCommands commands = load.Workflow.ShouldNotBeNull().Commands.ShouldNotBeNull();
        commands.Bytes.ShouldBe(System.Text.Encoding.UTF8.GetBytes(text));
        commands.Hash.ShouldBe(DefinitionStore.Hash(commands.Bytes));
        commands.Commands["check"].ShouldBe("dotnet build && dotnet test");
        fromHome.Workflow!.Commands!.Hash.ShouldBe(commands.Hash);
        (await _store.ListWorkflowsAsync(Both, Token)).Single().State.ShouldBe(WorkflowListingState.Ready);
    }

    [Theory]
    [InlineData(null, "Runs project.commands.check, and this project has no .saffron/commands.yml.")]
    [InlineData("format: dotnet format\n", "Runs project.commands.check, which this project's .saffron/commands.yml doesn't have.")]
    [InlineData("check: [make]\n", "Runs project.commands.check, and this project's .saffron/commands.yml can't be used: line 1: The command check is not one line of text.")]
    public async Task A_workflow_naming_a_command_the_project_lacks_is_listed_with_the_command_and_cannot_be_chosen(string? file, string reason)
    {
        WriteAgent(_home, "developer");
        WriteChecked(_home);
        Directory.CreateDirectory(_project.Path);
        if (file is not null)
        {
            Write(_project, "commands.yml", file);
        }

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        listing.State.ShouldBe(WorkflowListingState.Problem);
        listing.Title.ShouldBe("Checked");
        listing.Problem.ShouldBe(new DefinitionProblem(".saffron/workflows/checked.yml", 4, reason));
        (await _store.LoadWorkflowAsync(Both, "checked", Token)).Workflow.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("format: dotnet format\n")]
    public async Task An_optional_command_the_project_lacks_leaves_the_workflow_ready(string? file)
    {
        // ADR 0064, point 1: no commands file, or none of that name, makes an optional step not available, not a problem.
        WriteAgent(_home, "developer");
        WriteChecked(_home, optional: true);
        Directory.CreateDirectory(_project.Path);
        if (file is not null)
        {
            Write(_project, "commands.yml", file);
        }

        WorkflowLoad load = await _store.LoadWorkflowAsync(Both, "checked", Token);

        ((await _store.ListWorkflowsAsync(Both, Token)).Single().State, load.Problem, load.Workflow?.Commands is null).ShouldBe((WorkflowListingState.Ready, null, file is null));
    }

    [Fact]
    public async Task An_optional_command_still_cannot_be_chosen_where_there_is_no_project()
    {
        // ADR 0064, point 4 (ADR 0058, point 6): the Scratchpad is unchanged; there is no diff to review there.
        WriteAgent(_home, "developer");
        WriteChecked(_home, optional: true);

        WorkflowListing listing = (await _store.ListWorkflowsAsync([_home], Token)).Single();

        (listing.State, listing.Problem).ShouldBe((WorkflowListingState.Problem,
            new DefinitionProblem(".saffron/workflows/checked.yml", 4, "Runs project.commands.check, and a thread with no project has no project commands.")));
    }

    [Fact]
    public async Task With_no_file_the_problem_names_the_line_of_the_step_that_needs_the_command_not_an_optional_one_before_it()
    {
        // Review of 697f054, Minor 2.
        WriteAgent(_home, "developer");
        Write(_home, "workflows/checked.yml",
            "name: Checked\nsteps:\n  - agent: developer\n  - id: first\n    run: project.commands.check\n    optional: true\n  - id: second\n    run: project.commands.check\n");
        Directory.CreateDirectory(_project.Path);

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        listing.Problem.ShouldBe(new DefinitionProblem(".saffron/workflows/checked.yml", 7, "Runs project.commands.check, and this project has no .saffron/commands.yml."));
    }

    [Fact]
    public async Task A_commands_file_that_cannot_be_used_is_still_a_problem_for_an_optional_command()
    {
        // ADR 0064, point 1: a file the project wrote and got wrong is said, never taken as no command.
        WriteAgent(_home, "developer");
        WriteChecked(_home, optional: true);
        Write(_project, "commands.yml", "check: [make]\n");

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        (listing.State, listing.Problem).ShouldBe((WorkflowListingState.Problem, new DefinitionProblem(
            ".saffron/workflows/checked.yml", 4, "Runs project.commands.check, and this project's .saffron/commands.yml can't be used: line 1: The command check is not one line of text.")));
    }

    [Fact]
    public async Task A_required_command_is_still_a_problem_beside_an_optional_one_and_its_own_line_is_named()
    {
        WriteAgent(_home, "developer");
        Write(_home, "workflows/checked.yml",
            "name: Checked\nsteps:\n  - agent: developer\n  - id: lint\n    run: project.commands.lint\n    optional: true\n  - id: checks\n    run: project.commands.check\n");
        Write(_project, "commands.yml", "format: dotnet format\n");

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        listing.Problem.ShouldBe(new DefinitionProblem(".saffron/workflows/checked.yml", 7, "Runs project.commands.check, which this project's .saffron/commands.yml doesn't have."));
    }

    [Fact]
    public async Task A_missing_check_is_no_problem_while_command_finder_may_run_for_the_project()
    {
        // Feature 0034, AC-8: the thread starts with Saffron's own step that looks for it.
        WriteAgent(_home, "developer");
        WriteChecked(_home);
        DefinitionRoot project = _project with { StoredCommands = Core.Projects.StoredProjectCommands.None };

        WorkflowLoad load = await _store.LoadWorkflowAsync([project, _home], "checked", Token);

        load.Problem.ShouldBeNull();
        load.Workflow.ShouldNotBeNull().FindsCommands.ShouldBeTrue();
    }

    [Fact]
    public async Task A_missing_check_is_a_problem_once_command_finder_has_looked_under_the_same_marker_files()
    {
        WriteAgent(_home, "developer");
        WriteChecked(_home);
        DefinitionRoot project = _project with
        {
            StoredCommands = new([], Core.Projects.ProjectCommandsState.None with { Fingerprint = "fp-1", FinderFingerprint = "fp-1" }),
        };

        WorkflowLoad load = await _store.LoadWorkflowAsync([project, _home], "checked", Token);

        load.Problem.ShouldNotBeNull().Reason.ShouldContain("project.commands.check");
    }

    /// <summary>Code review of feature 0051: with several folders a missing commands.yml isn't why there is no check to run.</summary>
    [Theory]
    [InlineData("web", false, false, null, "Runs project.commands.check, and this project's check is in another folder: for now a workflow runs the top folder's only.")]
    [InlineData("web", false, false, "format: x\n", "Runs project.commands.check, and this project's check is in another folder: for now a workflow runs the top folder's only.")]
    [InlineData("", true, false, null, "Runs project.commands.check, and the top folder is left out of this project's check in Settings.")]
    [InlineData("", true, true, null, "Runs project.commands.check, and every folder is left out of this project's check in Settings.")]
    [InlineData("web", true, true, "check: make check\n", "Runs project.commands.check, and every folder is left out of this project's check in Settings.")]
    public async Task A_check_that_cannot_run_for_the_projects_folders_is_refused_with_that_reason(string checkIn, bool topOut, bool webOut, string? file, string reason)
    {
        WriteAgent(_home, "developer");
        WriteChecked(_home);
        if (file is not null)
        {
            Write(_project, "commands.yml", file);
        }

        DefinitionRoot project = _project with
        {
            StoredCommands = new([new("check", "npm test", Core.Projects.ProjectCommandSource.Detected) { Folder = checkIn }], Core.Projects.ProjectCommandsState.None)
            {
                Parts = [new("", "node") { LeftOut = topOut }, new("web", "node") { LeftOut = webOut }],
            },
        };

        WorkflowLoad load = await _store.LoadWorkflowAsync([project, _home], "checked", Token);

        load.Problem.ShouldNotBeNull().Reason.ShouldBe(reason);
    }

    [Fact]
    public async Task A_workflow_whose_project_has_its_check_does_not_find_commands()
    {
        WriteAgent(_home, "developer");
        WriteChecked(_home);
        Write(_project, "commands.yml", "check: make check\n");
        DefinitionRoot project = _project with { StoredCommands = Core.Projects.StoredProjectCommands.None };

        WorkflowLoad load = await _store.LoadWorkflowAsync([project, _home], "checked", Token);

        load.Workflow.ShouldNotBeNull().FindsCommands.ShouldBeFalse();
    }

    [Theory]
    [InlineData("link")]
    [InlineData("dangling")]
    [InlineData("folder")]
    public async Task A_commands_yml_that_is_there_but_not_a_plain_file_is_a_problem_for_an_optional_command(string kind)
    {
        // Infosec of 697f054, L-2: only a commands.yml that is not there at all is missing; anything else in its place is said.
        WriteAgent(_home, "developer");
        WriteChecked(_home, optional: true);
        Directory.CreateDirectory(_project.Path);
        string path = Path.Combine(_project.Path, "commands.yml");
        string elsewhere = Path.Combine(_folder, "elsewhere.yml");
        switch (kind)
        {
            case "link":
                File.WriteAllText(elsewhere, "check: make\n");
                File.CreateSymbolicLink(path, elsewhere);
                break;
            case "dangling":
                File.CreateSymbolicLink(path, elsewhere);
                break;
            default:
                Directory.CreateDirectory(path);
                break;
        }

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        (listing.State, listing.Problem?.Line).ShouldBe((WorkflowListingState.Problem, (int?)4), listing.Problem?.ToString());
        listing.Problem!.Reason.ShouldStartWith("Runs project.commands.check, and this project's .saffron/commands.yml can't be used: ");
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task A_project_saffron_folder_that_cannot_be_read_is_a_problem_for_an_optional_command()
    {
        WriteAgent(_home, "developer");
        WriteChecked(_home, optional: true);
        Directory.CreateDirectory(_project.Path);
        File.SetUnixFileMode(_project.Path, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

            (listing.State, listing.Problem?.Reason).ShouldBe(
                (WorkflowListingState.Problem, "Runs project.commands.check, and this project's .saffron/commands.yml can't be used: The folder could not be read."));
        }
        finally
        {
            File.SetUnixFileMode(_project.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task A_linked_project_saffron_folder_is_a_problem_for_an_optional_command()
    {
        WriteAgent(_home, "developer");
        WriteChecked(_home, optional: true);
        string real = Path.Combine(_folder, "real-saffron");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(Path.GetDirectoryName(_project.Path)!);
        Directory.CreateSymbolicLink(_project.Path, real);

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single(found => found.File == "checked");

        (listing.State, listing.Problem?.Reason).ShouldBe(
            (WorkflowListingState.Problem, "Runs project.commands.check, and this project's .saffron/commands.yml can't be used: The file, or a folder on its way, is a symlink."));
    }

    [Theory]
    [InlineData(null, "check")]
    [InlineData("format: dotnet format\n", "check")]
    [InlineData("check: make\n", null)]
    public async Task A_ready_workflow_lists_the_optional_commands_the_project_lacks(string? file, string? missing)
    {
        // Infosec of 697f054, L-1: the menu says no tests will run before the thread starts.
        WriteAgent(_home, "developer");
        WriteChecked(_home, optional: true);
        Directory.CreateDirectory(_project.Path);
        if (file is not null)
        {
            Write(_project, "commands.yml", file);
        }

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        string.Join(',', listing.MissingCommands ?? []).ShouldBe(missing ?? string.Empty);
    }

    [Fact]
    public async Task A_workflow_naming_a_project_command_cannot_be_chosen_without_a_project()
    {
        WriteAgent(_home, "developer");
        WriteChecked(_home);

        WorkflowListing listing = (await _store.ListWorkflowsAsync([_home], Token)).Single();

        listing.State.ShouldBe(WorkflowListingState.Problem);
        listing.Problem!.Line.ShouldBe(4);
        listing.Problem.Reason.ShouldBe("Runs project.commands.check, and a thread with no project has no project commands.");
    }

    [Fact]
    public async Task A_linked_commands_file_is_never_read()
    {
        WriteAgent(_home, "developer");
        WriteChecked(_home);
        string elsewhere = Path.Combine(_folder, "elsewhere.yml");
        File.WriteAllText(elsewhere, "check: make\n");
        Directory.CreateDirectory(_project.Path);
        File.CreateSymbolicLink(Path.Combine(_project.Path, "commands.yml"), elsewhere);

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        listing.State.ShouldBe(WorkflowListingState.Problem);
        listing.Problem!.Reason.ShouldContain("symlink");
    }

    [Fact]
    public async Task A_parse_problem_is_listed_with_the_file_and_line()
    {
        Write(_project, "workflows/bad.yml", "name: Bad\nsteps:\n  - agent: developer\n    colour: red\n");

        WorkflowListing listing = (await _store.ListWorkflowsAsync(Both, Token)).Single();

        listing.State.ShouldBe(WorkflowListingState.Problem);
        listing.Problem.ShouldBe(new DefinitionProblem(".saffron/workflows/bad.yml", 4, "Unknown key colour."));
    }

    /// <summary>As an agent's skills (infosec review of 3a, M-2): a repository's agent of the same name cannot stand in for the one the user's own workflow runs.</summary>
    [Fact]
    public async Task A_home_workflow_uses_only_home_agents()
    {
        WriteAgent(_project, "developer", description: "From the repository");
        WriteAgent(_home, "developer", description: "Mine");
        WriteWorkflow(_home, "mine", "Mine", "developer");

        WorkflowLoad load = await _store.LoadWorkflowAsync(Both, "mine", Token);

        load.Workflow!.Agents.Single().Agent.Description.ShouldBe("Mine");
        load.Workflow.Agents.Single().Root.ShouldBe(DefinitionRootKind.Home);
    }

    [Fact]
    public async Task A_linked_workflows_folder_or_file_is_never_read()
    {
        WriteAgent(_home, "developer");
        string elsewhere = Path.Combine(_folder, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "x.yml"), "name: X\nsteps:\n  - agent: developer\n");
        Directory.CreateDirectory(_project.Path);
        Directory.CreateSymbolicLink(Path.Combine(_project.Path, "workflows"), elsewhere);
        Directory.CreateDirectory(Path.Combine(_home.Path, "workflows"));
        File.CreateSymbolicLink(Path.Combine(_home.Path, "workflows", "y.yml"), Path.Combine(elsewhere, "x.yml"));

        IReadOnlyList<WorkflowListing> listed = await _store.ListWorkflowsAsync(Both, Token);

        listed.Single().State.ShouldBe(WorkflowListingState.Problem);
        listed.Single().Problem!.Reason.ShouldContain("symlink");
        (await _store.LoadWorkflowAsync(Both, "x", Token)).Workflow.ShouldBeNull();
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("X")]
    public async Task A_name_that_is_not_a_file_name_is_refused(string name)
    {
        (await _store.LoadWorkflowAsync(Both, name, Token)).Problem!.Reason.ShouldBe("No workflow of this name.");
    }

    /// <summary>A workflow whose second step, on line 4, runs the project's check command.</summary>
    private static void WriteChecked(DefinitionRoot root, bool optional = false) =>
        Write(root, "workflows/checked.yml", "name: Checked\nsteps:\n  - agent: developer\n  - id: checks\n    run: project.commands.check\n" + (optional ? "    optional: true\n" : string.Empty));

    private static void WriteAgent(DefinitionRoot root, string name, string extra = "", string description = "Does it") =>
        Write(root, $"agents/{name}.md", $"---\nname: {name}\ndescription: {description}\n{extra}---\nInstructions.\n");

    private static void WriteWorkflow(DefinitionRoot root, string file, string name, params string[] agents) =>
        Write(root, $"workflows/{file}.yml", $"name: {name}\nsteps:\n" + string.Concat(agents.Select(agent => $"  - agent: {agent}\n")));

    private static void Write(DefinitionRoot root, string relative, string text)
    {
        string path = Path.Combine(root.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
