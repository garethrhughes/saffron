using System.Globalization;
using Saffron.Contracts.Shells;
using Shouldly;
using Xunit;

namespace Saffron.Terminal.Tests;

/// <summary>AC-6: spike S7's correctness checks (<c>spikes/s7-terminal/tools/check_vt.py</c>), on every build, against the frames the view is given.</summary>
public sealed class ScreenTests
{
    private const string E = "\u001b";

    [Fact]
    public void The_cursor_goes_where_it_is_sent()
    {
        using ScreenProbe probe = new();
        probe.Print($"{E}[5;10HX{E}[3AU{E}[2BD{E}[4DL{E}[12;1Hrow12{E}[20Gcol20{E}[7dv7");

        probe.Row(4)[9].ShouldBe('X');
        probe.Row(1)[10].ShouldBe('U');
        probe.Row(3).ShouldBe("        L  D");
        probe.Row(11).ShouldBe("row12              col20");
        probe.Row(6).ShouldContain("v7");
    }

    [Fact]
    public void A_line_wraps_only_when_the_next_character_comes()
    {
        using ScreenProbe probe = new();

        probe.Print(new string('A', 80)).Cursor.ShouldBe((79, 0));
        probe.Print("B").Rows(2).ShouldBe([new string('A', 80), "B"]);
        probe.Frame.Rows[0].IsWrapped.ShouldBeTrue();
        probe.Frame.Rows[1].IsWrapped.ShouldBeFalse();
    }

    [Fact]
    public void Characters_are_inserted_deleted_and_erased()
    {
        using ScreenProbe probe = new();
        probe.Print($"abcdef{E}[1;3H{E}[2@\r\n123456{E}[2;2H{E}[3P\r\nkeep{E}[Kx{E}[2D{E}[1K");

        probe.Rows(3).ShouldBe(["ab  cdef", "156", "    x"]);
    }

    [Fact]
    public void A_region_scrolls_by_itself()
    {
        using ScreenProbe probe = new();
        probe.Print(string.Concat(Enumerable.Range(1, 10).Select(line => $"{E}[{line};1Hline{line}")) + $"{E}[3;6r{E}[6;1H\n\n{E}[3;1H{E}M{E}[r");

        probe.Rows(8).ShouldBe(["line1", "line2", "", "line5", "line6", "", "line7", "line8"]);
    }

    [Fact]
    public void Lines_are_inserted_and_deleted()
    {
        using ScreenProbe probe = new();
        probe.Print($"1\r\n2\r\n3\r\n4{E}[2;1H{E}[1L{E}[4;1H{E}[1M");

        probe.Rows(4).ShouldBe(["1", "", "2", "4"]);
    }

    [Fact]
    public void Origin_mode_counts_from_the_region()
    {
        using ScreenProbe probe = new();

        probe.Print($"{E}[5;10r{E}[?6h{E}[1;1HO{E}[?6l{E}[r").Row(4).ShouldBe("O");
    }

    [Fact]
    public void The_other_screen_is_another_and_the_first_comes_back()
    {
        using ScreenProbe probe = new();
        long layout = probe.Print("before").Frame.Layout;

        ShellFrame other = probe.Print($"{E}[?1049h{E}[2J{E}[Halt").Frame;
        ScreenProbe.Text(other.Rows[0]).ShouldBe("alt");
        other.IsAlternate.ShouldBeTrue();
        other.Layout.ShouldBeGreaterThan(layout);
        (other.FirstLine, other.EndLine).ShouldBe((0, 24));

        probe.Print($"{E}[?1049l").Row(0).ShouldBe("before");
        probe.Frame.IsAlternate.ShouldBeFalse();
        probe.Cursor.ShouldBe((6, 0));
    }

    [Fact]
    public void Lines_and_boxes_are_drawn()
    {
        using ScreenProbe probe = new();

        probe.Print($"{E}(0lqqk{E}(B|").Row(0).ShouldBe("\u250c\u2500\u2500\u2510|");
    }

    [Fact]
    public void A_character_is_repeated_and_a_tab_goes_to_its_stop()
    {
        using ScreenProbe probe = new();

        probe.Print($"a{E}[4b\tT").Row(0).ShouldBe("aaaaa   T");
        probe.Print($"{E}#8").Rows(24).ShouldAllBe(row => row == new string('E', 80));
    }

