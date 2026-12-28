using Saffron.Contracts.Shells;
using Saffron.Platform.Linux.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Terminal;

/// <summary>Feature 0045, AC-10, AC-10a and AC-12: GDK's keys as a shell's, and the screen's text for a screen reader.</summary>
public sealed class TerminalInputTests
{
    [Theory]
    [InlineData(0xff0d, ShellKeyName.Enter)]
    [InlineData(0xff8d, ShellKeyName.KeypadEnter)]
    [InlineData(0xff09, ShellKeyName.Tab)]
    [InlineData(0xff08, ShellKeyName.Backspace)]
    [InlineData(0xff1b, ShellKeyName.Escape)]
    [InlineData(0xff52, ShellKeyName.Up)]
    [InlineData(0xff9a, ShellKeyName.PageUp)]
    [InlineData(0xffff, ShellKeyName.Delete)]
    [InlineData(0xff63, ShellKeyName.Insert)]
    [InlineData(0xffbe, ShellKeyName.F1)]
    [InlineData(0xffc9, ShellKeyName.F12)]
    [InlineData(0xffd1, ShellKeyName.F20)]
    [InlineData(0xffb5, ShellKeyName.Keypad5)]
    [InlineData(0xffae, ShellKeyName.KeypadDecimal)]
    [InlineData(0xffab, ShellKeyName.KeypadAdd)]
    public void A_key_with_a_name_has_it_whatever_it_types(uint keyValue, ShellKeyName name) =>
        TerminalKeyMap.KeyOf(keyValue, '5', false, false, true).ShouldBe(ShellKey.Of(name, ShellModifiers.Control));

    [Fact]
    public void A_key_that_types_gives_its_character_with_the_modifiers()
    {
        TerminalKeyMap.KeyOf('A', 'A', true, false, false).ShouldBe(ShellKey.Of("A", ShellModifiers.Shift));
        TerminalKeyMap.KeyOf('c', 'c', false, false, true).ShouldBe(ShellKey.Of("c", ShellModifiers.Control));
        TerminalKeyMap.KeyOf('x', 'x', false, true, false).ShouldBe(ShellKey.Of("x", ShellModifiers.Alt));
        TerminalKeyMap.KeyOf(0x20, ' ', false, false, false).ShouldBe(ShellKey.Of(" "));
        TerminalKeyMap.KeyOf(0x01000000 + 0x1f600, 0x1f600, false, false, false).ShouldBe(ShellKey.Of("\U0001f600"));
        TerminalKeyMap.KeyOf(0xfe20, 0, true, false, false).ShouldBe(ShellKey.Of(ShellKeyName.Tab, ShellModifiers.Shift));
    }

    [Theory]
    [InlineData(0xffe1u)]
    [InlineData(0xfe51u)]
    [InlineData(0xff67u)]
    [InlineData(0x1008ff13u)]
    public void A_modifier_a_dead_key_and_keys_of_the_system_are_none(uint keyValue) => TerminalKeyMap.KeyOf(keyValue, 0, false, false, false).ShouldBeNull();

    [Fact]
    public void Only_modifiers_are_modifiers()
    {
        new uint[] { 0xffe1, 0xffe3, 0xffe9, 0xfe03, 0xffeb }.ShouldAllBe(key => TerminalKeyMap.IsModifier(key));
        new uint[] { 'a', 0xff0d, 0xffbe, 0xfe20, 0xfe51, 0xffff }.ShouldAllBe(key => !TerminalKeyMap.IsModifier(key));
    }

    /// <summary>AC-10a: the Return that answered a card is still down as the shell gets the keys.</summary>
    [Fact]
    public void A_key_held_since_before_the_shell_had_the_keys_is_not_its()
    {
        HeldKeys keys = new();

        keys.IsOurs(36, isRepeat: true).ShouldBeFalse();
        keys.IsOurs(36, isRepeat: true).ShouldBeFalse();
        keys.IsOurs(36, isRepeat: false).ShouldBeTrue();
        keys.IsOurs(36, isRepeat: true).ShouldBeTrue();

        keys.Forget();
        keys.IsOurs(36, isRepeat: true).ShouldBeFalse();
    }

    /// <summary>Feature 0047, H-S14: the release of the Escape that closed the menu is no key of the shell's, so nothing makes text of it.</summary>
    [Fact]
    public void The_release_of_a_key_pressed_elsewhere_is_not_the_shells()
    {
        const uint escape = 0xff1b, shift = 0xffe1;
        TerminalTyping typing = new();
        List<uint> heard = [];
        typing.Enter();

        typing.IsOurs(9, isRepeat: true).ShouldBeFalse();
        typing.Released(9, escape, () => heard.Add(9));
        heard.ShouldBeEmpty();
        typing.IsOurs(9, isRepeat: false).ShouldBeTrue();
        typing.Released(9, escape, () => heard.Add(9));
        heard.ShouldBe([9u]);
        typing.IsOurs(9, isRepeat: true).ShouldBeFalse("it was let go of");

        // Pressed before the shell had the keys, and let go of here: the method must not go on as if it were held.
        typing.Released(50, shift, () => heard.Add(50));
        heard.ShouldBe([9u, 50u]);
    }

