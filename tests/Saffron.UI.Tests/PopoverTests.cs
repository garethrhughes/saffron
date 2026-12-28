using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The popover list every chevron chip opens (DQ-48, DQ-61): its rows, the filter and where it sits.</summary>
public sealed class PopoverListTests
{
    private static PopoverItem Option(string label, bool pinned = false) => PopoverItem.Option(label, new RelayCommand(() => { }), isPinned: pinned);

    private static IEnumerable<PopoverItem> Options(int count) => Enumerable.Range(1, count).Select(index => Option($"branch-{index}"));

    [Fact]
    public void A_list_of_eight_has_no_filter_and_a_ninth_choice_adds_one()
    {
        PopoverList list = new();

        list.Show("Base branch", Options(8));
        list.ShowsFilter.ShouldBeFalse();
        list.Show("Base branch", Options(9));

        list.ShowsFilter.ShouldBeTrue();
    }

    [Fact]
    public void A_list_can_ask_for_its_filter_whatever_its_length()
    {
        PopoverList list = new();

        list.Show("Base branch", Options(2), alwaysFilter: true);

        list.ShowsFilter.ShouldBeTrue();
    }

    [Fact]
    public void The_filter_keeps_matching_choices_ignoring_case_and_the_sections_that_still_have_one()
    {
        PopoverList list = new();
        list.Show("Base branch", [PopoverItem.Section("Local"), Option("main"), Option("feature/stream-cancel"), PopoverItem.Section("Remote"), Option("origin/main")], alwaysFilter: true);

        list.FilterText = "FEAT";

        list.Shown.Select(item => item.Label).ShouldBe(["Local", "feature/stream-cancel"]);
    }

    /// <summary>What holds for some of the choices is drawn once under them, and doesn't go while one of them is there (feature 0047, DQ-332).</summary>
    [Theory]
    [InlineData("build", true)]
    [InlineData("test", true)]
    [InlineData("reader", false)]
    public void A_note_about_choices_stays_while_one_of_them_does(string filter, bool stays)
    {
        PopoverList list = new();
        PopoverItem[] items =
        [
            Option("reader"), PopoverItem.Section("Archive"), PopoverItem.Option("builder", new RelayCommand(() => { }), said: "Asks you."),
            PopoverItem.Section("website"), PopoverItem.Option("tester", new RelayCommand(() => { }), said: "Asks you."), PopoverItem.Note("Asks you."),
        ];
        list.Show("Agents", items, alwaysFilter: true);

        list.FilterText = filter;

        list.Shown.Any(item => item.Label == "Asks you.").ShouldBe(stays);
        list.Shown.Single(item => item.Command is not null).AccessibleName.EndsWith("Asks you.", StringComparison.Ordinal).ShouldBe(stays);
    }

    [Fact]
    public void A_pinned_choice_stays_while_filtering_and_separators_go()
    {
        PopoverList list = new();
        list.Show("Projects", [Option("saffron"), Option("fragile"), PopoverItem.Separator(), Option("Open folder…", pinned: true)], alwaysFilter: true);

        list.FilterText = "saff";

        list.Shown.Select(item => item.Label).ShouldBe(["saffron", "Open folder…"]);
    }

    [Fact]
    public void Clearing_the_filter_shows_every_row_again()
    {
        PopoverList list = new();
        list.Show("Projects", [Option("saffron"), PopoverItem.Separator(), Option("fragile")], alwaysFilter: true);
        list.FilterText = "frag";

        list.FilterText = string.Empty;

        list.Shown.Count.ShouldBe(3);
    }

    [Fact]
    public void Showing_a_new_list_clears_the_last_filter()
    {
        PopoverList list = new();
        list.Show("Projects", [Option("saffron"), Option("fragile")], alwaysFilter: true);
        list.FilterText = "frag";

        list.Show("Base branch", [Option("main"), Option("develop")], alwaysFilter: true);

        (list.FilterText, list.Shown.Count, list.Title).ShouldBe((string.Empty, 2, "Base branch"));
    }

    [Fact]
    public void A_choice_reads_its_label_current_state_and_second_line()
    {
        PopoverItem item = PopoverItem.Option("My checkout", new RelayCommand(() => { }), isCurrent: true, detail: "Edits your files directly.", detailIsWarning: true);

        item.AccessibleName.ShouldBe("My checkout, current. Edits your files directly.");
    }
}

/// <summary>The scroll view's height for the rows' measured height (feature 0030).</summary>
public sealed class PopoverScrollHeightTests
{
    [Fact]
    public void Rows_shorter_than_the_cap_get_their_own_height()
    {
        Popover.ScrollHeight(120, showsFilter: false).ShouldBe(120);
    }

    [Fact]
    public void Rows_taller_than_the_cap_are_capped_and_scroll()
    {
        Popover.ScrollHeight(5000, showsFilter: false).ShouldBe(Saffron.UI.Design.Metrics.Popover.ListMaxHeight);
    }

    [Fact]
    public void A_filter_takes_its_block_off_the_cap()
    {
        Popover.ScrollHeight(5000, showsFilter: true)
            .ShouldBe(Saffron.UI.Design.Metrics.Popover.ListMaxHeight - Saffron.UI.Design.Metrics.Popover.FilterBlockHeight);
    }

    [Fact]
    public void No_rows_leave_the_height_at_its_default()
    {
        Popover.ScrollHeight(0, showsFilter: false).ShouldBe(-1);
    }
}

/// <summary>Where the popover's surface sits beside its anchor (DQ-61): it never moves what is under it.</summary>
public sealed class PopoverPlacementTests
{
    [Fact]
    public void Above_puts_the_bottom_edge_a_gap_over_the_anchor_and_the_left_edge_on_its_left()
    {
        PopoverPosition position = PopoverPosition.Compute(new Rect(100, 500, 80, 26), new Size(900, 600), PopoverSide.Above, gap: 6);

        position.ShouldBe(new PopoverPosition(new Thickness(100, 0, 0, 106), LayoutOptions.End));
    }

    [Fact]
    public void Below_puts_the_top_edge_a_gap_under_the_anchor()
    {
        PopoverPosition position = PopoverPosition.Compute(new Rect(100, 40, 80, 26), new Size(900, 600), PopoverSide.Below, gap: 4);

        position.ShouldBe(new PopoverPosition(new Thickness(100, 70, 0, 0), LayoutOptions.Start));
    }

    /// <summary>Feature 0046: Settings' list of models opens from a button at the page's right, in a window of 960.</summary>
    [Theory]
    [InlineData(400, 340, 400)]
    [InlineData(480, 340, 220)]
    [InlineData(480, 800, 0)]
    public void A_list_without_room_to_its_right_ends_where_its_anchor_does(double anchorLeft, double width, double left)
    {
        PopoverPosition position = PopoverPosition.Compute(new Rect(anchorLeft, 40, 80, 26), new Size(740, 600), PopoverSide.Below, gap: 4, width);

        position.Margin.Left.ShouldBe(left);
    }

    [Fact]
    public void An_anchor_outside_the_host_is_clamped_inside_it()
    {
        PopoverPosition position = PopoverPosition.Compute(new Rect(-20, 700, 80, 26), new Size(900, 600), PopoverSide.Above, gap: 6);

        position.Margin.ShouldBe(new Thickness(0, 0, 0, 0));
    }
}
