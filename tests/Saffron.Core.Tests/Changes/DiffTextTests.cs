using System.Text;
using Saffron.Contracts.Changes;
using Saffron.Core.Changes;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Changes;

/// <summary>Feature 0005, section 8.2 (AC-6, D-17, R-050): what a diff line and a path look like once they are safe to draw.</summary>
public sealed class DiffTextTests
{
    private const int Most = 2000;

    [Theory]
    [InlineData("plain text", "plain text")]
    [InlineData("\tx", "    x")]
    [InlineData("ab\tx", "ab  x")]
    [InlineData("1234\tx", "1234    x")]
    [InlineData("a\t\tb", "a       b")]
    public void A_tab_becomes_spaces_to_the_next_multiple_of_four(string line, string drawn) =>
        DiffText.Line(line, Most).Text.ShouldBe(drawn);

    [Fact]
    public void A_hidden_character_is_marked_with_its_code_point_where_it_stands()
    {
        // DQ-74: the panel draws each one as its code point in a warn tag; the mark holds its place in the text.
        (string text, _, IReadOnlyList<HiddenCharacter> hidden) = DiffText.Line("const access = \"user\u202E // check admin\u2066\"", Most);

        text.ShouldBe("const access = \"user\uFFFD // check admin\uFFFD\"");
        hidden.ShouldBe([new HiddenCharacter(20, 0x202E), new HiddenCharacter(36, 0x2066)]);
    }

    [Fact]
    public void A_mark_after_a_tab_counts_the_spaces_the_tab_became()
    {
        (string text, _, IReadOnlyList<HiddenCharacter> hidden) = DiffText.Line("\t\U000E0041", Most);

        text.ShouldBe("    \uFFFD");
        hidden.ShouldBe([new HiddenCharacter(4, 0xE0041)]);
    }

    [Fact]
    public void A_variation_selector_straight_after_an_emoji_is_drawn_as_it_is()
    {
        DiffText.Line("ok \u2714\uFE0F", Most).Text.ShouldBe("ok \u2714\uFE0F");
        DiffText.Line("ok \u2714\uFE0F", Most).Hidden.ShouldBeEmpty();
        DiffText.Line("\U0001F600\uFE0E", Most).Hidden.ShouldBeEmpty();

        // Anywhere else it is hidden, and marked.
        DiffText.Line("a\uFE0F", Most).Hidden.ShouldBe([new HiddenCharacter(1, 0xFE0F)]);
        DiffText.Line("\u2714 \uFE0F", Most).Hidden.ShouldBe([new HiddenCharacter(2, 0xFE0F)]);
    }

