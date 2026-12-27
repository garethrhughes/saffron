using Saffron.Contracts.Input;
using Saffron.Platform.Linux.Input;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

public sealed class Gtk4KeyTests
{
    private static readonly KeyChord CtrlK = new(KeyModifiers.Primary, "K");

    [Theory]
    [InlineData(0x6bu, true, false, false, KeyModifiers.Primary, "K")]
    [InlineData(0x4bu, true, true, false, KeyModifiers.Primary | KeyModifiers.Shift, "K")]
    [InlineData(0xff0du, false, false, false, KeyModifiers.None, "Enter")]
    [InlineData(0xff8du, false, true, false, KeyModifiers.Shift, "Enter")]
    [InlineData(0xff1bu, false, false, false, KeyModifiers.None, "Escape")]
    [InlineData(0xfe20u, false, true, false, KeyModifiers.Shift, "Tab")]
    [InlineData(0x31u, false, false, true, KeyModifiers.Alt, "1")]
    [InlineData(0xffffu, false, false, false, KeyModifiers.None, "Delete")]
    [InlineData(0xff9fu, false, false, false, KeyModifiers.None, "Delete")]
    [InlineData(0xff67u, false, false, false, KeyModifiers.None, "Menu")]
    [InlineData(0xffc7u, false, true, false, KeyModifiers.Shift, "F10")]
    [InlineData(0x60u, true, false, false, KeyModifiers.Primary, "`")]
    [InlineData(0xfe50u, true, false, false, KeyModifiers.Primary, "`")] // where it is a dead key
    public void A_gdk_key_press_becomes_a_chord(uint keyValue, bool control, bool shift, bool alt, KeyModifiers modifiers, string key)
    {
        Gtk4KeyMap.ToChord(keyValue, control, shift, alt).ShouldBe(new KeyChord(modifiers, key));
    }

    [Theory]
    [InlineData(0xff0du, false, false, KeyModifiers.None)]
    [InlineData(0xff0du, false, true, KeyModifiers.Shift)]
    [InlineData(0xff0du, true, false, KeyModifiers.Primary)]
    [InlineData(0xff8du, false, false, KeyModifiers.None)]
    [InlineData(0xff8du, false, true, KeyModifiers.Shift)]
    [InlineData(0xff8du, true, false, KeyModifiers.Primary)]
    public void Enter_and_keypad_enter_keep_their_modifier_so_a_composer_can_tell_send_from_new_line(uint keyValue, bool control, bool shift, KeyModifiers modifiers)
    {
        Gtk4KeyMap.ToChord(keyValue, control, shift, alt: false).ShouldBe(new KeyChord(modifiers, KeyNames.Enter));
    }

    [Theory]
    [InlineData(0xffe3u)] // Control_L on its own
    [InlineData(0xffbeu)] // F1
    public void A_key_saffron_has_no_name_for_is_no_chord(uint keyValue)
    {
        Gtk4KeyMap.ToChord(keyValue, control: true, shift: false, alt: false).ShouldBeNull();
    }

    /// <summary>Feature 0044: a card's button reached with one of these was reached by the user; any other key that brings the focus there was typed for something else.</summary>
    [Theory]
    [InlineData(0xff09u, true)] // Tab
    [InlineData(0xfe20u, true)] // Shift+Tab
    [InlineData(0xff53u, true)] // Right
    [InlineData(0xff0du, false)] // Return
    [InlineData(0x20u, false)] // Space
    [InlineData(0x44u, false)] // D, as in Ctrl Shift D
    public void Only_tab_and_the_arrows_move_the_keyboard(uint keyValue, bool moves) => Gtk4KeyboardService.MovesFocus(keyValue).ShouldBe(moves);

