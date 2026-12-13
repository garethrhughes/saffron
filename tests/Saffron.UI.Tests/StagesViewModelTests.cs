using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0018, AC-5 and AC-6 (frames RunView and StagesDetails; DQ-188 to DQ-192, DQ-195): the Stages view in place
/// of the thread's middle and right panes: the list of every step execution in its sections, and the opened one's
/// detail, live; how it is reached (a pill, ⋯, Ctrl+Shift+G) and left (Conversation, Escape).
/// </summary>
public sealed class StagesViewModelTests
{
    private static readonly KeyChord StagesChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "G");

    private static async Task<(Harness Harness, ThreadViewModel Thread)> OpenAsync(StagesView? view = null, bool withDetail = true)
    {
        Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        harness.World.Stages.Publish(Fixtures.MainThread, view ?? Fixtures.RunViewStages);
        if (withDetail)
        {
            harness.World.Stages.PublishDetail(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, Fixtures.ReviewerRoundOne);
        }

        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);
        return (harness, thread);
    }

    private static async Task<StageDetailViewModel> OpenReviewerAsync(Harness harness, ThreadViewModel thread)
    {
        harness.Ui.Post(() => thread.OpenStages(Fixtures.ReviewerRoundOneKey));
        await harness.Ui.Until(() => thread.Stages.Detail is not null);
        return harness.Ui.Run(() => thread.Stages.Detail!);
    }

    [Theory]
    [InlineData(768, 421.2, 322.8)]
    [InlineData(612, 329.72, 258.28)]
    [InlineData(1200, 680.4, 495.6)]
    public void The_result_tabs_columns_split_as_runviews_flex_row_does(double width, double left, double right)
    {
        // RunView: flex 3 1 360 and 2 1 280 with a 24 gap; the JSON box's 280 is inside its 1 px border, so it starts at 282.
        (double Left, double Right) columns = Metrics.Stages.ResultColumns(width);

        columns.Left.ShouldBe(left, 0.05);
        columns.Right.ShouldBe(right, 0.05);
    }

    [Fact]
    public async Task The_list_holds_the_sections_titles_in_capitals_and_each_rows_mark_and_label()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => thread.Stages.Entries.Select(entry => entry switch
            {
                StageSectionEntry section => "# " + section.Title,
                StageRowEntry row => $"{row.Name} | {row.Mark} | {row.RightLabel}",
                _ => "?",
            }).ToList()).ShouldBe(
            [
                "Architect | Done | plan",
                "# LOOP · ROUND 1",
                "Developer | Done | diff",
                "Reviewer | Done | changes requested",
                "# LOOP · ROUND 2",
                "Developer | Done | diff",
                "Reviewer | Done | approved",
                "# IF · SECURITY CHECK NEEDED?",
                "Infosec | Queued | skipped, condition false",
                "# FINISH",
                "Report | Done | written",
                "Done | Done | ready to commit",
            ]);
        }
    }

    [Fact]
    public async Task Rows_in_a_block_are_indented_12_more_than_its_title_and_a_finish_row_is_not()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => thread.Stages.Entries.Select(entry => entry.Indent).ToList())
                .ShouldBe([9.0, 9, 21, 21, 9, 21, 21, 9, 21, 9, 9, 9]);
        }
    }

    [Fact]
    public async Task A_nested_loops_title_and_rows_go_12_further_in_per_level()
    {
        StagesView nested = Fixtures.RunViewStages with
        {
            Sections =
            [
                new StageSection(StageSectionKind.LoopRound, "Loop · round 1 › loop · round 2", [1, 2], null,
                    [new StageRow("s9", StageKind.Agent, "review", "Reviewer", 3, 2, StageMark.Done, "changes requested")], Depth: 1),
            ],
        };
        (Harness harness, ThreadViewModel thread) = await OpenAsync(nested, withDetail: false);
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => thread.Stages.Entries.Select(entry => (entry.Indent, entry is StageSectionEntry section ? section.Title : null)).ToList())
                .ShouldBe([(21.0, "LOOP · ROUND 1 › LOOP · ROUND 2"), (33.0, null)]);
        }
    }

    [Fact]
    public async Task A_row_says_its_name_step_round_mark_and_label()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => thread.Stages.Entries.OfType<StageRowEntry>().Select(row => row.AccessibleName).ToList()).ShouldBe(
            [
                "Architect, step 1, done, plan",
                "Developer, step 2, round 1, done, diff",
                "Reviewer, step 3, round 1, done, changes requested",
                "Developer, step 2, round 2, done, diff",
                "Reviewer, step 3, round 2, done, approved",
                "Infosec, step 4, skipped, skipped, condition false",
                "Report, done, written",
                "Done, done, ready to commit, open",
            ]);
        }
    }

    [Fact]
    public async Task Opening_stages_with_no_row_named_opens_the_current_one()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync(Fixtures.StripView, withDetail: false);
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => (thread.IsStagesOpen, thread.Stages.OpenedKey)).ShouldBe((true, "s20"));
        }
    }

    [Fact]
    public async Task A_finished_workflow_opens_at_its_last_row()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync(withDetail: false);
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => thread.Stages.OpenedKey).ShouldBe("done");
        }
    }

    [Fact]
    public async Task The_opened_row_is_marked_and_says_so()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            await OpenReviewerAsync(harness, thread);

            StageRowEntry opened = harness.Ui.Run(() => thread.Stages.Entries.OfType<StageRowEntry>().Single(row => row.IsOpened));
            opened.Key.ShouldBe(Fixtures.ReviewerRoundOneKey);
            opened.AccessibleName.ShouldEndWith(", open");
        }
    }

    [Fact]
    public async Task The_detail_names_the_step_and_its_round_in_capitals_then_the_agent()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            StageDetailViewModel detail = await OpenReviewerAsync(harness, thread);

            harness.Ui.Run(() => (detail.StepText, detail.Name)).ShouldBe(("STEP 3 · ROUND 1", "Reviewer"));
        }
    }

    [Fact]
    public async Task The_result_tab_shows_each_returned_field_and_the_json_it_matched()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            StageDetailViewModel detail = await OpenReviewerAsync(harness, thread);

            harness.Ui.Run(() => detail.Fields.Select(field => field.Name).ToList()).ShouldBe(["verdict", "summary", "findings"]);
            harness.Ui.Run(() => (thread.Stages.Tab, detail.HasJson, detail.JsonTitle, detail.JsonMatches))
                .ShouldBe((StageTab.Result, true, "RETURNED JSON", "matches the agent's interface"));
            harness.Ui.Run(() => detail.Json).ShouldBe(Fixtures.ReviewerRoundOne.Result!.Json);
        }
    }

    [Fact]
    public async Task What_happened_next_names_the_condition_its_result_and_what_ran()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            StageDetailViewModel detail = await OpenReviewerAsync(harness, thread);

            harness.Ui.Run(() => (detail.HasNext, detail.NextTitle, detail.NextCondition, detail.NextResult, detail.NextSentence)).ShouldBe(
                (true, "WHAT HAPPENED NEXT", "until reviewer.verdict == \"approved\"", "false", "The loop went round again: Developer, round 2."));
        }
    }

    [Fact]
    public async Task What_it_was_given_says_it_was_rebuilt_and_draws_the_diffs_line_apart()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            StageDetailViewModel detail = await OpenReviewerAsync(harness, thread);
            harness.Ui.Post(() => thread.Stages.ShowGivenCommand.Execute(null));

            harness.Ui.Run(() => (thread.Stages.Tab, detail.GivenNote)).ShouldBe(
                (StageTab.Given, "Rebuilt from the workflow and the earlier steps' results, not a copy of what was sent."));
            harness.Ui.Run(() => detail.GivenLines.Select(line => (line.Text, line.IsDiffLine)).ToList()).ShouldBe(
            [
                ("## plan", false),
                ("docs/plans/provider-interface.md", false),
                ("## diff", false),
                ("The thread's diff when this step began: 12,408 characters. The diff itself isn't kept.", true),
            ]);
        }
    }

    [Fact]
    public async Task The_tool_calls_and_conversation_tabs_draw_that_executions_rows_as_the_transcript_does()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            StageDetailViewModel detail = await OpenReviewerAsync(harness, thread);

            harness.Ui.Run(() => detail.ToolRows.Rows.OfType<ToolCallRow>().Select(row => (row.Tool, row.Position)).ToList())
                .ShouldBe([("Read", GroupPosition.First), ("Grep", GroupPosition.Last)]);
            harness.Ui.Run(() => detail.ConversationRows.Rows.OfType<AgentBlockRow>().Count()).ShouldBe(1);
        }
    }

    [Fact]
    public async Task A_skipped_rows_result_says_why()
    {
        StageRow skipped = Fixtures.RunViewStages.Sections[3].Rows[0];
        (Harness harness, ThreadViewModel thread) = await OpenAsync(withDetail: false);
        using (harness)
        using (thread)
        {
            harness.World.Stages.PublishDetail(Fixtures.MainThread, skipped.Key, new StageDetail(skipped, null, null, [], [], null));
            harness.Ui.Post(() => thread.OpenStages(skipped.Key));
            await harness.Ui.Until(() => thread.Stages.Detail is not null);

            harness.Ui.Run(() => (thread.Stages.Detail!.HasFields, thread.Stages.Detail.ResultNote)).ShouldBe((false, "Skipped, condition false."));
        }
    }

    [Fact]
    public async Task The_detail_follows_the_step_while_it_runs()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            await OpenReviewerAsync(harness, thread);

            StageDetail later = Fixtures.ReviewerRoundOne with { Next = null };
            harness.World.Stages.PublishDetail(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, later);

            await harness.Ui.Until(() => thread.Stages.Detail is { HasNext: false });
        }
    }

    [Fact]
    public async Task Down_moves_the_highlight_and_enter_opens_it()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            await OpenReviewerAsync(harness, thread);

            harness.Ui.Run(() => thread.Stages.Keys(new KeyChord(KeyModifiers.None, KeyboardStop.Down))).ShouldBeTrue();
            harness.Ui.Run(() => (thread.Stages.HighlightedKey, thread.Stages.OpenedKey)).ShouldBe(("s20", Fixtures.ReviewerRoundOneKey));

            harness.Ui.Run(() => thread.Stages.Keys(new KeyChord(KeyModifiers.None, KeyNames.Enter))).ShouldBeTrue();
            harness.Ui.Run(() => thread.Stages.OpenedKey).ShouldBe("s20");
        }
    }

    [Theory]
    [InlineData(KeyboardStop.Up, "s8")]
    [InlineData(KeyboardStop.Home, "s4")]
    [InlineData(KeyboardStop.End, "done")]
    public async Task Up_home_and_end_move_the_highlight_over_rows_never_titles(string key, string highlighted)
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            await OpenReviewerAsync(harness, thread);

            harness.Ui.Run(() => thread.Stages.Keys(new KeyChord(KeyModifiers.None, key))).ShouldBeTrue();

            harness.Ui.Run(() => thread.Stages.HighlightedKey).ShouldBe(highlighted);
        }
    }

    [Fact]
    public async Task Escape_in_stages_goes_back_to_the_conversation()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Escape))).ShouldBeTrue();

            harness.Ui.Run(() => thread.IsStagesOpen).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Escape_is_not_taken_while_stages_is_closed()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Run(() => harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Escape))).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Going_back_to_the_conversation_lets_go_of_the_opened_rows_detail()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            await OpenReviewerAsync(harness, thread);
            await harness.World.Stages.DetailReadersBecome(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, 1);

            harness.Ui.Post(() => thread.ShowConversation());

            await harness.World.Stages.DetailReadersBecome(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, 0);
        }
    }

    [Fact]
    public async Task Stages_follows_events_in_the_more_menu_on_a_workflow_thread()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Run(() => thread.MoreMenu.Select(item => (item.Text, item.KeyCap, item.StartsGroup)).ToList()).ShouldBe(
            [
                ("Events", harness.Keyboard.Describe(ThreadViewModel.EventsChord), false),
                ("Stages", harness.Keyboard.Describe(StagesChord), false),
                ("Delete thread…", harness.Keyboard.Describe(ThreadViewModel.DeleteChord), true),
            ]);
        }
    }

    [Fact]
    public async Task Stages_in_the_more_menu_opens_it_at_the_current_step_and_closes_the_menu()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync(Fixtures.StripView, withDetail: false);
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

            harness.Ui.Post(() => thread.MoreMenu.Single(item => item.Text == "Stages").Command.Execute(null));

            harness.Ui.Run(() => (thread.IsMoreMenuOpen, thread.IsStagesOpen, thread.Stages.OpenedKey)).ShouldBe((false, true, "s20"));
        }
    }

    [Fact]
    public async Task A_one_agent_thread_has_no_stages_in_its_more_menu()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);

        harness.Ui.Run(() => thread.MoreMenu.Select(item => item.Text).ToList()).ShouldBe(["Events", "Delete thread…"]);
    }

    [Fact]
    public async Task Ctrl_shift_g_opens_stages_at_the_current_step_and_again_goes_back()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync(Fixtures.StripView, withDetail: false);
        using (harness)
        using (thread)
        {
            harness.Ui.Run(() => harness.Keyboard.Press(StagesChord)).ShouldBeTrue();
            harness.Ui.Run(() => (thread.IsStagesOpen, thread.Stages.OpenedKey)).ShouldBe((true, "s20"));

            harness.Ui.Run(() => harness.Keyboard.Press(StagesChord)).ShouldBeTrue();
            harness.Ui.Run(() => thread.IsStagesOpen).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Ctrl_shift_g_is_not_taken_on_a_one_agent_thread()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0 && thread.Strip.HasArrived);

        harness.Ui.Run(() => harness.Keyboard.Press(StagesChord)).ShouldBeFalse();
        harness.Ui.Run(() => thread.IsStagesOpen).ShouldBeFalse();
    }

    [Fact]
    public async Task The_stages_key_listens_only_while_the_thread_is_shown()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        {
            harness.Keyboard.Listening(StagesChord).ShouldBe(1);

            harness.Ui.Post(thread.Dispose);

            harness.Keyboard.Listening(StagesChord).ShouldBe(0);
        }
    }
}
