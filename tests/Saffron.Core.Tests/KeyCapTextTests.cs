using Saffron.Contracts.Input;
using Saffron.Core.Input;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests;

public sealed class KeyCapTextTests
{
    [Theory]
    [InlineData(KeyModifiers.Primary, "K", "Ctrl K")]
    [InlineData(KeyModifiers.Primary | KeyModifiers.Shift, "P", "Ctrl Shift P")]
    [InlineData(KeyModifiers.Primary | KeyModifiers.Shift | KeyModifiers.Alt, "P", "Ctrl Shift Alt P")]
    [InlineData(KeyModifiers.None, KeyNames.Enter, "Enter")]
    [InlineData(KeyModifiers.None, KeyNames.Delete, "Del")]
    public void Linux_and_windows_key_caps_are_words(KeyModifiers modifiers, string key, string text)
    {
        KeyCapText.Describe(new KeyChord(modifiers, key), KeyCapStyle.Words).ShouldBe(text);
    }

    [Theory]
    [InlineData(KeyModifiers.Primary, "K", "⌘K")]
    [InlineData(KeyModifiers.Primary, KeyNames.Enter, "⌘↵")]
    [InlineData(KeyModifiers.None, KeyNames.Delete, "⌦")]
    [InlineData(KeyModifiers.Primary | KeyModifiers.Shift, "P", "⇧⌘P")]
    [InlineData(KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Primary, "P", "⌥⇧⌘P")]
    public void Mac_key_caps_are_symbols_in_apples_order(KeyModifiers modifiers, string key, string text)
    {
        KeyCapText.Describe(new KeyChord(modifiers, key), KeyCapStyle.AppleSymbols).ShouldBe(text);
    }

    [Theory]
    [InlineData(KeyCapStyle.Words, "Ctrl Shift D")]
    [InlineData(KeyCapStyle.AppleSymbols, "⌘D")]
    public void A_shortcut_a_shell_would_take_gains_shift_only_where_primary_is_ctrl(KeyCapStyle style, string text)
    {
        KeyCapText.Describe(new KeyChord(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "D"), style).ShouldBe(text);
    }

    [Theory]
    [InlineData(KeyCapStyle.Words, KeyModifiers.Primary | KeyModifiers.Shift)]
    [InlineData(KeyCapStyle.AppleSymbols, KeyModifiers.Primary)]
    public void Resolving_gives_the_chord_the_platforms_keys_press(KeyCapStyle style, KeyModifiers pressed)
    {
        KeyCapText.Resolve(new KeyChord(KeyModifiers.Primary | KeyModifiers.ShiftWhereCtrl, "T"), style).ShouldBe(new KeyChord(pressed, "T"));
    }
}