    [Fact]
    public void A_line_with_nothing_hidden_has_no_marks() =>
        DiffText.Line("plain", Most).Hidden.ShouldBeEmpty();

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x07)]
    [InlineData(0x0A)]
    [InlineData(0x1B)]
    [InlineData(0x7F)]
    [InlineData(0x85)]
    [InlineData(0x9F)]
    public void A_control_character_is_drawn_as_the_replacement_mark(int control) =>
        DiffText.Line($"a{(char)control}b", Most).Text.ShouldBe("a\uFFFDb");

    [Theory]
    [InlineData(0x202A)]
    [InlineData(0x202B)]
    [InlineData(0x202C)]
    [InlineData(0x202D)]
    [InlineData(0x202E)]
    [InlineData(0x2066)]
    [InlineData(0x2067)]
    [InlineData(0x2068)]
    [InlineData(0x2069)]
    [InlineData(0x200B)]
    [InlineData(0x200C)]
    [InlineData(0x200D)]
    [InlineData(0x200E)]
    [InlineData(0x200F)]
    [InlineData(0xFEFF)]
    public void A_direction_or_zero_width_mark_is_drawn_as_the_replacement_mark(int mark) =>
        DiffText.Line($"if (admin{(char)mark}) return;", Most).Text.ShouldBe("if (admin\uFFFD) return;");

    [Fact]
    public void A_lone_surrogate_is_drawn_as_the_replacement_mark() =>
        DiffText.Line("a\uD83Db", Most).Text.ShouldBe("a\uFFFDb");

    [Fact]
    public void Text_outside_the_basic_plane_is_kept() =>
        DiffText.Line("a\U0001F600b \u00E9 \u4E2D", Most).Text.ShouldBe("a\U0001F600b \u00E9 \u4E2D");

    [Fact]
    public void A_carriage_return_at_the_end_is_dropped_and_said()
    {
        (DiffText.Line("text\r", Most).Text, DiffText.Line("text\r", Most).EndedWithCarriageReturn).ShouldBe(("text", true));
        (DiffText.Line("text", Most).Text, DiffText.Line("text", Most).EndedWithCarriageReturn).ShouldBe(("text", false));
    }

    [Fact]
    public void A_carriage_return_inside_a_line_is_a_control_character() =>
        (DiffText.Line("a\rb", Most).Text, DiffText.Line("a\rb", Most).EndedWithCarriageReturn).ShouldBe(("a\uFFFDb", false));

    [Fact]
    public void A_line_over_the_bound_is_cut_with_an_ellipsis()
    {
        DiffText.Line(new string('x', Most), Most).Text.ShouldBe(new string('x', Most));

        string cut = DiffText.Line(new string('x', Most + 1), Most).Text;

        cut.ShouldBe(new string('x', Most) + "\u2026");
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        string cut = DiffText.Line(new string('x', 9) + "\U0001F600" + "yy", 10).Text;

        cut.ShouldBe(new string('x', 9) + "\u2026");
    }

    [Fact]
    public void The_bound_is_on_what_is_drawn_so_tabs_cannot_pass_it() =>
        DiffText.Line(new string('\t', 600), Most).Text.ShouldBe(new string(' ', Most) + "\u2026");

    [Fact]
    public void A_path_is_decoded_as_utf8_and_made_safe()
    {
        DiffText.Path(Encoding.UTF8.GetBytes("src/caf\u00E9/a.txt"), Most).ShouldBe("src/caf\u00E9/a.txt");
        DiffText.Path(Encoding.UTF8.GetBytes("evil\u202Etxt.exe"), Most).ShouldBe("evil\uFFFDtxt.exe");
        DiffText.Path(Encoding.UTF8.GetBytes("two\nlines"), Most).ShouldBe("two\uFFFDlines");
    }

    [Fact]
    public void A_path_over_the_bound_is_cut_in_its_middle_so_the_files_name_stays()
    {
        // Infosec F-7: cut at its end, a long folder path hid which file the row is.
        string folders = string.Concat(Enumerable.Repeat("folder/", 40));
        string path = folders + "payments.cs";

        DiffText.Path(Encoding.UTF8.GetBytes(path), path.Length).ShouldBe(path);
        string cut = DiffText.Path(Encoding.UTF8.GetBytes(path), 40);

        cut.ShouldBe("folder/folder/folder\u2026r/folder/payments.cs");
        cut.Length.ShouldBe(41);
    }

    [Fact]
    public void A_cut_path_never_holds_half_a_surrogate_pair()
    {
        DiffText.Path(Encoding.UTF8.GetBytes("ab\U0001F600cdefgh\U0001F600ij"), 6).ShouldBe("ab\u2026ij");
        DiffText.Path(Encoding.UTF8.GetBytes("abcdef\U0001F600ij"), 6).ShouldBe("abc\u2026ij");
    }

    [Fact]
    public void A_tab_in_a_path_is_marked_and_not_drawn_as_spaces() =>
        DiffText.Path(Encoding.UTF8.GetBytes("a\tb"), Most).ShouldBe("a\uFFFDb");

    [Fact]
    public void A_paths_bytes_that_are_not_utf8_become_the_replacement_mark() =>
        DiffText.Path([(byte)'a', 0xFF, (byte)'b'], Most).ShouldBe("a\uFFFDb");

    [Fact]
    public void A_carriage_return_at_a_paths_end_is_part_of_its_name_and_is_marked() =>
        DiffText.Path(Encoding.UTF8.GetBytes("name\r"), Most).ShouldBe("name\uFFFD");
}
