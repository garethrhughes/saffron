using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0044: what the user does holds only while the event is handled. The main loop's next turn is Saffron's own, or an assistive technology's.</summary>
[Collection(nameof(GLibMainContext))]
public sealed class HandledEventTests
{
    private readonly Gtk4KeyboardService _keyboard = new();

    // Makes the library ready, with or without a display.
    public HandledEventTests() => _ = GtkLibrary.HasDisplay;

    [Fact]
    public void Tab_moves_the_keyboard_only_until_the_main_loops_next_turn()
    {
        _keyboard.Handling(0);
        _keyboard.HandledKey(0xff09);
        _keyboard.IsMovingFocus.ShouldBeTrue();

        NextTurn();

        _keyboard.IsMovingFocus.ShouldBeFalse();
    }

    [Theory]
    [InlineData(Gdk.EventType.Scroll, true)]
    [InlineData(Gdk.EventType.MotionNotify, false)]
    [InlineData(Gdk.EventType.ButtonPress, true)]
    [InlineData(Gdk.EventType.TouchUpdate, true)]
    [InlineData(Gdk.EventType.KeyPress, false)]
    [InlineData(Gdk.EventType.FocusChange, false)]
    public void A_wheel_a_scroll_bar_or_a_touch_scrolls_only_until_the_main_loops_next_turn(Gdk.EventType type, bool scrolls)
    {
        _keyboard.Handling(0);
        _keyboard.Handled(type);
        _keyboard.IsScrolling.ShouldBe(scrolls);

        NextTurn();

        _keyboard.IsScrolling.ShouldBeFalse();
    }

    [Fact]
    public void A_pointer_that_moves_scrolls_only_while_it_is_held()
    {
        _keyboard.Handling(0);
        _keyboard.Handled(Gdk.EventType.ButtonPress);
        _keyboard.Handled(Gdk.EventType.MotionNotify);
        _keyboard.IsScrolling.ShouldBeTrue();

        _keyboard.Handled(Gdk.EventType.ButtonRelease);
        _keyboard.Handled(Gdk.EventType.MotionNotify);
        _keyboard.IsScrolling.ShouldBeFalse();
        NextTurn();
    }

    private static void NextTurn()
    {
        GLib.MainContext context = GLib.MainContext.Default();
        while (context.Pending())
        {
            context.Iteration(false);
        }
    }
}
