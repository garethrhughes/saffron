using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0030: a popover's scroll view follows its rows' height once they are laid out, however the rows arrive.</summary>
public sealed class PopoverHeightTests
{
    private const double HostWidth = 400;
    private const double HostHeight = 700;

    // The popover's XAML resolves its text styles when it is built, so the application carries them, as the app does.
    static PopoverHeightTests() => Prepare();

    // Test classes run side by side, and the application is one for them all.
    private static readonly Lock Preparing = new();

    internal static void Prepare()
    {
        lock (Preparing)
        {
            Application app = Application.Current ?? new Application();
            if (!app.Resources.ContainsKey(TextStyles.Field))
            {
                Themes.Apply(app.Resources, SaffronPalette.Dark);
                TextStyles.AddTo(app.Resources, TextRendering.Standard);
            }
        }
    }

    private readonly Popover _popover = new();
    private readonly Grid _host = new();
    private readonly PopoverList _list = new();

    public PopoverHeightTests()
    {
        Themes.Apply(_host.Resources, SaffronPalette.Dark);
        TextStyles.AddTo(_host.Resources, TextRendering.Standard);
        _host.Children.Add(_popover);
        _popover.List = _list;
        LaidOut.Attach(_host);
    }

    private ScrollView Scroll => (ScrollView)_popover.FindByName("Scroll");

    private VerticalStackLayout Rows => (VerticalStackLayout)_popover.FindByName("Rows");

    private static PopoverItem Option(string label) => PopoverItem.Option(label, new RelayCommand(() => { }));

    private static IEnumerable<PopoverItem> Options(int count) => Enumerable.Range(1, count).Select(index => Option($"agent-{index}"));

    private void Open() => _popover.IsOpen = true;

    /// <summary>DQ-208: the reason is the one line that matters, so it is at full strength after the triangle, and only the name and the count are quiet.</summary>
    [Fact]
    public void A_row_that_cannot_be_chosen_draws_its_reason_at_full_strength_and_its_name_quietly()
    {
        _list.Show("Agents and workflows",
        [
            PopoverItem.Workflow("Build", new RelayCommand(() => { }), isCurrent: false, detail: "developer", steps: "1 step", unavailable: null),
            PopoverItem.Workflow("Tidy up", new RelayCommand(() => { }), isCurrent: false, detail: string.Empty, steps: "2 steps", unavailable: "It has no agent step."),
        ]);
        Open();
        LayOut();

        Look("Build").ShouldBe((Ink("TitleInk"), 1));
        Look("developer").ShouldBe((Ink("TextSecondary"), 1));
        Look("Tidy up").ShouldBe((Ink("TextSecondary"), 1));
        Look("It has no agent step.").ShouldBe((Ink("TextPrimary"), 1));
        Look("2 steps").ShouldBe((Ink("TextSecondary"), 1));
        Triangle("developer").IsVisible.ShouldBeFalse();
        Triangle("It has no agent step.").IsVisible.ShouldBeTrue();

        Color Ink(string role) => (Color)_host.Resources["Color." + role];
        Label Words(string text) => ((IVisualTreeElement)Rows).GetVisualTreeDescendants().OfType<Label>().Single(label => label.Text == text);
        Microsoft.Maui.Controls.Shapes.Path Triangle(string text) => ((Grid)Words(text).Parent).Children.OfType<Microsoft.Maui.Controls.Shapes.Path>().Single();
        (Color, double) Look(string text)
        {
            Label label = Words(text);
            double opacity = 1;
            for (Element? at = label; at is VisualElement element && !ReferenceEquals(at, _host); at = at.Parent)
            {
                opacity *= element.Opacity;
            }

            return (label.TextColor, opacity);
        }
    }

    // One layout pass, then the turn of the UI thread that follows it.
    private void LayOut()
    {
        LaidOut.Attach(_host);
        ((IView)_host).Measure(HostWidth, HostHeight);
        ((IView)_host).Arrange(new Rect(0, 0, HostWidth, HostHeight));
        ManualDispatch.Pump();
        LaidOut.Attach(_host);
        ((IView)_host).Measure(HostWidth, HostHeight);
        ((IView)_host).Arrange(new Rect(0, 0, HostWidth, HostHeight));
        ManualDispatch.Pump();
    }

    private double RowsHeight() => ((IView)Rows).Measure(Rows.Width > 0 ? Rows.Width : HostWidth, double.PositiveInfinity).Height;

    [Fact]
    public void A_list_filled_after_the_popover_opens_gets_its_rows_height()
    {
        Open();
        LayOut();
        _list.Show("Agents", Options(4));
        LayOut();

        Scroll.HeightRequest.ShouldBe(RowsHeight());
    }

    private const string LongDetail = "Reads, edits and runs every tool the project allows, and asks before anything it was not given leave to do.";

    private static IEnumerable<PopoverItem> WrappingOptions(int count) =>
        Enumerable.Range(1, count).Select(index => PopoverItem.Option($"agent-{index}", new RelayCommand(() => { }), detail: LongDetail));

    [Fact]
    public void An_agent_list_filled_after_it_opens_shows_all_its_wrapping_rows()
    {
        Open();
        LayOut();
        _list.Show("Agent", WrappingOptions(3), width: 280);
        LayOut();

        Scroll.HeightRequest.ShouldBe(RowsHeight());
        Scroll.HeightRequest.ShouldBeGreaterThan(3 * LaidOut.LineHeight * 2);
    }

    [Fact]
    public void Rows_measured_before_any_layout_wrap_at_the_width_of_the_list()
    {
        const double ListWidth = 280;
        double rowsWidth = ListWidth - (2 * (Metrics.Popover.Border + Metrics.Popover.Padding));
        _list.Show("Agent", WrappingOptions(3), width: ListWidth);
        Open();
        LaidOut.Attach(_host);
        ManualDispatch.Pump();

        Scroll.HeightRequest.ShouldBe(((IView)Rows).Measure(rowsWidth, double.PositiveInfinity).Height);
    }

    [Fact]
    public void Rows_first_measured_before_they_have_a_width_are_measured_again_at_their_width()
    {
        _list.Show("Agent", WrappingOptions(3), width: 280);
        Open();
        double atFallbackWidth = Scroll.HeightRequest;

        LayOut();

        Scroll.HeightRequest.ShouldBeGreaterThan(atFallbackWidth);
    }

    [Fact]
    public void A_row_added_while_open_grows_the_scroll_view()
    {
        _list.Show("Agents", Options(2));
        Open();
        LayOut();
        double before = Scroll.HeightRequest;

        _list.Shown.Add(Option("another"));
        LayOut();

        Scroll.HeightRequest.ShouldBeGreaterThan(before);
    }

    [Fact]
    public void A_row_removed_while_open_shrinks_the_scroll_view()
    {
        _list.Show("Agents", Options(3));
        Open();
        LayOut();
        double before = Scroll.HeightRequest;

        _list.Shown.RemoveAt(0);
        LayOut();

        Scroll.HeightRequest.ShouldBeLessThan(before);
    }

    [Fact]
    public void Rows_taller_than_the_cap_are_capped()
    {
        _list.Show("Agents", Options(7));
        Open();
        LayOut();

        Scroll.HeightRequest.ShouldBeLessThanOrEqualTo(Metrics.Popover.ListMaxHeight);
    }

    [Fact]
    public void Laying_out_again_does_not_change_a_height_that_fits()
    {
        _list.Show("Agents", Options(3));
        Open();
        LayOut();
        double first = Scroll.HeightRequest;

        LayOut();
        LayOut();

        Scroll.HeightRequest.ShouldBe(first);
    }
}