    [Theory]
    [InlineData("CJK", "\u6f22\u5b57", 4)]
    [InlineData("a combining mark", "e\u0301x", 2)]
    [InlineData("an emoji", "\U0001f44d", 2)]
    [InlineData("an emoji of several", "\U0001f469\u200d\U0001f4bb", 2)]
    [InlineData("a flag", "\U0001f1f3\U0001f1ff", 2)]
    [InlineData("an emoji by its selector", "\u2764\ufe0f", 2)]
    public void Characters_have_the_width_they_are_drawn_in(string what, string text, int cells)
    {
        using ScreenProbe probe = new();
        probe.Print(text + "|");

        probe.Cursor.ShouldBe((cells + 1, 0), what);
        ShellRow row = probe.Frame.Rows[0];
        string.Concat(row.Runs.Select(run => run.Text)).ShouldBe(text + "|", what);
        row.Runs.Sum(run => run.Cells).ShouldBe(cells + 1);
        row.Runs[0].Column.ShouldBe(0);
    }

    [Fact]
    public void A_row_after_wide_characters_lines_up()
    {
        using ScreenProbe probe = new();
        ShellFrame frame = probe.Print("\u6f22\u5b57\u6f22\u5b57|\r\nabcdefgh|").Frame;

        frame.Rows[0].Runs[^1].Column.ShouldBe(8);
        frame.Rows[1].Runs.ShouldBe([new ShellRun(0, 9, "abcdefgh|", ShellStyle.Plain)]);
    }

    [Fact]
    public void Text_reflows_as_the_screen_gets_wider_and_narrower()
    {
        using ScreenProbe probe = new();
        string line = string.Concat(Enumerable.Range(0, 150).Select(index => (char)('A' + (index % 26))));
        long layout = probe.Print(line + "\r\nnext").Frame.Layout;

        probe.Screen.Resize(new ShellSize(160, 24));
        probe.Rows(2).ShouldBe([line, "next"]);
        probe.Frame.Layout.ShouldBeGreaterThan(layout);
        probe.Frame.Size.ShouldBe(new ShellSize(160, 24));

        probe.Screen.Resize(new ShellSize(60, 24));
        probe.Rows(4).ShouldBe([line[..60], line[60..120], line[120..], "next"]);
    }

    [Fact]
    public void The_scrollback_is_capped()
    {
        using ScreenProbe probe = new();
        probe.Print(string.Concat(Enumerable.Range(0, 12_000).Select(line => line.ToString(CultureInfo.InvariantCulture) + "\r\n")));

        ShellFrame frame = probe.Frame;
        (frame.EndLine - frame.FirstLine).ShouldBe(10_024);
        frame.IsAtEnd.ShouldBeTrue();
        probe.Screen.IsScrollbackCut.ShouldBeFalse("the ordinary limit isn't said");

        probe.Screen.ScrollTo(0);
        probe.Row(0).ShouldBe("1977");
        probe.Frame.TopLine.ShouldBe(probe.Frame.FirstLine);
    }

    [Fact]
    public void Questions_are_answered()
    {
        using ScreenProbe probe = new();
        probe.Print($"ab{E}[6n{E}[c{E}[5n");

        probe.Answers[0].ShouldBe($"{E}[1;3R");
        probe.Answers[1].ShouldStartWith($"{E}[?");
        probe.Answers[2].ShouldBe($"{E}[0n");
    }

    [Theory]
    [InlineData("31", ShellColourKind.Sixteen, 1)]
    [InlineData("1;31", ShellColourKind.Sixteen, 9)]
    [InlineData("94", ShellColourKind.Sixteen, 12)]
    [InlineData("38;5;3", ShellColourKind.Sixteen, 3)]
    [InlineData("38;5;196", ShellColourKind.Exact, 0xFF0000)]
    [InlineData("38;5;244", ShellColourKind.Exact, 0x808080)]
    [InlineData("38;2;1;200;99", ShellColourKind.Exact, 0x01C863)]
    [InlineData("38:2::1:200:99", ShellColourKind.Exact, 0x01C863)]
    [InlineData("0", ShellColourKind.Foreground, 0)]
    public void Colours_are_the_themes_or_the_programs_own(string look, ShellColourKind kind, int value)
    {
        using ScreenProbe probe = new();

        probe.Print($"{E}[{look}mx").Frame.Rows[0].Runs[0].Style.Foreground.ShouldBe(new ShellColour(kind, value));
    }

