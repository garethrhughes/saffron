using Saffron.Contracts.Shells;
using Shouldly;
using Xunit;

namespace Saffron.Terminal.Tests;

/// <summary>AC-10: a key is the bytes the running program expects at that point; the mouse and the wheel are what it asked for.</summary>
public sealed class KeyTests
{
    private const string E = "\u001b";

    [Theory]
    [InlineData("a", ShellModifiers.None, "a")]
    [InlineData("@", ShellModifiers.Shift, "@")]
    [InlineData("\u00e9", ShellModifiers.None, "\u00e9")]
    [InlineData("\U0001f44d", ShellModifiers.None, "\U0001f44d")]
    [InlineData("\U0001f44d", ShellModifiers.Alt, E + "\U0001f44d")]
    [InlineData("c", ShellModifiers.Control, "\u0003")]
    [InlineData("d", ShellModifiers.Control, "\u0004")]
    [InlineData(" ", ShellModifiers.Control, "\0")]
    [InlineData("[", ShellModifiers.Control, E)]
    [InlineData("\\", ShellModifiers.Control, "\u001c")]
    [InlineData("/", ShellModifiers.Control, "\u001f")]
    [InlineData("8", ShellModifiers.Control, "\u007f")]
    [InlineData("b", ShellModifiers.Alt, E + "b")]
    [InlineData("b", ShellModifiers.Alt | ShellModifiers.Control, E + "\u0002")]
    [InlineData("\r", ShellModifiers.None, "")]
    [InlineData("", ShellModifiers.None, "")]
    public void A_character_is_itself_or_its_control(string text, ShellModifiers modifiers, string bytes)
    {
        using ScreenProbe probe = new();

        probe.Screen.KeyBytes(ShellKey.Of(text, modifiers)).ShouldBe(bytes);
    }

    /// <summary>With Caps Lock on the view gives a capital: Ctrl+C is still Ctrl+C.</summary>
    [Theory]
    [InlineData(ShellModifiers.Control)]
    [InlineData(ShellModifiers.Control | ShellModifiers.Shift)]
    public void Every_letter_has_its_control_character_large_or_small(ShellModifiers modifiers)
    {
        using ScreenProbe probe = new();
        for (char letter = 'a'; letter <= 'z'; letter++)
        {
            string control = ((char)(letter - 'a' + 1)).ToString();
            probe.Screen.KeyBytes(ShellKey.Of(letter.ToString(), modifiers)).ShouldBe(control);
            probe.Screen.KeyBytes(ShellKey.Of(char.ToUpperInvariant(letter).ToString(), modifiers)).ShouldBe(control);
            probe.Screen.KeyBytes(ShellKey.Of(char.ToUpperInvariant(letter).ToString(), modifiers | ShellModifiers.Alt)).ShouldBe(E + control);
        }
    }

    [Theory]
    [InlineData(ShellKeyName.Enter, ShellModifiers.None, "\r")]
    [InlineData(ShellKeyName.Enter, ShellModifiers.Alt, E + "\r")]
    [InlineData(ShellKeyName.Tab, ShellModifiers.None, "\t")]
    [InlineData(ShellKeyName.Tab, ShellModifiers.Shift, E + "[Z")]
    [InlineData(ShellKeyName.Escape, ShellModifiers.None, E)]
    [InlineData(ShellKeyName.Backspace, ShellModifiers.None, "\u007f")]
    [InlineData(ShellKeyName.Backspace, ShellModifiers.Alt, E + "\u007f")]
    [InlineData(ShellKeyName.Up, ShellModifiers.None, E + "[A")]
    [InlineData(ShellKeyName.Left, ShellModifiers.Control, E + "[1;5D")]
    [InlineData(ShellKeyName.Home, ShellModifiers.None, E + "[H")]
    [InlineData(ShellKeyName.End, ShellModifiers.Shift, E + "[1;2F")]
    [InlineData(ShellKeyName.PageDown, ShellModifiers.None, E + "[6~")]
    [InlineData(ShellKeyName.Delete, ShellModifiers.None, E + "[3~")]
    [InlineData(ShellKeyName.F1, ShellModifiers.None, E + "OP")]
    [InlineData(ShellKeyName.F5, ShellModifiers.Control, E + "[15;5~")]
    [InlineData(ShellKeyName.F20, ShellModifiers.None, E + "[34~")]
    [InlineData(ShellKeyName.Keypad5, ShellModifiers.None, "5")]
    [InlineData(ShellKeyName.KeypadEnter, ShellModifiers.None, "\r")]
    public void A_named_key_is_its_sequence(ShellKeyName name, ShellModifiers modifiers, string bytes)
    {
        using ScreenProbe probe = new();

        probe.Screen.KeyBytes(ShellKey.Of(name, modifiers)).ShouldBe(bytes);
    }