    /// <summary>V-13: Ctrl and the key left of 1, by what it types in each layout. X's keycode for it is 49.</summary>
    [Theory]
    [InlineData("us", 0x60, '`', 49, true)]
    [InlineData("gb", 0x60, '`', 49, true)]
    [InlineData("us(intl)", 0xfe50, 0, 49, true)]
    [InlineData("de", 0xfe52, 0, 49, true)]
    [InlineData("fr", 0xb2, 0xb2, 49, true)]
    [InlineData("es", 0xba, 0xba, 49, true)]
    [InlineData("se", 0xa7, 0xa7, 49, true)]
    [InlineData("dk", 0xbd, 0xbd, 49, true)]
    [InlineData("hu", 0x30, '0', 49, true)]
    [InlineData("ru", 0x6a3, 0x451, 49, true)]
    [InlineData("pt", 0x5c, '\\', 49, false)]
    [InlineData("it", 0x5c, '\\', 49, false)]
    [InlineData("no", 0x7c, '|', 49, false)]
    [InlineData("latam", 0x7c, '|', 49, false)]
    [InlineData("fr, the dead key by the return key", 0xfe50, 0, 35, true)]
    [InlineData("us, another key", 0x61, 'a', 38, false)]
    public void The_key_left_of_1_with_control_is_the_way_out_but_where_it_has_a_control_code(string layout, uint keyValue, uint character, uint keycode, bool isWayOut)
    {
        TerminalKeyMap.IsWayOut(keyValue, character, keycode, ShellModifiers.Control).ShouldBe(isWayOut, layout);

        // Alone it types, and with more than Control it is another chord.
        TerminalKeyMap.IsWayOut(keyValue, character, keycode, ShellModifiers.None).ShouldBeFalse();
        TerminalKeyMap.IsWayOut(keyValue, character, keycode, ShellModifiers.Control | ShellModifiers.Shift).ShouldBeFalse();
        TerminalKeyMap.IsWayOut(keyValue, character, keycode, ShellModifiers.Control | ShellModifiers.Alt).ShouldBeFalse();
    }

    /// <summary>V-4: the desktop's setting is about the paste, not about a program's own middle button.</summary>
    [Theory]
    [InlineData(ShellMouseReports.None, false, true, true)]
    [InlineData(ShellMouseReports.None, false, false, false)]
    [InlineData(ShellMouseReports.Presses, false, false, true)]
    [InlineData(ShellMouseReports.Presses, true, false, false)]
    [InlineData(ShellMouseReports.Presses, true, true, true)]
    public void The_middle_button_is_a_programs_or_a_paste_the_desktop_allows(ShellMouseReports reports, bool shift, bool isPasteOn, bool isOurs) =>
        TerminalKeyMap.IsMiddleOurs(reports, shift ? ShellModifiers.Shift : ShellModifiers.None, isPasteOn).ShouldBe(isOurs);

    // ---- What is half typed ----

    [Fact]
    public void What_is_half_typed_ends_with_the_shell_and_what_the_method_says_for_a_farewell_is_dropped()
    {
        TerminalTyping typing = new();
        typing.Enter();
        typing.IsOurs(36, isRepeat: false);
        typing.Compose("´");

        typing.Forget(() =>
        {
            typing.Commit("´").ShouldBeNull();
            typing.Compose("´");
        });

        typing.PreEdit.ShouldBeEmpty();
        typing.IsOurs(36, isRepeat: true).ShouldBeFalse();
        typing.HasKeys.ShouldBeTrue();
        typing.Commit("x").ShouldBe("x");
    }

    [Fact]
    public void A_commit_after_the_keys_have_left_is_dropped()
    {
        TerminalTyping typing = new();
        typing.Enter();
        typing.Compose("´");
        typing.IsOurs(36, isRepeat: false);

        typing.Leave(() => typing.Commit("´").ShouldBeNull());

        typing.Commit("late").ShouldBeNull();
        (typing.HasKeys, typing.PreEdit, typing.IsOurs(36, isRepeat: true)).ShouldBe((false, "", false));
        typing.Enter();
        typing.Commit("x").ShouldBe("x");
    }