    /// <summary>GTK tells of a key press twice, first what key it is and then that it was one: the second must not make Tab look like a move of Saffron's own.</summary>
    [Fact]
    public void A_tab_is_the_users_move_whatever_order_gtk_tells_of_it_in()
    {
        const uint Tab = 0xff09;
        const uint Return = 0xff0d;
        Gtk4KeyboardService keyboard = new();

        After(() => keyboard.HandledKey(Tab), () => keyboard.Handled(Gdk.EventType.KeyPress)).ShouldBeTrue();
        After(() => keyboard.Handled(Gdk.EventType.KeyPress), () => keyboard.HandledKey(Tab)).ShouldBeTrue();
        After(() => keyboard.HandledKey(Return), () => keyboard.Handled(Gdk.EventType.KeyPress)).ShouldBeFalse();
        After(() => keyboard.HandledKey(Tab), () => keyboard.Handled(Gdk.EventType.KeyRelease)).ShouldBeFalse();
        After(() => keyboard.Handled(Gdk.EventType.ButtonPress)).ShouldBeTrue();
        After(() => keyboard.Handled(Gdk.EventType.ButtonRelease)).ShouldBeFalse();

        bool After(params Action[] told)
        {
            Array.ForEach(told, tell => tell());
            return keyboard.IsFocusMove;
        }
    }

    [Fact]
    public void Linux_key_caps_say_ctrl_with_a_space()
    {
        Gtk4KeyMap.Describe(CtrlK).ShouldBe("Ctrl K");
        Gtk4KeyMap.Describe(new KeyChord(KeyModifiers.Primary | KeyModifiers.Shift, "P")).ShouldBe("Ctrl Shift P");
        Gtk4KeyMap.Describe(new KeyChord(KeyModifiers.None, KeyNames.Enter)).ShouldBe("Enter");
    }

    /// <summary>Feature 0041, D-37: GTK doesn't say that a press is a repeat.</summary>
    [Fact]
    public void A_key_pressed_again_without_having_been_let_go_is_a_repeat()
    {
        const uint Return = 36;
        const uint Tab = 23;
        Gtk4KeyboardService keyboard = new();

        After(() => keyboard.Pressed(Return)).ShouldBeFalse();
        After(() => keyboard.Pressed(Return)).ShouldBeTrue();
        After(() => keyboard.Pressed(Tab)).ShouldBeFalse("another key");
        After(() => keyboard.Pressed(Return)).ShouldBeTrue("held all the while");
        After(() => keyboard.Released(Return)).ShouldBeFalse();
        After(() => keyboard.Pressed(Return)).ShouldBeFalse();
        After(keyboard.ReleasedAll).ShouldBeFalse();
        After(() => keyboard.Pressed(Return)).ShouldBeFalse("it was let go in another window");

        bool After(Action key)
        {
            key();
            return keyboard.IsRepeat;
        }
    }

    /// <summary>Feature 0045, AC-10: Ctrl+K is the shell's while it has the keys, and Ctrl+Shift+D still the window's.</summary>
    [Fact]
    public void In_a_terminal_only_the_chords_left_to_the_window_are_offered()
    {
        Gtk4KeyboardService keyboard = new();
        KeyChord search = new(KeyModifiers.Primary, "K"), changes = new(KeyModifiers.Primary | KeyModifiers.Shift, "D");
        List<string> pressed = [];
        using IDisposable one = keyboard.Register(search, () => Add("search"));
        using IDisposable other = keyboard.Register(changes, () => Add("changes"));
        keyboard.IsWindowsInTerminal = chord => chord == changes;

        keyboard.DispatchFrom(search, isInTerminal: true).ShouldBeFalse();
        keyboard.DispatchFrom(changes, isInTerminal: true).ShouldBeTrue();
        keyboard.DispatchFrom(null, isInTerminal: true).ShouldBeFalse();
        keyboard.DispatchFrom(search, isInTerminal: false).ShouldBeTrue();

        pressed.ShouldBe(["changes", "search"]);

        bool Add(string name)
        {
            pressed.Add(name);
            return true;
        }
    }

    [Fact]
    public void A_registered_handler_gets_its_chord_and_can_consume_it()
    {
        Gtk4KeyboardService keyboard = new();
        int calls = 0;
        using IDisposable registration = keyboard.Register(CtrlK, () =>
        {
            calls++;
            return true;
        });

        keyboard.Dispatch(CtrlK).ShouldBeTrue();
        calls.ShouldBe(1);
    }