    [Fact]
    public void Every_named_key_has_a_sequence()
    {
        using ScreenProbe probe = new();

        Enum.GetValues<ShellKeyName>().Where(name => name != ShellKeyName.Character).ShouldAllBe(name => probe.Screen.KeyBytes(ShellKey.Of(name)).Length > 0);
    }

    [Fact]
    public void A_program_can_ask_for_other_arrows_and_another_keypad()
    {
        using ScreenProbe probe = new();
        probe.Print($"{E}[?1h{E}=");

        probe.Screen.KeyBytes(ShellKey.Of(ShellKeyName.Up)).ShouldBe($"{E}OA");
        probe.Screen.KeyBytes(ShellKey.Of(ShellKeyName.Home)).ShouldBe($"{E}OH");
        probe.Screen.KeyBytes(ShellKey.Of(ShellKeyName.Keypad5)).ShouldBe($"{E}Ou");
    }

    /// <summary>Another keyboard's encoding is off (brief 0045): a program that asks for one is given the keys as before.</summary>
    [Fact]
    public void The_other_keyboard_encodings_are_off()
    {
        using ScreenProbe probe = new();
        probe.Print($"{E}[>31u{E}[=31u{E}[?9001h{E}[>4;2m{E}[?u").Answers.ShouldBeEmpty();

        probe.Screen.KeyBytes(ShellKey.Of("a", ShellModifiers.Control)).ShouldBe("\u0001");
        probe.Screen.KeyBytes(ShellKey.Of(ShellKeyName.Escape)).ShouldBe(E);
    }

    [Fact]
    public void Typed_text_has_no_controls() => ShellScreen.Typed("a\u001b[201~\r\n\u009bb\ud800\u6f22").ShouldBe("a[201~b\ufffd\u6f22");

    [Fact]
    public void The_mouse_is_told_only_as_asked()
    {
        using ScreenProbe probe = new();
        ShellMouse press = new(ShellMouseAction.Press, ShellMouseButton.Left, 10, 4, ShellModifiers.None);
        ShellMouse drag = press with { Action = ShellMouseAction.Move, Column = 11 };
        ShellMouse move = drag with { Button = ShellMouseButton.None };
        ShellMouse release = press with { Action = ShellMouseAction.Release };

        Told().ShouldBe(["", "", "", ""]);

        probe.Print($"{E}[?1000h{E}[?1006h").Frame.Mouse.ShouldBe(ShellMouseReports.Presses);
        Told().ShouldBe([$"{E}[<0;11;5M", "", "", $"{E}[<0;11;5m"]);

        probe.Print($"{E}[?1002h").Frame.Mouse.ShouldBe(ShellMouseReports.Drags);
        Told().ShouldBe([$"{E}[<0;11;5M", $"{E}[<32;12;5M", "", $"{E}[<0;11;5m"]);

        probe.Print($"{E}[?1003h").Frame.Mouse.ShouldBe(ShellMouseReports.Moves);
        Told()[2].ShouldStartWith($"{E}[<3");

        string[] Told() => [probe.Screen.MouseBytes(press), probe.Screen.MouseBytes(drag), probe.Screen.MouseBytes(move), probe.Screen.MouseBytes(release)];
    }

    [Fact]
    public void The_wheel_is_the_programs_or_the_arrows_or_the_views()
    {
        using ScreenProbe probe = new(20, 5);
        probe.Print(string.Concat(Enumerable.Repeat("x\r\n", 20)));

        probe.Screen.Wheel(-3, 0, 0, ShellModifiers.None).ShouldBeNull();
        probe.Frame.IsAtEnd.ShouldBeFalse();

        probe.Print($"{E}[?1049h").Screen.Wheel(2, 0, 0, ShellModifiers.None).ShouldBe($"{E}[B{E}[B");
        probe.Print($"{E}[?1000h{E}[?1006h").Screen.Wheel(-1, 3, 2, ShellModifiers.None).ShouldBe($"{E}[<64;4;3M");
        probe.Screen.Wheel(int.MinValue, 3, 2, ShellModifiers.None)!.Length.ShouldBeLessThan(1000);
    }

    [Fact]
    public void Focus_is_told_only_when_asked()
    {
        using ScreenProbe probe = new();

        probe.Screen.FocusBytes(true).ShouldBeEmpty();
        probe.Print($"{E}[?1004h").Screen.FocusBytes(true).ShouldBe($"{E}[I");
        probe.Screen.FocusBytes(false).ShouldBe($"{E}[O");
    }
}