    [Fact]
    public void Looks_are_ready_to_draw()
    {
        using ScreenProbe probe = new();
        ShellRow row = probe.Print($"{E}[0;48;2;10;20;200m {E}[0;7m {E}[0;2;3;9;53;5mm{E}[0;4:3;58;2;1;2;3mu{E}[0;21md{E}[0m end").Frame.Rows[0];

        row.Runs[0].ShouldBe(new ShellRun(0, 1, " ", new ShellStyle(ShellColour.Foreground, ShellColour.Exact(0x0A14C8))));
        row.Runs[1].Style.ShouldBe(new ShellStyle(ShellColour.Background, ShellColour.Foreground));
        row.Runs[2].Style.Marks.ShouldBe(ShellMarks.Dim | ShellMarks.Italic | ShellMarks.Strikethrough | ShellMarks.Overline | ShellMarks.Blink);
        row.Runs[3].Style.ShouldBe(ShellStyle.Plain with { Underline = ShellUnderline.Curly, UnderlineColour = ShellColour.Exact(0x010203) });
        row.Runs[4].Style.Underline.ShouldBe(ShellUnderline.Doubled);
        row.Runs[5].ShouldBe(new ShellRun(6, 3, "end", ShellStyle.Plain));
    }

    [Fact]
    public void A_screen_a_program_reverses_is_reversed_everywhere()
    {
        using ScreenProbe probe = new(10, 2);
        ShellStyle reversed = new(ShellColour.Background, ShellColour.Foreground);

        ShellFrame frame = probe.Print($"ab{E}[?5h").Frame;

        frame.Rows[0].Runs.ShouldBe([new ShellRun(0, 10, "ab        ", reversed)]);
        frame.Rows[1].Runs.ShouldBe([new ShellRun(0, 10, new string(' ', 10), reversed)]);
        probe.Print($"{E}[?5l").Frame.Rows[1].Runs.ShouldBeEmpty();
    }

    /// <summary>AC-18a: what a program conceals is a blank in every way it could be read.</summary>
    [Fact]
    public void Concealed_text_is_in_nothing()
    {
        using ScreenProbe probe = new();
        ShellFrame frame = probe.Print($"a{E}[8msecret\u6f22{E}[28mb").Frame;

        ScreenProbe.Text(frame.Rows[0]).ShouldBe("a        b");
        probe.Screen.ReadScreen().Text.ShouldStartWith("a        b\n");
        probe.Screen.SelectAll();
        probe.Screen.ReadSelection(probe.Frame.Selection!.Id).ShouldBe("a        b");
    }

    /// <summary>Nothing that draws as nothing, or turns text round, reaches the view; a font's own signs do.</summary>
    /// <summary>Infosec A-4: one that starts with a digit is still alone in its run, for the view to place.</summary>
    [Theory]
    [InlineData("1\ufe0f")]
    [InlineData("1\ufe0f\u20e3")]
    [InlineData("#\u20e3")]
    [InlineData("\u00a9\ufe0f")]
    [InlineData("\u2764\ufe0f")]
    [InlineData("\U0001f1e6\U0001f1fa")]
    [InlineData("\U0001f44d\U0001f3fd")]
    [InlineData("\U0001f469\u200d\U0001f4bb")]
    public void An_emoji_of_several_is_alone_in_its_run(string emoji)
    {
        using ScreenProbe probe = new();
        ShellRow row = probe.Print($"ab{emoji}cd").Frame.Rows[0];

        row.Runs.Select(run => run.Text).ShouldBe(["ab", emoji, "cd"]);
        (row.Runs[1].Column, row.Runs[2].Column).ShouldBe((2, 2 + row.Runs[1].Cells));
        row.Runs[1].Cells.ShouldBeInRange(1, 2);
    }

    [Fact]
    public void Hidden_characters_are_left_out()
    {
        using ScreenProbe probe = new();
        ShellRow row = probe.Print("a\u202eb\u200bc\u2066d\ufeffe\ue0b0f").Frame.Rows[0];

        string text = string.Concat(row.Runs.Select(run => run.Text));
        text.Replace(" ", string.Empty, StringComparison.Ordinal).ShouldBe("abcde\ue0b0f");
        foreach (ShellRun run in row.Runs)
        {
            bool isAscii = run.Text.All(character => character is >= ' ' and <= '~');
            (isAscii ? run.Text.Length == run.Cells : run.Cells is 1 or 2).ShouldBeTrue();
        }
    }

