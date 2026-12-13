using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0018, AC-4 and AC-5 (frames Main and StagesDetails; DQ-188, DQ-189): the workflow strip under a workflow
/// thread's header: "Workflow", a pill per step with its mark, the loop's sentence and round, then Conversation | Stages
/// and, once a report exists, Open report.
/// </summary>
public sealed class WorkflowStripTests
{
    private static async Task<ThreadViewModel> ShownAsync(Harness harness, StagesView? view = null)
    {
        if (view is not null)
        {
            harness.World.Stages.Publish(Fixtures.MainThread, view);
        }

        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);
        return thread;
    }

    [Fact]
    public async Task A_thread_that_runs_no_workflow_has_no_strip()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness);

        harness.Ui.Run(() => thread.Strip.IsShown).ShouldBeFalse();
    }

    [Fact]
    public async Task A_workflow_thread_shows_a_pill_per_step_with_its_latest_mark_and_the_current_one_accented()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Run(() => thread.Strip.IsShown).ShouldBeTrue();
        harness.Ui.Run(() => thread.Strip.Pills.Select(pill => (pill.Label, pill.Mark, pill.IsCurrent)).ToList()).ShouldBe(
        [
            ("Architect", StatusMarkKind.Done, false),
            ("Developer", StatusMarkKind.Working, true),
            ("Reviewer", StatusMarkKind.Waiting, false),
        ]);
    }

    [Fact]
    public async Task Pills_after_the_first_are_joined_by_the_rule()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Run(() => thread.Strip.Pills.Select(pill => pill.HasRuleBefore).ToList()).ShouldBe([false, true, true]);
    }

    [Fact]
    public async Task The_workflow_label_is_drawn_in_capitals()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Run(() => thread.Strip.WorkflowLabel).ShouldBe("WORKFLOW");
    }

    [Fact]
    public async Task In_a_loop_the_strip_says_the_loop_and_its_round_of_the_most()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Run(() => (thread.Strip.HasLoop, thread.Strip.LoopSentence, thread.Strip.RoundText))
            .ShouldBe((true, "Developer and Reviewer loop until approved", "round 2 of 3"));
    }

    [Fact]
    public async Task A_loop_with_no_most_says_its_round_alone()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        StagesView view = Fixtures.StripView with { Loop = Fixtures.StripView.Loop! with { MaxRounds = null } };
        using ThreadViewModel thread = await ShownAsync(harness, view);

        harness.Ui.Run(() => thread.Strip.RoundText).ShouldBe("round 2");
    }

    [Fact]
    public async Task Outside_a_loop_there_is_no_sentence_and_no_round()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView with { Loop = null });

        harness.Ui.Run(() => (thread.Strip.HasLoop, thread.Strip.HasRound)).ShouldBe((false, false));
    }

    [Fact]
    public async Task A_new_value_from_the_engine_replaces_the_pills()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.RunViewStages);

        await harness.Ui.Until(() => thread.Strip.Pills.Count == 4);
        harness.Ui.Run(() => thread.Strip.Pills.Select(pill => pill.Mark).ToList())
            .ShouldBe([StatusMarkKind.Done, StatusMarkKind.Done, StatusMarkKind.Done, StatusMarkKind.Queued]);
    }

    [Fact]
    public async Task The_current_pills_place_is_known_so_the_strip_can_keep_it_in_view()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Run(() => thread.Strip.CurrentPillIndex).ShouldBe(1);
    }

    [Fact]
    public async Task A_pill_says_its_name_its_mark_and_whether_it_is_the_current_step()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Run(() => thread.Strip.Pills.Select(pill => pill.AccessibleName).ToList()).ShouldBe(
        [
            "Architect, done",
            "Developer, working, current step",
            "Reviewer, not yet",
        ]);
    }

    [Fact]
    public async Task Clicking_a_pill_opens_stages_at_its_latest_execution()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Post(() => thread.Strip.Pills[0].OpenCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsStagesOpen, thread.Stages.OpenedKey)).ShouldBe((true, "s4"));
    }

    [Fact]
    public async Task Clicking_a_pill_that_has_not_run_opens_stages_at_the_current_step()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        StagesView view = Fixtures.StripView with { Pills = [.. Fixtures.StripView.Pills.Take(2), Fixtures.StripView.Pills[2] with { LatestKey = null }] };
        using ThreadViewModel thread = await ShownAsync(harness, view);

        harness.Ui.Post(() => thread.Strip.Pills[2].OpenCommand.Execute(null));

        harness.Ui.Run(() => thread.Stages.OpenedKey).ShouldBe("s20");
    }

    [Fact]
    public async Task The_switch_goes_to_stages_and_back_to_the_conversation()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Post(() => thread.Strip.ShowStagesCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsStagesOpen, thread.Strip.IsStagesOpen, thread.Stages.OpenedKey)).ShouldBe((true, true, "s20"));

        harness.Ui.Post(() => thread.Strip.ShowConversationCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsStagesOpen, thread.Strip.IsStagesOpen)).ShouldBe((false, false));
    }

    [Fact]
    public async Task The_switch_says_which_view_is_pressed()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);

        harness.Ui.Run(() => (thread.Strip.ConversationName, thread.Strip.StagesName)).ShouldBe(("Conversation, selected", "Stages"));
        harness.Ui.Post(() => thread.Strip.ShowStagesCommand.Execute(null));
        harness.Ui.Run(() => (thread.Strip.ConversationName, thread.Strip.StagesName)).ShouldBe(("Conversation", "Stages, selected"));
    }

    [Fact]
    public async Task Open_report_is_drawn_only_once_a_report_is_written()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);
        harness.Ui.Run(() => thread.Strip.HasReport).ShouldBeFalse();

        harness.World.Stages.Publish(Fixtures.MainThread, Fixtures.RunViewStages);

        await harness.Ui.Until(() => thread.Strip.HasReport);
    }

    [Fact]
    public async Task Open_report_cannot_open_the_file_until_the_file_view_is_built()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.RunViewStages);

        harness.Ui.Run(() => thread.Strip.OpenReportCommand.CanExecute(null)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_loop_sentence_moves_into_the_rounds_tooltip_when_it_does_not_fit()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await ShownAsync(harness, Fixtures.StripView);
        harness.Ui.Run(() => (thread.Strip.ShowsLoopSentence, thread.Strip.RoundTooltip)).ShouldBe((true, (string?)null));

        harness.Ui.Post(() => thread.Strip.ShowsLoopSentence = false);

        harness.Ui.Run(() => thread.Strip.RoundTooltip).ShouldBe("Developer and Reviewer loop until approved");
    }

    // The 1136 px main region of the frame: "Workflow" 66, three pills joined by two rules, the sentence, the round, the
    // switch; 20 each side, 10 between the parts.
    private static readonly StripWidths Frame = new(Label: 66, Pills: 333, Sentence: 260, Round: 86, Switch: 159.5, Report: 0);

    [Fact]
    public void Everything_shows_when_it_fits()
    {
        WorkflowStripFit.Choose(Frame, 1096).ShouldBe(new StripFitResult(ShowsSentence: true, PillsWidth: 333));
    }

    [Fact]
    public void The_loop_sentence_goes_first_when_the_row_narrows()
    {
        // With the sentence the row needs 66 + 333 + 260 + 86 + 1 + 159.5 and six gaps (the spacer has one each side):
        // 965.5. Without it, 695.5.
        WorkflowStripFit.Choose(Frame, 900).ShouldBe(new StripFitResult(ShowsSentence: false, PillsWidth: 333));
    }

    [Fact]
    public void Then_only_the_pills_give_way_and_scroll()
    {
        // The pills' box takes what the label, the round, the divider and the switch with four gaps leave: 616 - 352.5.
        WorkflowStripFit.Choose(Frame, 616).ShouldBe(new StripFitResult(ShowsSentence: false, PillsWidth: 263.5));
    }

    [Fact]
    public void Open_report_takes_its_place_after_the_switch()
    {
        StripWidths withReport = Frame with { Report = 89.5 };

        WorkflowStripFit.Choose(withReport, 616).ShouldBe(new StripFitResult(ShowsSentence: false, PillsWidth: 164));
    }

    [Fact]
    public void The_pills_never_take_less_than_nothing()
    {
        WorkflowStripFit.Choose(Frame, 100).ShouldBe(new StripFitResult(ShowsSentence: false, PillsWidth: 0));
    }
}
