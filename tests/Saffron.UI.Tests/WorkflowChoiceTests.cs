using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0013, section 5 (AC-1 to AC-3): the agent chip's Workflows section and choosing a workflow.</summary>
public sealed class WorkflowChoiceTests : IDisposable
{
    private static readonly ScratchpadSource Source = new();

    private static readonly AgentChoice Assistant = new("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null);
    private static readonly AgentChoice Reviewer = new("reviewer", "Reviews a change", AgentOrigin.EveryProject, null, "opus");

    private static readonly AgentChoice Feature = new("feature", "Plan, build, review", AgentOrigin.Project, null)
    {
        Kind = AgentChoiceKind.Workflow,
        Key = "workflow:feature",
        Title = "Feature cycle",
        StepAgents = ["architect", "developer", "reviewer"],
    };

    private static readonly AgentChoice NotYet = new("loop", null, AgentOrigin.Project, "Uses a loop block, which this version of Saffron can't run yet.")
    {
        Kind = AgentChoiceKind.Workflow,
        Key = "workflow:loop",
        Title = "Review loop",
    };

    private static readonly AgentChoice Release = new("release", "Cut a release", AgentOrigin.EveryProject, null)
    {
        Kind = AgentChoiceKind.Workflow,
        Key = "workflow:release",
        Title = "Release",
        StepAgents = ["sower"],
    };

    private readonly Harness _harness = new();

    public WorkflowChoiceTests()
    {
        _harness.World.Threads.Agents = [Assistant, Reviewer, Feature, NotYet, Release];
    }

    public void Dispose() => _harness.Dispose();

    private NewThreadViewModel Create()
    {
        NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, Source);
        _harness.Ui.Post(() => form.Apply(new NewThreadState(
            Source, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty,
            new ComposerState(SendBlock.None, [new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: true), new ComposerChip("model", "sonnet", IsLiteral: true, HasMenu: true)]), 0)));
        return form;
    }

    private async Task OpenAsync(NewThreadViewModel form)
    {
        await _harness.Ui.RunAsync(() => form.Composer.Chips[0].Command.ShouldNotBeNull().ShouldBeAssignableTo<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>()!.ExecuteAsync(null));
        await _harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);
    }

    private static PopoverItem Row(NewThreadViewModel form, string label) => form.Menu.Shown.Single(item => item.IsOption && item.Label == label);

    [Fact]
    public async Task Workflows_follow_the_agents_under_their_own_heading_by_their_name_project_first()
    {
        using NewThreadViewModel form = Create();

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Run(() => form.Menu.Shown.Select(item => (item.Kind, item.Label)).ToList()).ShouldBe(
        [
            (PopoverItemKind.Option, "assistant"),
            (PopoverItemKind.Section, "Every project"),
            (PopoverItemKind.Option, "reviewer"),
            (PopoverItemKind.Separator, string.Empty),
            (PopoverItemKind.Section, "Workflows"),
            (PopoverItemKind.Option, "Feature cycle"),
            (PopoverItemKind.Option, "Review loop"),
            (PopoverItemKind.Option, "Release"),
        ]);
    }

    [Fact]
    public async Task A_workflow_row_has_the_workflow_icon_its_steps_agents_joined_by_arrows_and_its_step_count()
    {
        // DQ-124 (WorkflowRows): the 13 px icon in text-secondary, the agents as the second line, "N steps" in Geist Mono 11.
        using NewThreadViewModel form = Create();

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        PopoverItem row = _harness.Ui.Run(() => Row(form, "Feature cycle"));
        (row.Icon, row.IconIsSecondary, row.Detail, row.DetailIsWarning, row.Trailing, row.TrailingIsLiteral)
            .ShouldBe((IconPaths.Workflow, true, "architect → developer → reviewer", false, "3 steps", true));
        row.AccessibleName.ShouldBe("Feature cycle, 3 steps. architect → developer → reviewer");
    }

    [Fact]
    public async Task A_long_workflows_row_names_its_first_six_agents_then_how_many_more_and_keeps_the_full_count()
    {
        // Infosec L-2: a file with hundreds of steps must not make a row of thousands of characters.
        AgentChoice longOne = Feature with { Key = "workflow:long", Title = "Long", StepAgents = [.. Enumerable.Range(1, 9).Select(step => $"a{step}")] };
        _harness.World.Threads.Agents = [Assistant, longOne];
        using NewThreadViewModel form = Create();

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        PopoverItem row = _harness.Ui.Run(() => Row(form, "Long"));
        (row.Detail, row.AccessibleName).ShouldBe(("a1 → a2 → a3 → a4 → a5 → a6 +3 more", "Long, 9 steps. a1 → a2 → a3 → a4 → a5 → a6 +3 more"));
    }

    [Fact]
    public async Task The_agent_chips_list_is_as_wide_as_WorkflowRows_draws_it()
    {
        // Stream B review, finding 2: the frame draws the list at its real size, 340 wide, its rows 330.
        using NewThreadViewModel form = Create();

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Run(() => form.Menu.Width).ShouldBe(Metrics.Popover.AgentListWidth);
    }

    [Fact]
    public async Task A_workflow_of_one_step_says_one_step()
    {
        using NewThreadViewModel form = Create();

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Run(() => Row(form, "Release").Trailing).ShouldBe("1 step");
    }

    [Fact]
    public async Task A_workflow_that_cannot_run_is_shown_disabled_with_its_one_line_reason()
    {
        using NewThreadViewModel form = Create();
        await _harness.Ui.RunAsync(() => OpenAsync(form));

        PopoverItem row = _harness.Ui.Run(() => Row(form, "Review loop"));

        // DQ-124 and DQ-208: listed with the icon, unavailable, its reason as the second line, after the triangle, and its tooltip; a file that was not read to its end has no step count.
        (row.IsEnabled, row.IsDimmed, row.IsQuiet, row.DetailIsWarning, row.Icon, row.Trailing).ShouldBe((false, false, true, true, IconPaths.Workflow, string.Empty));
        row.Tooltip.ShouldBe("Uses a loop block, which this version of Saffron can't run yet.");
        row.AccessibleName.ShouldBe("Review loop, unavailable. Uses a loop block, which this version of Saffron can't run yet.");
    }

    [Fact]
    public async Task A_workflow_with_a_problem_says_the_problem_as_its_one_line_and_is_not_greyed_out_silently()
    {
        // ADR 0064, point 3: the problem's one line is the row's second line and its tooltip (WorkflowRows, DQ-145).
        const string Problem = "Saffron/workflows/release.yml, line 9: Runs project.commands.build, and this project has no .saffron/commands.yml.";
        AgentChoice broken = new("release", "Cut a release", AgentOrigin.Saffron, Problem) { Kind = AgentChoiceKind.Workflow, Key = "workflow:release", Title = "Release" };
        _harness.World.Threads.Agents = [Assistant, broken];
        using NewThreadViewModel form = Create();

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        PopoverItem row = _harness.Ui.Run(() => Row(form, "Release"));
        (row.IsEnabled, row.HasDetail, row.Detail, row.Tooltip, row.AccessibleName).ShouldBe((false, true, Problem, Problem, "Release, unavailable. " + Problem));
    }

    /// <summary>DQ-284 (LoopsAndStages): it was read, so its row has its count too.</summary>
    [Fact]
    public async Task A_workflow_that_can_never_start_says_why_with_its_step_count_and_cannot_be_chosen()
    {
        const string Why = "It has no agent step, so there is nothing to start with.";
        AgentChoice never = new("tidy", null, AgentOrigin.Project, Why) { Kind = AgentChoiceKind.Workflow, Key = "workflow:tidy", Title = "Tidy up", StepCount = 1 };
        _harness.World.Threads.Agents = [Assistant, never];
        using NewThreadViewModel form = Create();

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        PopoverItem row = _harness.Ui.Run(() => Row(form, "Tidy up"));
        (row.IsEnabled, row.IsQuiet, row.Detail, row.Trailing).ShouldBe((false, true, Why, "1 step"));
    }

    [Fact]
    public async Task A_workflow_whose_optional_command_is_missing_says_so_in_place_of_its_steps_and_can_be_chosen()
    {
        // Infosec of 697f054, L-1: said before the thread starts. The row keeps its look and its step count.
        AgentChoice noCheck = Feature with { Note = "No check will run, so no tests will." };
        _harness.World.Threads.Agents = [Assistant, noCheck];
        using NewThreadViewModel form = Create();

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        PopoverItem row = _harness.Ui.Run(() => Row(form, "Feature cycle"));
        (row.IsEnabled, row.Detail, row.DetailIsWarning, row.Trailing).ShouldBe((true, "No check will run, so no tests will.", false, "3 steps"));
    }

    [Fact]
    public void A_workflow_that_cannot_run_cannot_be_chosen()
    {
        using NewThreadViewModel form = Create();

        _harness.Ui.Post(() => form.ChooseAgent(NotYet));

        _harness.Ui.Run(() => form.ChosenAgent).ShouldBeNull();
        _harness.Ui.Run(() => form.Composer.Chips.Select(chip => chip.Label).ToList()).ShouldBe(["assistant", "sonnet"]);
    }

    [Fact]
    public async Task Choosing_a_workflow_names_it_on_the_chip_and_the_model_chip_reads_per_step_with_no_choice()
    {
        using NewThreadViewModel form = Create();
        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Post(() => Row(form, "Feature cycle").Command!.Execute(null));

        _harness.Ui.Run(() => form.IsMenuOpen).ShouldBeFalse();
        _harness.Ui.Run(() => form.Composer.Chips.Select(chip => (chip.Label, chip.HasMenu, chip.IsLiteral)).ToList()).ShouldBe([("Feature cycle", true, false), ("per step", false, true)]);
        _harness.Ui.Run(() => form.Composer.Chips.Select(chip => chip.AccessibleName).ToList()).ShouldBe(["Agent, Feature cycle", "Model, per step"]);

        // DQ-124 (WorkflowRows): the chip carries the workflow icon; "per step" is bordered, not a button, with its tooltip.
        _harness.Ui.Run(() => form.Composer.Chips.Select(chip => (chip.Icon, chip.IsFramed, chip.Tooltip)).ToList())
            .ShouldBe([(IconPaths.Workflow, false, string.Empty), (null, true, "Each step uses its agent's model")]);

        // Stream B review, finding 8: a screen reader hears the tooltip's sentence as the static chip's hint.
        _harness.Ui.Run(() => form.Composer.Chips.Select(chip => chip.AccessibleHint).ToList()).ShouldBe([string.Empty, "Each step uses its agent's model"]);
    }

    [Fact]
    public async Task A_chosen_workflow_starts_with_its_key_from_the_folder_it_was_chosen_in()
    {
        using NewThreadViewModel form = Create();
        await _harness.Ui.RunAsync(() => OpenAsync(form));
        _harness.Ui.Post(() => Row(form, "Feature cycle").Command!.Execute(null));
        _harness.Ui.Post(() => form.Composer.Text = "Add a provider");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);

        _harness.World.Threads.AgentStarts.Zip(_harness.World.Threads.AgentOrigins).ShouldBe([("workflow:feature", AgentOrigin.Project)]);
    }

    [Fact]
    public async Task The_chosen_workflow_is_the_current_row_when_the_list_opens_again()
    {
        using NewThreadViewModel form = Create();
        await _harness.Ui.RunAsync(() => OpenAsync(form));
        _harness.Ui.Post(() => Row(form, "Release").Command!.Execute(null));

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Run(() => form.Menu.Shown.Where(item => item.IsCurrent).Select(item => item.Label).ToList()).ShouldBe(["Release"]);
    }

    [Fact]
    public async Task Choosing_an_agent_after_a_workflow_gives_the_model_chip_back()
    {
        using NewThreadViewModel form = Create();
        await _harness.Ui.RunAsync(() => OpenAsync(form));
        _harness.Ui.Post(() => Row(form, "Feature cycle").Command!.Execute(null));
        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Post(() => Row(form, "assistant").Command!.Execute(null));

        _harness.Ui.Run(() => form.Composer.Chips.Select(chip => (chip.Label, chip.HasMenu)).ToList()).ShouldBe([("assistant", true), ("sonnet", true)]);
    }
}