    /// <summary>AC-7: only what changed is another object, and rows that only moved are the same ones.</summary>
    [Fact]
    public void Only_changed_rows_are_new()
    {
        using ScreenProbe probe = new(20, 5);
        ShellFrame first = probe.Print("one\r\ntwo\r\nthree\r\nfour\r\nfive").Frame;
        ShellFrame same = probe.Frame;
        ShellFrame typed = probe.Print("!").Frame;
        ShellFrame scrolled = probe.Print("\r\nsix").Frame;

        Enumerable.Range(0, 5).ShouldAllBe(row => !same.IsRowChanged(first, row));
        Enumerable.Range(0, 5).Where(row => typed.IsRowChanged(same, row)).ShouldBe([4]);
        scrolled.Rows[0].ShouldBeSameAs(typed.Rows[1]);
        scrolled.Rows[3].ShouldBeSameAs(typed.Rows[4]);
        ScreenProbe.Text(scrolled.Rows[4]).ShouldBe("six");
    }

    [Fact]
    public void The_view_follows_the_end_or_stays_on_its_lines()
    {
        using ScreenProbe probe = new(20, 5);
        probe.Print(string.Concat(Enumerable.Range(0, 50).Select(line => $"line{line}\r\n")));
        probe.Row(0).ShouldBe("line46");

        probe.Screen.ScrollBy(-10);
        probe.Row(0).ShouldBe("line36");
        probe.Frame.IsAtEnd.ShouldBeFalse();
        probe.Frame.Cursor.ShouldBeNull();

        probe.Print("more\r\nmore\r\n").Row(0).ShouldBe("line36");
        probe.Screen.ScrollBy(100);
        probe.Frame.IsAtEnd.ShouldBeTrue();
        probe.Print("last\r\n").Row(3).ShouldBe("last");
        probe.Screen.ScrollBy(-1000);
        probe.Row(0).ShouldBe("line0");
        probe.Screen.ScrollToEnd();
        probe.Frame.IsAtEnd.ShouldBeTrue();
    }

    [Fact]
    public void The_cursors_shape_and_place_are_said()
    {
        using ScreenProbe probe = new();

        probe.Print("\u6f22\b\b").Frame.Cursor.ShouldBe(new ShellCursor(0, 0, 2, ShellCursorShape.Block, false));
        probe.Print($"{E}[5 q").Frame.Cursor.ShouldBe(new ShellCursor(0, 0, 2, ShellCursorShape.Bar, true));
        probe.Print($"{E}[4 q").Frame.Cursor!.Value.Shape.ShouldBe(ShellCursorShape.Underline);
        probe.Print($"{E}[?25l").Frame.Cursor.ShouldBeNull();
    }

    /// <summary>S7: a reset undoes what a program that was killed left behind.</summary>
    [Fact]
    public void A_reset_undoes_what_a_killed_program_left()
    {
        using ScreenProbe probe = new();
        probe.Print($"{E}[?1049h{E}[?1003h{E}[?25l{E}[?1h{E}[20h{E}[?2004h{E}[?5h");
        probe.Frame.Mouse.ShouldBe(ShellMouseReports.Moves);

        probe.Print($"{E}c");

        ShellFrame frame = probe.Frame;
        (frame.Mouse, frame.IsAlternate, frame.Cursor is null, probe.Screen.TakesBracketedPaste).ShouldBe((ShellMouseReports.None, false, false, false));
        probe.Screen.KeyBytes(ShellKey.Of(ShellKeyName.Up)).ShouldBe($"{E}[A");
        probe.Screen.KeyBytes(ShellKey.Of("a")).ShouldBe("a");
    }

    [Fact]
    public void What_a_screen_reader_is_given_has_the_caret()
    {
        using ScreenProbe probe = new(20, 3);

        probe.Print("$ ls  \r\nx").Screen.ReadScreen().ShouldBe(("$ ls\nx\n", 6));
        probe.Print($"{E}[1;6H").Screen.ReadScreen().ShouldBe(("$ ls \nx\n", 5));
        probe.Print($"{E}c\u6f22x{E}[1;3H").Screen.ReadScreen().ShouldBe(("\u6f22x\n\n", 1));
    }
}