    [Fact]
    public void A_shortcut_registered_shell_safe_is_pressed_with_ctrl_and_shift_and_described_so()
    {
        Gtk4KeyboardService keyboard = new();
        KeyChord diff = new(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "D");
        using IDisposable registration = keyboard.Register(diff, () => true);

        keyboard.Dispatch(new KeyChord(KeyModifiers.Primary, "D")).ShouldBeFalse();
        keyboard.Dispatch(new KeyChord(KeyModifiers.Primary | KeyModifiers.Shift, "D")).ShouldBeTrue();
        keyboard.Describe(diff).ShouldBe("Ctrl Shift D");
    }

    [Fact]
    public void A_chord_nobody_registered_or_nobody_consumed_is_left_to_the_focused_control()
    {
        Gtk4KeyboardService keyboard = new();
        using IDisposable registration = keyboard.Register(CtrlK, () => false);

        keyboard.Dispatch(CtrlK).ShouldBeFalse();
        keyboard.Dispatch(new KeyChord(KeyModifiers.None, KeyNames.Enter)).ShouldBeFalse();
        keyboard.Dispatch(null).ShouldBeFalse();
    }

    [Fact]
    public void The_newest_handler_is_asked_first_and_stops_the_rest_when_it_consumes()
    {
        Gtk4KeyboardService keyboard = new();
        List<string> order = [];
        using IDisposable first = keyboard.Register(CtrlK, () =>
        {
            order.Add("first");
            return true;
        });
        using IDisposable second = keyboard.Register(CtrlK, () =>
        {
            order.Add("second");
            return true;
        });

        keyboard.Dispatch(CtrlK);

        order.ShouldBe(["second"]);
    }

    [Fact]
    public void A_disposed_registration_is_no_longer_called()
    {
        Gtk4KeyboardService keyboard = new();
        int calls = 0;
        IDisposable registration = keyboard.Register(CtrlK, () =>
        {
            calls++;
            return true;
        });

        registration.Dispose();
        registration.Dispose();

        keyboard.Dispatch(CtrlK).ShouldBeFalse();
        calls.ShouldBe(0);
    }

    [Theory]
    [InlineData(0xff55u, "PageUp")]
    [InlineData(0xff56u, "PageDown")]
    [InlineData(0xff50u, "Home")]
    [InlineData(0xff57u, "End")]
    [InlineData(0xff52u, "Up")]
    [InlineData(0xff54u, "Down")]
    [InlineData(0xff51u, "Left")]
    [InlineData(0xff53u, "Right")]
    [InlineData(0x20u, "Space")]
    [InlineData(0xff97u, "Up")]
    [InlineData(0xff99u, "Down")]
    public void The_keys_that_move_a_list_have_names(uint keyValue, string name)
    {
        Gtk4KeyMap.ToChord(keyValue, control: false, shift: false, alt: false).ShouldBe(new KeyChord(KeyModifiers.None, name));
    }

    [Fact]
    public void A_keyboard_stop_draws_its_focus_ring_inside_its_edge_and_only_for_keyboard_focus()
    {
        string css = ContainersAreNotKeyboardStops.BuildCss("#61afef", 2, 2);

        css.ShouldContain(".sf-key-stop:focus-visible { outline: 2px solid #61afef; outline-offset: -2px; }");
        css.ShouldContain(".sf-key-stop { outline: none; }");
        css.ShouldNotContain(":focus {");
    }

    [Fact]
    public void A_keyboard_stop_that_asks_for_it_draws_its_ring_outside_its_edge()
    {
        // DQ-7 (2026-12-07): the scope group's ring is 2px outside, as a button's is; the lists' stays inside.
        string css = ContainersAreNotKeyboardStops.BuildCss("#61afef", 2, 2);

        css.ShouldContain(".sf-key-stop.sf-ring-outside:focus-visible { outline-offset: 2px; }\n");

        // Feature 0041: GTK says focus-visible of all that what has the focus is in, so a table had a ring while a link in it did.
        css.ShouldEndWith(".sf-key-stop.sf-holds-stops:focus-visible:not(:focus) { outline: none; }\n");
    }

    [Fact]
    public void A_key_cap_for_enter_draws_the_return_glyph_beside_the_modifiers_word()
    {
        Gtk4KeyMap.Describe(new KeyChord(KeyModifiers.Primary, KeyNames.Enter)).ShouldBe("Ctrl \u21b5");
        Gtk4KeyMap.Describe(new KeyChord(KeyModifiers.Primary, "K")).ShouldBe("Ctrl K");
    }
}
