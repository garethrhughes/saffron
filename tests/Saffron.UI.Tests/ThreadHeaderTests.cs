using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The thread header as the designer answered it on 2026-12-07 (frame ThreadHeader; DQ-80, DQ-72, Diff or Changes): no
/// path and no key caps, the Changes button with its not-recorded dot, what gives way as the header narrows, and the
/// ⋯ menu that takes what no longer fits.
/// </summary>
public sealed class ThreadHeaderTests
{
    private static readonly KeyChord ChangesChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "D");
    private static readonly KeyChord EventsChord = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "E");

    // The 1136 px header of the frame with everything shown: the title, the worktree chip, Working, Pause, Changes, ⋯.
    private static readonly HeaderWidths Wide = new(Title: 340, Chip: 205, ChipIcon: 24, Activity: 63, ActivityDot: 7, Pause: 63.5, Changes: 75.5, ChangesIcon: 33, More: 30);

    private static async Task<ThreadViewModel> OpenAsync(Harness harness)
    {
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0);
        return thread;
    }

    [Theory]
    [InlineData("saffron/add-a-cancel-test-for-the-3fa2c1", "saffron/add-a-…-3fa2c1")]
    [InlineData("feat/provider-interface", "feat/provider-interface")]
    [InlineData("exactly-twenty-four-char", "exactly-twenty-four-char")]
    [InlineData("averyveryverylongbranchnamewithnoseparators", "averyveryverylong…rators")]
    public void A_branch_is_cut_in_the_middle_to_24_characters_keeping_its_start_and_its_id(string branch, string shown)
    {
        PlaceSentences.CutBranch(branch).ShouldBe(shown);
    }

    [Fact]
    public async Task The_worktree_chip_has_the_cut_branch_then_worktree_and_the_path_is_in_its_tooltip()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadInWorktree)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Run(() => (thread.LocationChipText, thread.LocationChipSuffix, thread.HasLocationChipSuffix)).ShouldBe(("feat/provider-interface", "· worktree", true));
        harness.Ui.Run(() => thread.LocationChipTooltip).ShouldBe("feat/provider-interface · worktree, from main\n~/Documents/saffron");
    }

    [Fact]
    public async Task The_changes_button_is_called_changes()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Run(() => (thread.ChangesButtonText, thread.ChangesButtonName)).ShouldBe(("Changes", "Changes"));
    }

    /// <summary>DQ-92: the tooltip's second part is the keys as the menus spell them, with no parentheses.</summary>
    [Fact]
    public async Task The_changes_buttons_keys_are_its_tooltips_second_part()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Run(() => thread.ChangesKeys).ShouldBe(harness.Keyboard.Describe(ChangesChord));
    }

    [Fact]
    public async Task Changes_that_werent_recorded_put_the_warn_dot_on_the_button_until_a_later_turn_is_recorded()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.World.Threads.Publish(Fixtures.MainThread, new ChangesRecordingChanged(NotRecorded: true));
        await harness.Ui.Until(() => thread.ChangesNotRecorded);
        harness.Ui.Run(() => thread.ChangesButtonName).ShouldBe("Changes, some changes weren't recorded");

        harness.World.Threads.Publish(Fixtures.MainThread, new ChangesRecordingChanged(NotRecorded: false));
        await harness.Ui.Until(() => !thread.ChangesNotRecorded);
        harness.Ui.Run(() => thread.ChangesButtonName).ShouldBe("Changes");
    }

    [Fact]
    public void With_room_for_everything_nothing_gives_way()
    {
        ThreadHeaderFit.Choose(Wide, 1136 - 40).ShouldBe(new HeaderFitResult(HeaderFit.Full, 340));
    }

    [Fact]
    public void First_the_title_is_cut_at_its_end()
    {
        // Every other part with its gaps: 205 + 63 + 8 + 63.5 + 75.5 + 30 + 6 gaps of 12 = 517.
        ThreadHeaderFit.Choose(Wide, 760 - 40).ShouldBe(new HeaderFitResult(HeaderFit.TitleCut, 720 - 517));
    }

    [Fact]
    public void Below_120_px_of_title_the_chip_becomes_its_icon_and_working_its_dot()
    {
        // The parts at the second step: 24 + 7 + 8 + 63.5 + 75.5 + 30 + 6 gaps of 12 = 280.
        ThreadHeaderFit.Choose(Wide, 600 - 40).ShouldBe(new HeaderFitResult(HeaderFit.Compact, 560 - 280));
    }

    /// <summary>Feature 0044, AC-1: Terminal takes its room in the row, and leaves it for the ⋯ menu before Changes gives way.</summary>
    [Fact]
    public void Terminal_leaves_the_row_when_the_chip_becomes_its_icon()
    {
        HeaderWidths withTerminal = Wide with { Terminal = 73.5 };

        // As above, with 73.5 and its gap: 602.5.
        ThreadHeaderFit.Choose(withTerminal, 760).ShouldBe(new HeaderFitResult(HeaderFit.TitleCut, 760 - 602.5));
        ThreadHeaderFit.Choose(withTerminal, 700).ShouldBe(new HeaderFitResult(HeaderFit.Compact, 340));
    }

    [Fact]
    public void Last_changes_becomes_the_panel_icon()
    {
        // The parts at the last step: 24 + 7 + 8 + 63.5 + 33 + 30 + 6 gaps of 12 = 237.5; the title takes what is left.
        ThreadHeaderFit.Choose(Wide, 400 - 40).ShouldBe(new HeaderFitResult(HeaderFit.ChangesIcon, 360 - 237.5));
    }

    [Fact]
    public void Absent_parts_take_no_gap()
    {
        HeaderWidths done = Wide with { Activity = 0, ActivityDot = 0, Pause = 0 };

        // 340 + 205 + 8 + 75.5 + 30 and 4 gaps of 12 = 706.5.
        ThreadHeaderFit.Choose(done, 706.5).Fit.ShouldBe(HeaderFit.Full);
        ThreadHeaderFit.Choose(done, 706).Fit.ShouldBe(HeaderFit.TitleCut);
    }

    [Fact]
    public void A_short_title_is_never_widened_to_120()
    {
        HeaderWidths shortTitle = Wide with { Title = 80 };

        ThreadHeaderFit.Choose(shortTitle, 560).ShouldBe(new HeaderFitResult(HeaderFit.Compact, 80));
    }

    [Theory]
    [InlineData(HeaderFit.Full)]
    [InlineData(HeaderFit.TitleCut)]
    [InlineData(HeaderFit.Compact)]
    [InlineData(HeaderFit.ChangesIcon)]
    public async Task The_more_menu_holds_events_above_a_line_and_delete_thread_at_every_width(HeaderFit fit)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Post(() => thread.HeaderFit = fit);

        harness.Ui.Run(() => thread.MoreMenu.Select(item => (item.Text, item.KeyCap, item.StartsGroup)).ToList()).ShouldBe(
        [
            .. fit >= HeaderFit.Compact ? [("Terminal", harness.Keyboard.Describe(ThreadViewModel.TerminalChord), false)] : Array.Empty<(string, string?, bool)>(),
            ("Events", harness.Keyboard.Describe(EventsChord), false),
            ("Delete thread…", harness.Keyboard.Describe(ThreadViewModel.DeleteChord), true),
        ]);
    }

    [Fact]
    public async Task Events_in_the_more_menu_takes_the_list_icon_not_the_scratchpads_page()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Run(() => thread.MoreMenu[0].IconData).ShouldBe(IconPaths.List);
    }

    [Fact]
    public async Task Events_in_the_more_menu_opens_the_panel_on_events_and_closes_the_menu()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        harness.Ui.Post(() => thread.HeaderFit = HeaderFit.ChangesIcon);
        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

        harness.Ui.Post(() => thread.MoreMenu.Single(item => item.Text == "Events").Command.Execute(null));

        harness.Ui.Run(() => (thread.IsMoreMenuOpen, thread.IsEventsOpen)).ShouldBe((false, true));
    }

    [Fact]
    public async Task Events_in_the_more_menu_leaves_the_panel_open_when_it_already_shows_events()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));
        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

        harness.Ui.Post(() => thread.MoreMenu[0].Command.Execute(null));

        harness.Ui.Run(() => thread.IsEventsOpen).ShouldBeTrue();
    }

    [Fact]
    public async Task Events_in_the_more_menu_switches_an_open_changes_panel_to_events()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

        harness.Ui.Post(() => thread.MoreMenu[0].Command.Execute(null));

        harness.Ui.Run(() => (thread.IsChangesOpen, thread.IsEventsOpen)).ShouldBe((false, true));
    }

    [Fact]
    public async Task The_header_says_which_parts_are_drawn_at_each_step()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Post(() => thread.HeaderFit = HeaderFit.TitleCut);
        harness.Ui.Run(() => (thread.ShowsFullChip, thread.ShowsActivityText, thread.ShowsChangesText)).ShouldBe((true, true, true));
        harness.Ui.Post(() => thread.HeaderFit = HeaderFit.Compact);
        harness.Ui.Run(() => (thread.ShowsFullChip, thread.ShowsActivityText, thread.ShowsChangesText)).ShouldBe((false, false, true));
        harness.Ui.Post(() => thread.HeaderFit = HeaderFit.ChangesIcon);
        harness.Ui.Run(() => (thread.ShowsFullChip, thread.ShowsActivityText, thread.ShowsChangesText)).ShouldBe((false, false, false));
    }

    [Fact]
    public async Task The_panels_view_switch_names_its_buttons_apart_from_the_header_button_and_says_which_is_pressed()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        using ThreadViewModel thread = await OpenAsync(harness);

        harness.Ui.Run(() => (thread.ChangesViewName, thread.EventsViewName)).ShouldBe(("Changes view, selected", "Events view"));
        harness.Ui.Post(() => thread.ShowEventsViewCommand.Execute(null));
        harness.Ui.Run(() => (thread.ChangesViewName, thread.EventsViewName)).ShouldBe(("Changes view", "Events view, selected"));
    }

    [Theory]
    [InlineData(1440, 420, 420, false)]
    [InlineData(1180, 420, 420, false)]
    [InlineData(1179, 420, 420, true)]
    [InlineData(960, 420, 420, true)]
    [InlineData(1440, 300, 360, false)]
    [InlineData(1440, 700, 640, false)]
    public void The_right_panel_is_360_to_640_wide_and_overlays_the_thread_under_1180(double window, double asked, double width, bool overlays)
    {
        Metrics.DiffPanel.Place(window, asked).ShouldBe(new RightPanelPlacement(width, overlays));
    }

    [Theory]
    [InlineData(1440, 1136, 640, 640, false)]
    [InlineData(1180, 876, 640, 420, false)]
    [InlineData(1180, 1124, 640, 640, false)]
    [InlineData(1240, 936, 500, 480, false)]
    [InlineData(1179, 875, 640, 420, true)]
    [InlineData(1179, 875, 360, 420, true)]
    public void The_panel_leaves_the_thread_its_least_width_and_over_it_has_its_own(double window, double area, double asked, double width, bool overlays)
    {
        // Feature 0050, AC-5: beside the thread, the panel is what the user chose, and gives way before the thread's 456 do; over it, it is as it was.
        Metrics.DiffPanel.Place(window, asked, area).ShouldBe(new RightPanelPlacement(width, overlays));
    }
}
