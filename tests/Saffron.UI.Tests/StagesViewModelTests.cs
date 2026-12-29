using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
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
    private static readonly KeyChord StagesChord = new(KeyModifiers.Primary | KeyModifiers.Shift, "G");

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
                "Reviewer | Stopped | changes requested",
                "# LOOP · ROUND 2",
                "Developer | Done | diff",
                "Reviewer | Done | approved",
                "# IF · SECURITY CHECK NEEDED?",
                "Infosec | Queued | skipped, branch not taken",
                "# FINISH",
                "Report | Done | written",
                "Done | Done | ready to commit",
            ]);
        }
    }

    [Fact]
    public async Task The_done_row_keeps_ready_to_commit_at_its_right_and_says_its_headline_under_its_name()
    {
        // Review of 3206997, Major 2: the headline is a second line under "Done", never the right label (DQ-207).
        (Harness harness, ThreadViewModel thread) = await OpenAsync(Fixtures.HeadlinedStages);
        using (harness)
        using (thread)
        {
            // A finished run opens on its Done row.
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => thread.Stages.Entries.OfType<StageRowEntry>().Last() is var done
                ? (done.Name, done.RightLabel, done.Note, done.HasNote, done.AccessibleName)
                : default).ShouldBe(("Done", "ready to commit", Fixtures.HeadlineNote, true, "Done, done, ready to commit, " + Fixtures.HeadlineNote + ", open"));
        }
    }

    /// <summary>DQ-207: "requires changes" is beside the warn triangle in the primary ink; the row keeps its tick, as the workflow did end.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_done_rows_headline_has_the_triangle_only_when_it_warns(bool warns)
    {
        StageSection finish = Fixtures.HeadlinedStages.Sections[^1];
        (Harness harness, ThreadViewModel thread) = await OpenAsync(Fixtures.HeadlinedStages with
        {
            Sections = [.. Fixtures.HeadlinedStages.Sections.SkipLast(1), finish with { Rows = [.. finish.Rows.Select(row => row with { NoteWarns = warns })] }],
        });
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));
            StageRowEntry done = harness.Ui.Run(() => thread.Stages.Entries.OfType<StageRowEntry>().Last());

            PopoverHeightTests.Prepare();
            Grid host = [];
            Themes.Apply(host.Resources, SaffronPalette.Dark);
            (Label note, VisualElement mark) = harness.Ui.Run(() =>
            {
                host.Add(new StagesPane { BindingContext = thread.Stages });
                Label line = ((IVisualTreeElement)host).GetVisualTreeDescendants().OfType<Label>().Single(label => label.Text == done.Note);
                return (line, ((Grid)line.Parent).Children.OfType<Microsoft.Maui.Controls.Shapes.Path>().Single());
            });

            (done.Mark, mark.IsVisible).ShouldBe((StatusMarkKind.Done, warns));
            note.TextColor.ShouldBe((Color)host.Resources[warns ? "Color.TextPrimary" : "Color.TextSecondary"]);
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
                "Infosec, step 4, skipped, skipped, branch not taken",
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
                .ShouldBe((StageTab.Result, true, "RETURNED", "matches the agent's interface"));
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
            harness.Ui.Run(() => detail.GivenRows.Rows.Select(line => (line.Text, line.IsDiffLine)).ToList()).ShouldBe(
            [
                ("## plan", false),
                ("docs/plans/provider-interface.md", false),
                ("## diff", false),
                ("The thread's diff when this step began: 12,408 characters. The diff itself isn't kept.", true),
            ]);
        }
    }

    [Fact]
    public void A_given_line_over_the_file_views_bound_is_cut_there_with_the_same_marker()
    {
        // Infosec's final review of 4c, M-3: what a step was given is drawn as rows, each at most 2,000 characters.
        string longLine = new('x', FileViewSentences.MaxLineCharacters + 1234);
        StageDetailViewModel detail = new(Fixtures.ReviewerRoundOne with { Given = "## plan\n" + longLine, DiffLine = null }, _ => []);

        detail.GivenRows.Rows.Select(line => (line.Text, line.IsDiffLine, line.CutCharacters)).ShouldBe(
        [
            ("## plan", false, 0),
            (new string('x', FileViewSentences.MaxLineCharacters) + "…1,234 more characters", false, 1234),
        ]);
    }

    [Fact]
    public void A_later_value_with_the_same_given_text_leaves_its_rows_as_they_were_drawn()
    {
        // Infosec's final review of 4c, M-3: a running step's updates do not redraw Given.
        StageDetailViewModel detail = new(Fixtures.ReviewerRoundOne, _ => []);
        int resets = 0;
        detail.GivenRows.WasReset += () => resets++;

        detail.Update(Fixtures.ReviewerRoundOne with { Given = new string(Fixtures.ReviewerRoundOne.Given!.AsSpan()) });
        detail.Update(Fixtures.ReviewerRoundOne with { Given = Fixtures.ReviewerRoundOne.Given + "\nmore" });

        resets.ShouldBe(1);
    }

    [Fact]
    public void A_later_value_whose_diff_line_changed_draws_the_given_rows_again()
    {
        // Review of 3206997, a mutation that survived: the dedupe compares the diff line too, as it decides a row's ink.
        StageDetailViewModel detail = new(Fixtures.ReviewerRoundOne, _ => []);
        int resets = 0;
        detail.GivenRows.WasReset += () => resets++;

        detail.Update(Fixtures.ReviewerRoundOne with { DiffLine = null });

        (resets, detail.GivenRows.Rows.Any(line => line.IsDiffLine)).ShouldBe((1, false));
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

            harness.Ui.Run(() => (thread.Stages.Detail!.HasFields, thread.Stages.Detail.ResultNote)).ShouldBe((false, "Skipped, branch not taken."));
        }
    }

    [Theory]
    [InlineData(StageMark.Working, null, "Nothing returned yet.")]
    [InlineData(StageMark.Done, null, "Nothing returned.")]
    [InlineData(StageMark.Failed, null, "Nothing returned.")]
    [InlineData(StageMark.Skipped, "skipped, branch not taken", "Skipped, branch not taken.")]
    public void A_row_that_returned_nothing_says_so_and_yet_while_it_runs(StageMark mark, string? label, string note)
    {
        // DQ-197: "Nothing returned yet." while the step is still running.
        StageSentences.ResultNote(new StageRow("e1", StageKind.Agent, "developer", "developer", 1, null, mark, label)).ShouldBe(note);
    }

    [Fact]
    public void A_skipped_pill_says_why_in_its_tooltip_and_its_name()
    {
        // Infosec of 697f054, L-1: told apart from a branch not taken.
        StripPillViewModel noCommand = new(new StripPill("check", StageKind.Skipped, "check", StageMark.Skipped, false, "skipped:9", Note: "Skipped: no check command, so no tests ran."), true, _ => { });
        StripPillViewModel branch = new(new StripPill("check", StageKind.Skipped, "check", StageMark.Skipped, false, "skipped:9", Note: "Skipped: its branch wasn't taken."), true, _ => { });

        (noCommand.Tooltip, noCommand.AccessibleName).ShouldBe(("Skipped: no check command, so no tests ran.", "check. Skipped: no check command, so no tests ran."));

        // DQ-209. The sentence says "skipped" itself, so the name doesn't say it twice.
        (branch.Tooltip, branch.AccessibleName).ShouldBe(("Skipped: its branch wasn't taken.", "check. Skipped: its branch wasn't taken."));
    }

    [Fact]
    public void A_skip_with_a_line_says_its_line_as_what_it_returned()
    {
        // ADR 0064, point 2: an optional check skipped for want of a command says that no tests ran.
        StageSentences.ResultNote(new StageRow("skipped:9", StageKind.Skipped, "check", "check", 2, 1, StageMark.Skipped, "skipped, no command", Note: "No check command; no tests ran."))
            .ShouldBe("No check command; no tests ran.");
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

    [Fact]
    public void The_stages_key_is_ctrl_shift_g_and_command_shift_g_on_macos()
    {
        // DQ-188: Ctrl+Shift+G, ⌘⇧G on macOS: Shift on every platform, not only where Primary is Ctrl.
        ThreadViewModel.StagesChord.ShouldBe(StagesChord);
    }

    [Fact]
    public async Task The_highlight_is_drawn_only_while_the_list_has_focus()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            await OpenReviewerAsync(harness, thread);
            harness.Ui.Run(() => thread.Stages.Keys(new KeyChord(KeyModifiers.None, KeyboardStop.Down)));
            harness.Ui.Run(() => thread.Stages.Entries.OfType<StageRowEntry>().Count(row => row.ShowsHighlight)).ShouldBe(0);

            harness.Ui.Post(() => thread.Stages.IsListFocused = true);

            harness.Ui.Run(() => thread.Stages.Entries.OfType<StageRowEntry>().Where(row => row.ShowsHighlight).Select(row => row.Key).ToList())
                .ShouldBe(["s20"]);
        }
    }

    [Fact]
    public async Task Moving_the_highlight_says_the_rows_name()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            await OpenReviewerAsync(harness, thread);
            List<string> said = [];
            harness.Ui.Post(() => thread.Stages.Announced += said.Add);

            harness.Ui.Run(() => thread.Stages.Keys(new KeyChord(KeyModifiers.None, KeyboardStop.Down)));

            said.ShouldBe(["Developer, step 2, round 2, done, diff"]);
        }
    }

    [Fact]
    public async Task A_later_value_of_the_same_row_keeps_the_rows_drawn_and_adds_the_new_ones()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            StageDetailViewModel detail = await OpenReviewerAsync(harness, thread);
            (TranscriptRow first, TranscriptRow second, TranscriptRow message) = harness.Ui.Run(() => (detail.ToolRows[0], detail.ToolRows[1], detail.ConversationRows[0]));

            StageDetail later = Fixtures.ReviewerRoundOne with
            {
                ToolCalls = [.. Fixtures.ReviewerRoundOne.ToolCalls, new ToolCallItem(12, "Read", ToolKind.File, "test/providers/", ToolCallStatus.Succeeded, null)],

                // Each value is a fresh projection: the same message in new lists.
                Conversation = [.. Fixtures.ReviewerRoundOne.Conversation.OfType<AgentMessageItem>().Select(message =>
                    message with { Blocks = [.. message.Blocks.Select(block => block with { Spans = [.. block.Spans] })] })],
            };
            List<int> invalidated = [];
            harness.Ui.Post(() => detail.ToolRows.Invalidated += invalidated.Add);
            harness.World.Stages.PublishDetail(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, later);
            await harness.Ui.Until(() => detail.ToolRows.Count == 3);

            // Grep was the group's last row and is now its middle: its height changes, so the list measures it again.
            // The row added after it is new and is measured anyway; Read, still first, is left alone.
            harness.Ui.Run(() => invalidated.ToList()).ShouldBe([1]);

            harness.Ui.Run(() => (ReferenceEquals(detail.ToolRows[0], first), ReferenceEquals(detail.ToolRows[1], second), ReferenceEquals(detail.ConversationRows[0], message)))
                .ShouldBe((true, true, true));
            harness.Ui.Run(() => detail.ToolRows.Rows.OfType<ToolCallRow>().Select(row => row.Position).ToList())
                .ShouldBe([GroupPosition.First, GroupPosition.Middle, GroupPosition.Last]);
        }
    }

    [Fact]
    public async Task A_later_value_says_once_that_the_detail_changed()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            StageDetailViewModel detail = await OpenReviewerAsync(harness, thread);
            int updates = 0;
            harness.Ui.Post(() => detail.Updated += () => updates++);

            harness.World.Stages.PublishDetail(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, Fixtures.ReviewerRoundOne with { Next = null });
            await harness.Ui.Until(() => !detail.HasNext);

            harness.Ui.Run(() => updates).ShouldBe(1);
        }
    }

    [Fact]
    public async Task Disposing_the_thread_lets_go_of_its_stages_and_the_opened_rows_detail()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        {
            await OpenReviewerAsync(harness, thread);
            await harness.World.Stages.StagesReadersBecome(Fixtures.MainThread, 1);
            await harness.World.Stages.DetailReadersBecome(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, 1);

            harness.Ui.Post(thread.Dispose);

            await harness.World.Stages.StagesReadersBecome(Fixtures.MainThread, 0);
            await harness.World.Stages.DetailReadersBecome(Fixtures.MainThread, Fixtures.ReviewerRoundOneKey, 0);
        }
    }

    [Fact]
    public async Task The_key_and_the_menu_move_focus_into_the_list_and_going_back_by_key_returns_it_to_the_composer()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync(Fixtures.StripView, withDetail: false);
        using (harness)
        using (thread)
        {
            List<StagesFocus> moves = [];
            harness.Ui.Post(() => thread.StagesFocusMoves += moves.Add);

            harness.Ui.Run(() => harness.Keyboard.Press(StagesChord));
            harness.Ui.Run(() => harness.Keyboard.Press(new KeyChord(KeyModifiers.None, KeyNames.Escape)));
            harness.Ui.Post(() => thread.MoreMenu.Single(item => item.Text == "Stages").Command.Execute(null));
            harness.Ui.Run(() => harness.Keyboard.Press(StagesChord));

            moves.ShouldBe([StagesFocus.List, StagesFocus.Composer, StagesFocus.List, StagesFocus.Composer]);
        }
    }

    [Fact]
    public async Task A_pill_or_the_switch_opens_stages_without_moving_focus()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync(Fixtures.StripView, withDetail: false);
        using (harness)
        using (thread)
        {
            List<StagesFocus> moves = [];
            harness.Ui.Post(() => thread.StagesFocusMoves += moves.Add);

            harness.Ui.Post(() => thread.Strip.Pills[0].OpenCommand.Execute(null));
            harness.Ui.Post(() => thread.Strip.ShowConversationCommand.Execute(null));
            harness.Ui.Post(() => thread.Strip.ShowStagesCommand.Execute(null));

            harness.Ui.Run(() => (thread.IsStagesOpen, moves.Count)).ShouldBe((true, 0));
        }
    }

    [Fact]
    public async Task Opening_changes_from_the_header_with_stages_open_goes_back_to_the_conversation_first()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

            harness.Ui.Run(() => (thread.IsStagesOpen, thread.IsChangesOpen)).ShouldBe((false, true));
        }
    }

    [Fact]
    public async Task The_events_key_with_stages_open_goes_back_to_the_conversation_and_opens_events()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => harness.Keyboard.Press(ThreadViewModel.EventsChord)).ShouldBeTrue();

            harness.Ui.Run(() => (thread.IsStagesOpen, thread.IsEventsOpen)).ShouldBe((false, true));
        }
    }

    [Fact]
    public async Task A_gates_result_shows_its_decision_and_feedback_and_says_it_takes_no_message()
    {
        StageRow gate = new("g1", StageKind.Gate, "sign_off", "Sign-off", 2, null, StageMark.Done, "approved");
        StageDetail detail = new(gate, new ReturnedItem(20,
        [
            new ReturnedField("decision", ReturnedValueKind.Status, ["approved"], ReturnedMeaning.Ok),
            new ReturnedField("feedback", ReturnedValueKind.Text, ["Go ahead."]),
        ], "{\n  \"decision\": \"approved\",\n  \"feedback\": \"Go ahead.\"\n}"), null, [], [], null);
        StageDetailViewModel shown = await OpenDetailAsync(gate, detail);

        shown.Fields.Select(field => field.Name).ToList().ShouldBe(["decision", "feedback"]);
        (shown.StepText, shown.HasNoGiven, shown.GivenNothing).ShouldBe(
            ("STEP 2", true, "Saffron runs this step itself, so it doesn't take a message."));
    }

    [Fact]
    public async Task A_run_steps_result_shows_its_exit_code_summary_and_output()
    {
        StageRow run = new("r1", StageKind.Run, "check", "Check", 3, null, StageMark.Done, "exit 0");
        StageDetail detail = new(run, new ReturnedItem(21,
        [
            new ReturnedField("exit_code", ReturnedValueKind.Value, ["0"]),
            new ReturnedField("summary", ReturnedValueKind.Text, ["All 12 tests passed."]),
            new ReturnedField("output", ReturnedValueKind.Text, ["ok 12"]),
        ], "{\n  \"exit_code\": 0\n}"), null, [], [], null);
        StageDetailViewModel shown = await OpenDetailAsync(run, detail);

        shown.Fields.Select(field => field.Name).ToList().ShouldBe(["exit_code", "summary", "output"]);
        (shown.Name, shown.HasJson, shown.HasNoGiven).ShouldBe(("Check", true, true));
    }

    [Fact]
    public async Task A_run_steps_json_beside_its_fields_draws_its_output_as_lines()
    {
        // Feature 0022, AC-8: the Result tab has no toggle back to the fields, so a string with line ends reads as its lines.
        StageRow run = new("r1", StageKind.Run, "check", "Check", 3, null, StageMark.Done, "exit 1");
        StageDetail detail = new(run, new ReturnedItem(21,
            [new ReturnedField("output", ReturnedValueKind.Text, ["Build", "Failed: 1"])],
            "{\n  \"output\": \"Build\\nFailed: 1\\n\"\n}",
            "{\n  \"output\":\n    Build\n    Failed: 1\n}"), null, [], [], null);

        StageDetailViewModel shown = await OpenDetailAsync(run, detail);

        shown.Json.ShouldBe("{\n  \"output\":\n    Build\n    Failed: 1\n}");
    }

    [Fact]
    public void A_command_row_opened_in_the_tool_calls_tab_is_measured_again()
    {
        // Feature 0022, AC-3: the tab draws the transcript's rows, and an opened command row is taller.
        StageRow run = new("a1", StageKind.Agent, "developer", "Developer", 2, null, StageMark.Working, null);
        ToolCallItem call = new(5, "run", ToolKind.Command, "dotnet test", ToolCallStatus.Running, null);
        StageDetailViewModel shown = new(new StageDetail(run, null, null, [call], [], null), item => [new ToolCallRow((ToolCallItem)item, GroupPosition.Only)]);
        List<int> invalidated = [];
        shown.ToolRows.Invalidated += invalidated.Add;

        ((ToolCallRow)shown.ToolRows[0]).ToggleCommand.Execute(null);

        invalidated.ShouldContain(0);
    }

    /// <summary>A message with no row yet has nothing to be found by. Here every value brings all the items, so it needs none (the transcript's gap isn't here).</summary>
    [Fact]
    public void A_message_that_had_no_row_shows_the_text_it_completes_with()
    {
        StageRow run = new("a1", StageKind.Agent, "developer", "Developer", 2, null, StageMark.Working, null);
        AgentMessageItem empty = new(5, [], IsStreaming: true, WasInterrupted: false);
        ToolCallItem call = new(6, "Read", ToolKind.File, "a.txt", ToolCallStatus.Running, null);
        StageDetailViewModel shown = new(new StageDetail(run, null, null, [], [empty, call], null), item => item is AgentMessageItem message
            ? message.Blocks.Select((block, index) => new AgentBlockRow(message.Seq, index, block))
            : [new ToolCallRow((ToolCallItem)item, GroupPosition.Only)]);
        shown.ConversationRows.Count.ShouldBe(1);

        shown.Update(new StageDetail(run, null, null, [], [empty with { Blocks = [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("All of it")])], IsStreaming = false }, call], null));

        shown.ConversationRows.Rows.Select(row => row.Seq).ShouldBe([5, 6]);
    }

    private static async Task<StageDetailViewModel> OpenDetailAsync(StageRow row, StageDetail detail)
    {
        StagesView view = Fixtures.RunViewStages with { Sections = [new StageSection(StageSectionKind.Steps, null, [], null, [row])] };
        (Harness harness, ThreadViewModel thread) = await OpenAsync(view, withDetail: false);
        using (harness)
        using (thread)
        {
            harness.World.Stages.PublishDetail(Fixtures.MainThread, row.Key, detail);
            harness.Ui.Post(() => thread.OpenStages(row.Key));
            await harness.Ui.Until(() => thread.Stages.Detail is not null);
            return harness.Ui.Run(() => thread.Stages.Detail!);
        }
    }

    /// <summary>Feature 0050, AC-7 and AC-9: the mark of a step that ended against its workflow, and what a screen reader hears.</summary>
    [Theory]
    [InlineData(StageMark.Against, "changes requested", StatusMarkKind.Stopped, "Reviewer, round 1: changes requested")]
    [InlineData(StageMark.Warned, "says it failed", StatusMarkKind.Caution, "Reviewer, round 1: says it failed")]
    [InlineData(StageMark.Against, null, StatusMarkKind.Stopped, "Reviewer, round 1: done, its loop's condition isn't met")]
    [InlineData(StageMark.Done, "approved", StatusMarkKind.Done, "Reviewer, round 1: approved")]
    public void A_pill_says_the_round_and_the_word_its_step_ended_with(StageMark mark, string? word, StatusMarkKind drawn, string name)
    {
        StripPillViewModel pill = new(new StripPill("review", StageKind.Agent, "Reviewer", mark, IsCurrent: false, "s12", Word: word, Round: 1), hasRuleBefore: true, _ => { });

        (pill.Mark, pill.Label, pill.AccessibleName, pill.Tooltip).ShouldBe((drawn, "Reviewer", name, name));
    }

    [Fact]
    public async Task The_reviewer_row_that_asked_for_changes_is_drawn_with_the_cross_in_the_list()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.OpenStages(null));

            harness.Ui.Run(() => thread.Stages.Entries.OfType<StageRowEntry>().Single(row => row.Key == Fixtures.ReviewerRoundOneKey).Mark)
                .ShouldBe(StatusMarkKind.Stopped);
        }
    }

    [Fact]
    public async Task The_changes_button_with_the_panel_open_behind_stages_goes_back_with_the_panel_still_open()
    {
        (Harness harness, ThreadViewModel thread) = await OpenAsync();
        using (harness)
        using (thread)
        {
            harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
            harness.Ui.Post(() => thread.OpenStages(null));
            harness.Ui.Run(() => (thread.IsStagesOpen, thread.IsChangesOpen)).ShouldBe((true, true));

            harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

            harness.Ui.Run(() => (thread.IsStagesOpen, thread.IsChangesOpen)).ShouldBe((false, true));
        }
    }
}
