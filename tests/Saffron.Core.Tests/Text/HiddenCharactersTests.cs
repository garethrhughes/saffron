using System.Text;
using Saffron.Core.Changes;
using Saffron.Core.Permissions;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>
/// Review R2, infosec F-3 (feature 0005, section 8.2; corrections-log rows 18 and 19): one rule, by Unicode category,
/// for what draws as nothing or moves other text, used by the permission card and by the diff, for a line and for a
/// path. Each row is a code point that passed through the diff unchanged before the rule was shared.
/// </summary>
public sealed class HiddenCharactersTests
{
    private const int Most = 2000;

    public static TheoryData<int> Hidden() =>
    [
        // Line and paragraph separators; the Arabic letter mark; the soft hyphen.
        0x2028, 0x2029, 0x061C, 0x00AD,
        // Word joiner and the invisible operators; the deprecated format characters.
        0x2060, 0x2061, 0x2062, 0x2063, 0x2064, 0x206A, 0x206B, 0x206C, 0x206D, 0x206E, 0x206F,
        // Mongolian vowel separator and free variation selectors; the combining grapheme joiner; Khmer inherent vowels.
        0x180E, 0x180B, 0x180D, 0x180F, 0x034F, 0x17B4, 0x17B5,
        // Fillers: letters by category, drawn as nothing. The braille blank and the object replacement character.
        0x115F, 0x1160, 0x3164, 0xFFA0, 0x2800, 0xFFFC,
        // Interlinear annotation marks; variation selectors; tag characters; a variation selector supplement.
        0xFFF9, 0xFFFA, 0xFFFB, 0xFE00, 0xFE0F, 0xE0000, 0xE0001, 0xE0020, 0xE0041, 0xE007F, 0xE0100, 0xE01EF,
        // What the diff already replaced: bidirectional controls, zero-width characters, the byte-order mark.
        0x202A, 0x202E, 0x2066, 0x2069, 0x200B, 0x200D, 0x200E, 0x200F, 0xFEFF,
        // Controls; private use (basic plane and beyond); unassigned; a musical format character; shorthand format controls.
        0x00, 0x1B, 0x7F, 0x85, 0x9F, 0xE000, 0xF8FF, 0xF0000, 0x10FFFD, 0x0378, 0x2065, 0xFFF0, 0xE0080, 0x1D173, 0x1BCA0,
    ];

    /// <summary>Infosec L-4 and L-5 (2026-12-07 answers): a returned value's or an import's name, cleaned by the same rule.</summary>
    [Theory]
    [MemberData(nameof(Hidden))]
    public void A_character_that_draws_as_nothing_is_replaced_in_a_name(int codePoint) =>
        HiddenCharacters.Replace("ab" + char.ConvertFromUtf32(codePoint) + "c").ShouldBe("ab\uFFFDc");

    [Fact]
    public void Line_breaks_and_tabs_are_kept_only_when_asked()
    {
        HiddenCharacters.Replace("one\n\ttwo").ShouldBe("one\uFFFD\uFFFDtwo");
        HiddenCharacters.Replace("one\n\ttwo", keepLineBreaksAndTabs: true).ShouldBe("one\n\ttwo");
        HiddenCharacters.Replace("e\u0301 \u2705\uFE0F").ShouldBe("e\u0301 \u2705\uFE0F");
    }

    [Theory]
    [MemberData(nameof(Hidden))]
    public void A_character_that_draws_as_nothing_is_replaced_in_a_diff_line(int codePoint) =>
        DiffText.Line("if (admin" + char.ConvertFromUtf32(codePoint) + ") return;", Most).Text.ShouldBe("if (admin\uFFFD) return;");

    [Theory]
    [MemberData(nameof(Hidden))]
    public void A_character_that_draws_as_nothing_is_replaced_in_a_path(int codePoint) =>
        DiffText.Path(Encoding.UTF8.GetBytes("src/pay" + char.ConvertFromUtf32(codePoint) + "ments.cs"), Most).ShouldBe("src/pay\uFFFDments.cs");

    [Theory]
    [MemberData(nameof(Hidden))]
    public void A_character_that_draws_as_nothing_is_an_escape_on_the_permission_card(int codePoint) =>
        CommandRules.ForDisplay("rm" + char.ConvertFromUtf32(codePoint) + "x").ShouldBe("rm\\u{" + codePoint.ToString("X4", System.Globalization.CultureInfo.InvariantCulture) + "}x");

    [Theory]
    [InlineData(0x0301)]
    [InlineData(0x20DD)]
    public void A_combining_mark_with_no_letter_before_it_is_hidden_and_one_on_a_letter_is_not(int codePoint)
    {
        string mark = char.ConvertFromUtf32(codePoint);

        DiffText.Line(mark + "a " + mark + "b e" + mark, Most).Text.ShouldBe("\uFFFDa \uFFFDb e" + mark);
        DiffText.Path(Encoding.UTF8.GetBytes("e" + mark + " " + mark + "x"), Most).ShouldBe("e" + mark + " \uFFFDx");
        CommandRules.ForDisplay("e" + mark).ShouldBe("e" + mark);
    }

    [Theory]
    [InlineData("plain ascii ~!@#$%^&*()_+{}|:\"<>?")]
    [InlineData("caf\u00E9 \u4E2D\u6587 \u0440\u0443\u0441 \u05E2\u05D1\u05E8\u05D9\u05EA \u0639\u0631\u0628\u064A")]
    [InlineData("emoji \U0001F600 and a no-break\u00A0space")]
    [InlineData("\uD55C\uAE00 Hangul syllables")]
    public void Ordinary_text_in_any_script_is_left_as_it_is(string text)
    {
        DiffText.Line(text, Most).Text.ShouldBe(text);
        DiffText.Path(Encoding.UTF8.GetBytes(text), Most).ShouldBe(text);
        CommandRules.ForDisplay(text).ShouldBe(text);
    }

    [Fact]
    public void A_line_end_and_a_tab_are_the_cards_own_exceptions_and_not_the_rules()
    {
        HiddenCharacters.IsHidden(new Rune('\n'), hasBase: true).ShouldBeTrue();
        HiddenCharacters.IsHidden(new Rune('\t'), hasBase: true).ShouldBeTrue();
        CommandRules.ForDisplay("a\n\tb").ShouldBe("a\n\tb");
        DiffText.Path("a\nb"u8, Most).ShouldBe("a\uFFFDb");
    }
}
