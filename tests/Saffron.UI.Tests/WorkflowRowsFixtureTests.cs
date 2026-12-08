using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The fixture the geometry check draws WorkflowRows' step headers from (DQ-150): a working workflow thread with a step
/// header in each state, each line named once; and the agent chip's list with WorkflowRows' Workflows section, each row
/// named for the geometry check (AC-8, AC-12; stream B review, finding 2).
/// </summary>
public sealed class WorkflowRowsFixtureTests
{
    [Fact]
    public async Task The_fixture_is_listed_and_draws_a_step_header_in_every_state_once()
    {
        Fixtures.Names.ShouldContain(Fixtures.WorkflowRows);
        using Harness harness = new(Fixtures.Create(Fixtures.WorkflowRows)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);

        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<StepHeaderRow>().Count() == 5);

        harness.Ui.Run(() => thread.Rows.Rows.OfType<StepHeaderRow>().Select(TranscriptRowTemplate.StepLineId).ToList()).ShouldBe(
        [
            "div:step-header-handed-off", "div:step-header-done", "div:step-header-failed", "div:step-header-none", "div:step-header-working",
        ]);
    }

    [Fact]
    public async Task The_menu_fixture_lists_the_frames_workflow_rows_each_named_once()
    {
        Fixtures.Names.ShouldContain(Fixtures.WorkflowMenu);
        using Harness harness = new(Fixtures.Create(Fixtures.WorkflowMenu)!);
        ScratchpadSource source = new();
        using NewThreadViewModel form = new(harness.Services, harness.World.Workspace, source);
        harness.Ui.Post(() => form.Apply(new NewThreadState(
            source, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty,
            new ComposerState(SendBlock.None, [new ComposerChip(ComposerChipIds.Agent, "assistant", IsLiteral: false, HasMenu: true)]), 0)));

        harness.Ui.Post(form.ShowAgentsAgain);
        await harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);

        PopoverItem[] workflows = harness.Ui.Run(() => form.Menu.Shown.Where(item => item.Icon == IconPaths.Workflow).ToArray());
        workflows.Select(item => (item.DesignId, item.Detail, item.Trailing)).ShouldBe(
        [
            ("div:option-Plan, build and review", "architect → developer → reviewer", "3 steps"),
            ("div:option-Release notes", "sower → reaper", "2 steps"),
            ("div:option-Nightly triage", "Hidden: this project has a workflow of the same file name.", string.Empty),
            ("div:option-Diff review", "A step uses thread.diff, which this version of Saffron can't give yet.", string.Empty),
            ("div:option-broken", "broken.yml, line 7: until needs a field and a value.", string.Empty),
        ]);
    }

    [Fact]
    public void The_more_menu_fixture_is_listed_and_draws_the_thread_with_changes()
    {
        // Stream B review, finding 2: ThreadHeader and Details draw the ⋯ menu at 240; the check opens it on this thread.
        Fixtures.Names.ShouldContain(Fixtures.ThreadMoreMenu);
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadMoreMenu)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);

        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsMoreMenuOpen, thread.MoreMenu.Count)).ShouldBe((true, 2));
    }

    [Fact]
    public async Task The_refused_fixture_refuses_a_chosen_workflow_with_the_frames_sentence_under_its_chips()
    {
        // WorkflowRows, "A start that is refused", with the chosen workflow's chip and "per step" above it (finding 2).
        Fixtures.Names.ShouldContain(Fixtures.WorkflowRefused);
        using Harness harness = new(Fixtures.Create(Fixtures.WorkflowRefused)!);
        ScratchpadSource source = new();
        using NewThreadViewModel form = new(harness.Services, harness.World.Workspace, source);
        harness.Ui.Post(() => form.Apply(new NewThreadState(
            source, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty,
            new ComposerState(SendBlock.None, [
                new ComposerChip(ComposerChipIds.Agent, "assistant", IsLiteral: false, HasMenu: true),
                new ComposerChip(ComposerChipIds.Model, "sonnet", IsLiteral: true, HasMenu: true)]), 0)));
        harness.Ui.Post(form.ShowAgentsAgain);
        await harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);
        harness.Ui.Post(() => form.Menu.Shown.Single(item => item.Label == "Plan, build and review").Command!.Execute(null));
        harness.Ui.Post(() => form.Composer.Text = "Put model calls behind a Provider");

        await harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await harness.Ui.Until(() => form.StatusIsRefusal);

        harness.Ui.Run(() => (form.StatusLine, form.Composer.Chips.Select(chip => chip.DesignId).ToList())).ShouldSatisfyAllConditions(
            shown => shown.StatusLine.ShouldBe("The workflow couldn't be started: two of its agents carry different skills named engineering-rules."),
            shown => shown.Item2.ShouldBe(["button:Plan, build and review", "span:per step"]));
    }
}
