using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The room between the Commit panel's header and its footer (feature 0047, round B; code review, Major 3): the strips are as high as they are until the message would have
/// too little, and scroll above that. What GTK makes of it is measured by the frames and check-commit-panel.sh.
/// </summary>
public sealed class CommitRoomTests
{
    private const double Least = Metrics.CommitPanel.BodyMinHeight;

    [Fact]
    public void The_body_keeps_the_whole_message_box() => Least.ShouldBeGreaterThanOrEqualTo(Metrics.CommitPanel.MessageBoxHeight);

    [Theory]
    [InlineData(700, 200, 200)] // room for both: the strips are whole
    [InlineData(334, 200, 200)] // to the pixel
    [InlineData(332, 375, 332 - Least)] // the fullest stop at 960 by 640: the body has its least, the strips the rest
    [InlineData(180, 375, 90)] // no room for the least: neither pushes the other out
    [InlineData(500, 0, 0)] // no strips
    public void The_strips_are_whole_until_the_message_would_have_too_little(double room, double strips, double expected) =>
        CommitRoom.StripsHeightFor(room, strips).ShouldBe(expected);

    [Fact]
    public void The_body_stands_over_the_strips_and_together_they_fill_the_room()
    {
        ManualDispatch.Begin();
        Part line = new(375);
        StripBox strips = new() { Lines = line };
        Part body = new(900);
        CommitRoom room = new() { Children = { body, strips } };

        ILayoutManager manager = room.LayoutManager;
        manager.Measure(419, 332).ShouldBe(new Size(419, 332));
        manager.ArrangeChildren(new Rect(0, 0, 419, 332));

        body.Frame.ShouldBe(new Rect(0, 0, 419, Least));
        strips.Frame.ShouldBe(new Rect(0, Least, 419, 332 - Least));

        strips.IsVisible = false;
        manager.Measure(419, 332);
        manager.ArrangeChildren(new Rect(0, 0, 419, 332));
        body.Frame.Height.ShouldBe(332);
    }

    /// <summary>GTK leaves lines behind of what is scrolled on a fraction of a pixel (gap 31), and a footer of text can be any height.</summary>
    [Fact]
    public void The_strips_begin_on_a_whole_pixel_whatever_the_heights()
    {
        ManualDispatch.Begin();
        StripBox strips = new() { Lines = new Part(100.2) };
        Part body = new(900);
        CommitRoom room = new() { Children = { body, strips } };

        room.LayoutManager.Measure(419, 500.6);
        room.LayoutManager.ArrangeChildren(new Rect(0, 50, 419, 500.6));

        body.Frame.Height.ShouldBe(399);
        strips.Frame.Y.ShouldBe(449);
        strips.Frame.Bottom.ShouldBe(550.6, 0.001);
    }

    [Fact]
    public void The_keys_scroll_the_strips_only_while_there_is_more_of_them()
    {
        ManualDispatch.Begin();
        StripBox strips = new() { Lines = new Part(375) };
        List<double> asked = [];
        strips.Pane.ScrollToRequested += (_, args) =>
        {
            asked.Add(args.ScrollY);
            ((IScrollViewController)strips.Pane).SetScrolledPosition(0, args.ScrollY);
        };
        Func<KeyChord, bool> keys = KeyboardStop.GetKeys(strips)!;
        strips.NaturalHeight(419).ShouldBe(375);

        strips.Pane.Frame = new Rect(0, 0, 419, 375);
        keys(new KeyChord(KeyModifiers.None, KeyboardStop.Down)).ShouldBeFalse("all of it shows");

        strips.Pane.Frame = new Rect(0, 0, 419, 200);
        keys(new KeyChord(KeyModifiers.None, KeyboardStop.Down)).ShouldBeTrue();
        keys(new KeyChord(KeyModifiers.None, KeyboardStop.End)).ShouldBeTrue();
        keys(new KeyChord(KeyModifiers.None, KeyboardStop.Home)).ShouldBeTrue();
        keys(new KeyChord(KeyModifiers.None, KeyNames.Enter)).ShouldBeFalse("a key that scrolls nothing goes on");
        asked.ShouldBe([Metrics.CommitPanel.StripStep, 175, 0]);
    }

    /// <summary>Tab goes on to a refusal's buttons through the box, and by a scroller with none in it.</summary>
    [Fact]
    public void It_holds_stops_only_while_a_button_in_it_can_be_pressed()
    {
        ManualDispatch.Begin();
        ContentButton button = new();
        VerticalStackLayout strip = new() { Children = { button } };
        IHoldsStops strips = new StripBox { Lines = new VerticalStackLayout { Children = { strip } } };

        strips.HoldsStops.ShouldBeTrue();
        button.IsEnabled = false;
        strips.HoldsStops.ShouldBeFalse();
        button.IsEnabled = true;
        strip.IsVisible = false;
        strips.HoldsStops.ShouldBeFalse();
    }

    private sealed class Part(double height) : ContentView
    {
        protected override Size MeasureOverride(double widthConstraint, double heightConstraint) => DesiredSize = new Size(10, Math.Min(height, heightConstraint));
    }
}