/// <summary>Review of 1e03c80, item 2: a chosen workflow is matched again each time the list is read, and a refused start says so.</summary>
public sealed class ChosenWorkflowRefreshTests : IDisposable
{
    private static readonly ScratchpadSource Source = new();

    private static readonly AgentChoice Assistant = new("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null);

    private static readonly AgentChoice Feature = new("feature", "Plan, build, review", AgentOrigin.Project, null)
    {
        Kind = AgentChoiceKind.Workflow,
        Key = "workflow:feature",
        Title = "Feature cycle",
    };

    private readonly Harness _harness = new();

    public ChosenWorkflowRefreshTests()
    {
        _harness.World.Threads.Agents = [Assistant, Feature];
    }

    public void Dispose() => _harness.Dispose();

    private NewThreadViewModel Create()
    {
        NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, Source);
        _harness.Ui.Post(() => form.Apply(new NewThreadState(
            Source, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty,
            new ComposerState(SendBlock.None, [new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: true), new ComposerChip("model", "sonnet", IsLiteral: true, HasMenu: true)]), 0)));
        _harness.Ui.Post(() => form.ChooseAgent(Feature));
        return form;
    }

    private async Task OpenAsync(NewThreadViewModel form)
    {
        await _harness.Ui.RunAsync(() => form.Composer.Chips[0].Command.ShouldNotBeNull().ShouldBeAssignableTo<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>()!.ExecuteAsync(null));
        await _harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);
    }

    [Fact]
    public async Task A_chosen_workflow_is_taken_afresh_when_the_list_is_read()
    {
        using NewThreadViewModel form = Create();
        AgentChoice renamed = new("feature", "Plan, build, review, ship", AgentOrigin.Project, null)
        {
            Kind = AgentChoiceKind.Workflow,
            Key = "workflow:feature",
            Title = "Feature cycle 2",
        };
        _harness.World.Threads.Agents = [Assistant, renamed];

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Run(() => (form.ChosenAgent, form.Composer.Chips[0].Label, form.Menu.Shown.Single(item => item.IsCurrent).Label)).ShouldBe((renamed, "Feature cycle 2", "Feature cycle 2"));
    }

    [Fact]
    public async Task A_chosen_workflow_that_is_gone_is_cleared_and_the_line_says_so()
    {
        using NewThreadViewModel form = Create();
        _harness.World.Threads.Agents = [Assistant];

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Run(() => (form.ChosenAgent, form.StatusLine, form.StatusIsDanger, form.Composer.Chips[1].Label)).ShouldBe((null, "Feature cycle is no longer in this list.", true, "sonnet"));

        // WorkflowRows, "A start that is refused": the line leads with the 12 px cross, in 12.5 px.
        _harness.Ui.Run(() => form.StatusIsRefusal).ShouldBeTrue();
    }

    [Fact]
    public async Task A_chosen_workflow_that_can_no_longer_run_is_cleared_with_its_reason()
    {
        using NewThreadViewModel form = Create();
        _harness.World.Threads.Agents =
        [
            Assistant,
            new AgentChoice("feature", null, AgentOrigin.Project, "feature.yml, line 3: steps: is missing") { Kind = AgentChoiceKind.Workflow, Key = "workflow:feature", Title = "Feature cycle" },
        ];

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Run(() => (form.ChosenAgent, form.StatusLine)).ShouldBe((null, "The workflow couldn't be started: feature.yml, line 3: steps: is missing"));
    }

    [Fact]
    public async Task A_refused_workflow_start_keeps_the_text_and_names_the_workflow_not_an_agent()
    {
        _harness.World.Threads.RefuseAgentsWith = "The workflow couldn't be loaded.";
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Composer.Text = "keep me");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.AgentProblem is not null);

        _harness.Ui.Run(() => (form.Composer.Text, form.StatusLine, form.StatusIsRefusal)).ShouldBe(("keep me", "The workflow couldn't be started: the workflow couldn't be loaded.", true));
    }
}