    [Fact]
    public void What_a_filtered_key_makes_comes_with_the_key()
    {
        TerminalTyping typing = new();
        typing.Enter();

        typing.Filter(() =>
        {
            typing.Commit("a").ShouldBeNull();
            typing.Commit("b").ShouldBeNull();
            return true;
        }).ShouldBe((true, "ab"));
        typing.Filter(() => false).ShouldBe((false, null));
    }

    // ---- AC-12 ----

    private static ShellSpoken Screen(string text, int? caret = null) => new(text, caret ?? text.Length);

    private readonly SpokenText _text = new();

    private List<(bool IsInsert, string Text)> Edits(string screen, int? caret = null)
    {
        List<(bool, string)> edits = [];
        _text.Update(Screen(screen, caret), edit => edits.Add((edit.IsInsert, _text.Slice((uint)edit.Start, (uint)edit.End))));
        _text.Slice(0, uint.MaxValue).ShouldBe(screen);
        return edits;
    }

    [Fact]
    public void Typing_and_output_are_told_as_what_was_added()
    {
        Edits("$ ").ShouldBe([(true, "$ ")]);
        Edits("$ l").ShouldBe([(true, "l")]);
        Edits("$ ls\na  b\n$ ").ShouldBe([(true, "s\na  b\n$ ")]);
        Edits("$ ls\na  b\n$ ").ShouldBeEmpty();
        Edits("$ ls\na  b\n").ShouldBe([(false, "$ ")]);
    }

    /// <summary>A full screen that scrolls: what is still on it is not read out again.</summary>
    [Fact]
    public void A_screen_that_scrolled_loses_its_first_lines_and_gets_the_new_ones()
    {
        Edits("one\ntwo\nthree\n$ ");

        Edits("three\n$ make\nfour\n$ ").ShouldBe([(false, "one\ntwo\n"), (true, "make\nfour\n$ ")]);
    }

    [Fact]
    public void Blank_lines_that_look_alike_are_no_scrolling()
    {
        Edits("a\n\n\n$");

        Edits("\n\n\nb").ShouldBe([(false, "a\n\n\n$"), (true, "\n\n\nb")]);
    }

    /// <summary>A reader that asks before the engine has told anything gets what is on the screen.</summary>
    [Fact]
    public void The_screen_itself_is_the_text_until_the_engine_tells_it()
    {
        ShellRow first = new([new ShellRun(0, 2, "$ ", ShellStyle.Plain), new ShellRun(2, 2, "漢", ShellStyle.Plain), new ShellRun(6, 1, "x", ShellStyle.Plain)]);
        ShellFrame frame = new(new ShellSize(10, 3), 0, 0, 0, 3, [first, ShellRow.Blank, new ShellRow([new ShellRun(0, 1, "$", ShellStyle.Plain)])],
            new ShellCursor(3, 2, 1, ShellCursorShape.Block, false), null);

        ShellSpoken spoken = SpokenText.Of(frame);

        spoken.Text.ShouldBe("$ 漢  x\n\n$  ");
        spoken.Caret.ShouldBe(spoken.Text.Length);
    }

    [Fact]
    public void The_caret_is_counted_in_characters_not_utf16_units()
    {
        string line = "$ \U0001f600é x";

        _text.Update(Screen(line, "$ \U0001f600é".Length), _ => { }).ShouldBeTrue();

        _text.Caret.ShouldBe(4);
        _text.Length.ShouldBe(6);
        _text.Slice(2, 3).ShouldBe("\U0001f600");
        _text.Update(Screen(line, line.Length), _ => { }).ShouldBeTrue();
        _text.Caret.ShouldBe(6);
        _text.Update(Screen(line, line.Length), _ => { }).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, nameof(TextPart.Character), "g")]
    [InlineData(5, nameof(TextPart.Word), "add ")]
    [InlineData(7, nameof(TextPart.Word), "add ")]
    [InlineData(2, nameof(TextPart.Line), "git add x\n")]
    [InlineData(9, nameof(TextPart.Line), "git add x\n")]
    [InlineData(10, nameof(TextPart.Line), "ok")]
    [InlineData(12, nameof(TextPart.Line), "ok")]
    [InlineData(12, nameof(TextPart.Character), "")]
    [InlineData(9999, nameof(TextPart.Paragraph), "ok")]
    public void A_reader_gets_the_character_word_or_line_at_a_place(uint at, string part, string expected)
    {
        Edits("git add x\nok");

        (string text, int start, int end) = _text.At(at, Enum.Parse<TextPart>(part));

        text.ShouldBe(expected);
        _text.Slice((uint)start, (uint)end).ShouldBe(expected);
    }

    [Fact]
    public void A_place_past_the_end_is_the_end()
    {
        Edits("ab");
        _text.Slice(1, uint.MaxValue).ShouldBe("b");
        _text.Slice(5, 9).ShouldBeEmpty();
        _text.ToString().ShouldNotContain("ab");
    }
}
