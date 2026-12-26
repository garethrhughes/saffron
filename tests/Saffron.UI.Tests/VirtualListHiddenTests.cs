using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Rows that come while the list is hidden (the terminal drawer maximised over the transcript, feature 0044; Stages open): GTK measures what is in a hidden view
/// wrongly, and a height once measured is kept, so an approval card was drawn 1 px high and could not be answered. Found by check-terminal-engine.sh.
/// </summary>
public sealed class VirtualListHiddenTests
{
    private const double High = 60;

    // As GTK does: a view in a hidden list measures as next to nothing.
    private const double WhenHidden = 1;

    private readonly VirtualRows<string> _rows = new();
    private readonly VirtualList _list;

    // MAUI tells the platform of a change after it has raised it: in OnPropertyChanged the platform's view is still hidden, and the GTK backend's
    // dispatcher runs what is posted there at once. The platform then arranges what it shows, at the size it had.
    private bool _isShownByPlatform = true;
    private View? _hidden;

    public VirtualListHiddenTests()
    {
        _rows.Reset(["one", "two"]);
        _list = new VirtualList { RowEstimate = High, Overscan = 0, Post = static action => action() };
        _list.RowTemplate = new Rows(() => _isShownByPlatform);
        _list.Source = _rows;
        Arrange();
        _list.Extent.ShouldBe(2 * High);
    }

    // Settings hides the whole workspace: what the list is in, and not the list.
    public static TheoryData<int> Hidden => [0, 1, 2];

    [Theory]
    [MemberData(nameof(Hidden))]
    public void A_row_that_comes_while_the_list_is_hidden_has_its_height_when_the_list_is_shown(int hidden)
    {
        HideIn(hidden);
        _rows.Add("three");
        Show();

        _list.Extent.ShouldBe(3 * High);
        _list.IsRealised(2).ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(Hidden))]
    public void A_row_that_changes_while_the_list_is_hidden_has_its_height_when_the_list_is_shown(int hidden)
    {
        HideIn(hidden);
        _rows.Invalidate(1);
        Show();

        _list.Extent.ShouldBe(2 * High);
    }

    [Theory]
    [MemberData(nameof(Hidden))]
    public void Nothing_is_measured_while_the_list_is_hidden_nor_again_for_being_shown(int hidden)
    {
        int before = _list.MeasureCount;

        HideIn(hidden);
        _rows.Add("three");
        _list.MeasureCount.ShouldBe(before);
        Show();

        _list.MeasureCount.ShouldBe(before + 1);
    }

    [Theory]
    [MemberData(nameof(Hidden))]
    public void Rows_that_come_and_go_while_the_list_is_hidden_leave_the_ones_there_are_when_it_is_shown(int hidden)
    {
        HideIn(hidden);
        _rows.RemoveRange(0, 1);
        _rows.InsertRange(0, ["new", "newer"]);
        Show();

        _list.Extent.ShouldBe(3 * High);
        _list.RealisedCount.ShouldBe(3);
        Enumerable.Range(0, 3).Select(index => _list.RealisedViewAt(index)!.BindingContext).ShouldBe(["new", "newer", "two"]);
    }

    private void Arrange() => ((IView)_list).Arrange(new Rect(0, 0, 400, 200));

    // The list, or what it is in, that many steps up; the page is made with the list in it already.
    private void HideIn(int hidden)
    {
        Grid page = new() { Children = { new Grid { Children = { _list } } } };
        _hidden = hidden switch { 0 => _list, 1 => (View)_list.Parent, _ => page };
        _hidden.IsVisible = false;
        _isShownByPlatform = false;
        Arrange();
    }

    private void Show()
    {
        _hidden!.IsVisible = true;
        _isShownByPlatform = true;
        Arrange();
    }

    private sealed class Rows(Func<bool> isShown) : IVirtualRowTemplate
    {
        public object KeyOf(object row) => "row";

        public View Create(object key) => new Row(isShown);
    }

    private sealed class Row(Func<bool> isShown) : ContentView
    {
        protected override Size MeasureOverride(double widthConstraint, double heightConstraint) => new(widthConstraint, isShown() ? High : WhenHidden);
    }
}
