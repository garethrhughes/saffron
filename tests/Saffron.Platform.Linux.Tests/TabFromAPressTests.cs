using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0047, DQ-468: Tab goes on from a text that was pressed (skipped but on an X display, <see cref="GtkLibrary"/>).</summary>
[Collection(nameof(GLibMainContext))]
public sealed class TabFromAPressTests
{
    public TabFromAPressTests() => Assert.SkipUnless(GtkLibrary.IsX11, "GTK has no X display here.");

    /// <summary>As the thread has it: rows in a scroller, each with its texts, some of them stops, between other stops of the window.</summary>
    [Theory]
    [InlineData("text", false, "in the second row")]
    [InlineData("text", true, "in the first row")]
    [InlineData("a stop itself", false, "in the second row")]
    [InlineData("a stop itself", true, "in the first row")]
    [InlineData("the last text", false, "message")]
    [InlineData("the last text", true, "in the second row")]
    public void Tab_goes_to_the_next_stop_after_the_pressed_text_and_back_to_the_one_before(string pressed, bool isBack, string expected)
    {
        Gtk.Window window = Gtk.Window.New();
        Gtk.Box all = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Box list = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Label text = Text("text", isStop: false);
        Gtk.Label stop = Text("a stop itself", isStop: true);
        Gtk.Label last = Text("the last text", isStop: false);
        all.Append(Gtk.Button.NewWithLabel("first"));
        list.Append(Row(Gtk.Button.NewWithLabel("in the first row")));
        list.Append(Row(pressed == "a stop itself" ? stop : text, Gtk.Button.NewWithLabel("in the second row")));
        list.Append(Row(last));

        Gtk.ScrolledWindow scroller = Gtk.ScrolledWindow.New();
        scroller.SetChild(list);
        scroller.SetVexpand(true);
        all.Append(scroller);
        all.Append(Gtk.Button.NewWithLabel("message"));
        window.SetChild(all);
        window.SetDefaultSize(400, 400);
        ShowPainted(window);
        window.SetFocus(null);

        TabBeginsAtTheFirstStop.MoveFrom(window, pressed switch { "text" => text, "the last text" => last, _ => stop }, isBack).ShouldBeTrue();

        (window.GetFocus() as Gtk.Button)?.GetLabel().ShouldBe(expected);
        window.GetFocus()!.GetStateFlags().HasFlag(Gtk.StateFlags.FocusVisible).ShouldBeTrue();
        stop.GetCanFocus().ShouldBeTrue("the text is a stop as before");
        window.Destroy();
    }

    [Fact]
    public void A_text_that_is_gone_moves_nothing()
    {
        Gtk.Window window = Gtk.Window.New();
        window.SetChild(Gtk.Button.NewWithLabel("first"));

        TabBeginsAtTheFirstStop.MoveFrom(window, Text("gone", isStop: false), isBack: false).ShouldBeFalse();
        window.Destroy();
    }

    // GTK orders the stops by where they are, which it knows once it has laid them out.
    private static void ShowPainted(Gtk.Window window)
    {
        PaintedFrames frames = new();
        frames.Follow(window);
        bool isPainted = false;
        bool isLate = false;
        frames.After(() => isPainted = true);
        window.Present();
        uint limit = GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, 10_000, () => !(isLate = true));
        while (!isPainted)
        {
            isLate.ShouldBeFalse();
            GLib.MainContext.Default().Iteration(true);
        }

        if (!isLate)
        {
            GLib.Functions.SourceRemove(limit);
        }
    }

    private static Gtk.Box Row(params Gtk.Widget[] parts)
    {
        Gtk.Box row = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Array.ForEach(parts, row.Append);
        return row;
    }

    private static Gtk.Label Text(string words, bool isStop)
    {
        Gtk.Label label = SelectionEndsWithItsLabel.New()!;
        label.SetText(words);
        label.SetFocusable(isStop);
        return label;
    }
}
