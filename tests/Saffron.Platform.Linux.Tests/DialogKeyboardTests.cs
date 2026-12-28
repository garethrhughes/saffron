using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0048: where a dialog keeps the keyboard, and shows it (skipped but on an X display, <see cref="GtkLibrary"/>).</summary>
[Collection(nameof(GLibMainContext))]
public sealed class DialogKeyboardTests
{
    public DialogKeyboardTests() => Assert.SkipUnless(GtkLibrary.IsX11, "GTK has no X display here.");

    [Fact]
    public void What_is_kept_out_loses_the_keyboard_and_takes_none_until_it_is_let_in()
    {
        Gtk.Window window = Gtk.Window.New();
        Gtk.Box all = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Box page = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Entry message = Gtk.Entry.New();
        Gtk.Button yes = Gtk.Button.NewWithLabel("yes");
        page.Append(message);
        all.Append(page);
        all.Append(yes);
        window.SetChild(all);
        window.Present();
        message.GrabFocus().ShouldBeTrue();

        KeyboardIsKeptOut.Set(window, page, true);
        window.GetFocus().ShouldBeNull();
        message.GrabFocus().ShouldBeFalse();
        yes.GrabFocus().ShouldBeTrue();
        KeyboardIsKeptOut.Set(window, page, true);
        (window.GetFocus() as Gtk.Button)?.GetLabel().ShouldBe("yes", "what has it elsewhere keeps it");

        KeyboardIsKeptOut.Set(window, page, false);
        message.GrabFocus().ShouldBeTrue();
        window.Destroy();
    }

    [Fact]
    public void The_ring_is_drawn_where_the_app_put_the_keyboard()
    {
        Gtk.Window window = Gtk.Window.New();
        Gtk.Box all = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        Gtk.Button no = Gtk.Button.NewWithLabel("no");
        Gtk.Button yes = Gtk.Button.NewWithLabel("yes");
        all.Append(no);
        all.Append(yes);
        window.SetChild(all);
        window.Present();
        window.SetFocusVisible(false);
        yes.GrabFocus();
        no.GrabFocus();
        KeyboardRing ring = new(window);
        ring.IsShown.ShouldBeFalse();

        ring.Keep(true);
        ring.IsShown.ShouldBeTrue();

        // What GTK does itself 3 s after the last key.
        window.SetFocusVisible(false);
        ring.IsShown.ShouldBeTrue();

        ring.Keep(false);
        window.SetFocusVisible(false);
        ring.IsShown.ShouldBeFalse();
        window.Destroy();
    }
}
