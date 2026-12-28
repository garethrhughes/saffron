using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0047: after a row that had the keyboard went, Tab never came to what is beside it (skipped but on an X display, <see cref="GtkLibrary"/>).</summary>
[Collection(nameof(GLibMainContext))]
public sealed class FocusStaysWithWhatIsGoneTests
{
    public FocusStaysWithWhatIsGoneTests() => Assert.SkipUnless(GtkLibrary.IsX11, "GTK has no X display here.");

    [Fact]
    public void Tab_reaches_what_is_beside_a_row_that_went_with_the_keyboard()
    {
        Gtk.Window window = Gtk.Window.New();
        List<string?> told = [];
        FocusStaysWithWhatIsGone.Follow(window, () => told.Add((window.GetFocus() as Gtk.Button)?.GetLabel()));
        Gtk.Box page = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Box part = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Box rows = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Button first = Gtk.Button.NewWithLabel("first");
        Gtk.Button answer = Gtk.Button.NewWithLabel("answer");
        Gtk.Button beside = Gtk.Button.NewWithLabel("beside");
        page.Append(first);
        page.Append(part);
        part.Append(rows);
        rows.Append(answer);
        part.Append(beside);
        window.SetChild(page);
        PaintedFrames frames = new();
        frames.Follow(window);
        window.Present();
        Painted(frames);
        answer.GrabFocus().ShouldBeTrue();
        told[^1].ShouldBe("answer");

        rows.Remove(answer);
        rows.SetVisible(false);
        first.GrabFocus().ShouldBeTrue();
        told[^1].ShouldBe("first");

        Painted(frames);
        window.ChildFocus(Gtk.DirectionType.TabForward).ShouldBeTrue();

        (window.GetFocus() as Gtk.Button)?.GetLabel().ShouldBe("beside");
        window.Destroy();
    }

    /// <summary>GTK's order of Tab is by where things are, which is known once they have been laid out.</summary>
    private static void Painted(PaintedFrames frames)
    {
        bool isPainted = false;
        bool isLate = false;
        frames.After(() => isPainted = true);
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
}
