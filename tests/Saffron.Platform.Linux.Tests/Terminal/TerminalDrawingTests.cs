using System.Collections.Immutable;
using Saffron.Contracts.Shells;
using Saffron.Platform.Linux.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Terminal;

/// <summary>Feature 0045, AC-7, AC-9 and AC-20: what a shell's row is drawn of, with no display. How GTK shows it is <c>scripts/fidelity/check-shell.sh</c>'s to show.</summary>
public sealed class TerminalDrawingTests
{
    private const int Ground = 0x101010, Ink = 0xe0e0e0, Band = 0x304050, BandInk = 0xffffff, Accent = 0x4090ff;

    internal static readonly TerminalLook Look = new(
        [.. Enumerable.Range(0, 16).Select(index => index == 0 ? Ink : index == 4 ? Accent : 0xc00000 + index)],
        [.. Enumerable.Range(0, 16).Select(index => index == 0 ? Ground : index == 4 ? Accent : index == 7 ? Ink : 0xc00000 + index)],
        Ink, Ground, 0xf8f8f8, Band, BandInk, 0x505050);

    internal static readonly TerminalMetrics Metrics = new("Geist Mono", 12, 16, 10, 7.2, 20.4, row => Math.Round(row * 20.4), 7, 14, 2, 1, 1, 3);

    private static ShellRun Run(int column, string text, ShellStyle? style = null, int? cells = null) => new(column, cells ?? text.Length, text, style ?? ShellStyle.Plain);

    private static RowDrawing Draw(params ReadOnlySpan<ShellRun> runs) => RowDrawing.Of(new ShellRow([.. runs]), null, 20, Look, Metrics);

    [Fact]
    public void Text_begins_at_its_cell_and_the_frames_baseline()
    {
        RowDrawing drawing = Draw(Run(3, "git status"));

        Glyphs text = drawing.Texts.ShouldHaveSingleItem();
        text.X.ShouldBe(21.6, 0.001);
        (text.Width, text.Text, text.Rgb, text.IsPlain, text.IsBold).ShouldBe((72, "git status", Ink, true, false));
        drawing.Grounds.ShouldBeEmpty();
        drawing.Lines.ShouldBeEmpty();

        // 1.7 lines of 12 with Geist Mono's 1.005 up and 0.295 down: 14.46; the cursor's foot is the text's, 18.
        Metrics.Baseline.ShouldBe(14);
        Metrics.CursorTop.ShouldBe(4);
    }

    [Fact]
    public void Grounds_beside_each_other_meet_on_whole_pixels()
    {
        ShellStyle red = new(ShellColour.Foreground, ShellColour.Exact(0xff0000)), blue = new(ShellColour.Foreground, ShellColour.Exact(0x0000ff));

        IReadOnlyList<Fill> grounds = Draw([.. Enumerable.Range(0, 20).Select(column => Run(column, "a", column % 2 == 0 ? red : blue))]).Grounds;

        grounds.Count.ShouldBe(20);
        for (int at = 0; at < 20; at++)
        {
            Box box = grounds[at].Box;
            box.X.ShouldBe(Math.Truncate(box.X));
            (box.X + box.Width).ShouldBe(at == 19 ? 144 : grounds[at + 1].Box.X);
            (box.Y, box.Height).ShouldBe((0, 20));
        }
    }

    [Fact]
    public void A_role_that_cant_be_read_on_a_ground_is_the_ink_that_can_and_a_programs_own_two_are_kept()
    {
        // Accent on accent: a colour of the 16 on the same one.
        Look.InkOf(new ShellStyle(ShellColour.Sixteen(4), ShellColour.Sixteen(4))).ShouldNotBe(Accent);
        Look.InkOf(new ShellStyle(ShellColour.Foreground, ShellColour.Exact(0xffffff))).ShouldBe(Ground);
        Look.InkOf(new ShellStyle(ShellColour.Foreground, ShellColour.Exact(0x000000))).ShouldBe(Ink);
        Look.InkOf(new ShellStyle(ShellColour.Exact(0x123456), ShellColour.Exact(0x123456))).ShouldBe(0x123456);
        Look.InkOf(new ShellStyle(ShellColour.Sixteen(4), ShellColour.Background)).ShouldBe(Accent);

        // Inverse: the engine swapped the two already.
        ShellStyle inverse = new(ShellColour.Background, ShellColour.Foreground);
        (Look.InkOf(inverse), Look.GroundOf(inverse)).ShouldBe((Ground, Ink));
    }

    [Fact]
    public void Dim_text_is_nearer_to_its_ground()
    {
        int dim = Look.InkOf(new ShellStyle(ShellColour.Foreground, ShellColour.Background, ShellMarks.Dim));

        dim.ShouldBe(TerminalLook.Blend(Ink, Ground, 0.6));
        TerminalLook.Contrast(dim, Ground).ShouldBeInRange(3, TerminalLook.Contrast(Ink, Ground) - 1);
    }

    [Fact]
    public void A_selection_lies_under_the_text_of_its_cells_alone()
    {
        ShellRow row = new([Run(0, "abcdef"), Run(6, "漢", cells: 2)]);

        RowDrawing drawing = RowDrawing.Of(row, (2, 7), 20, Look, Metrics);

        drawing.Grounds.ShouldBe([new Fill(new Box(14, 0, 36, 20), Band)]);
        drawing.Texts.Select(text => text.Text).ShouldBe(["ab", "cdef", "漢"]);
        drawing.Texts[1].X.ShouldBe(14.4, 0.001);
        RowDrawing.Of(row, null, 20, Look, Metrics).Texts.Count.ShouldBe(2);
    }

    [Fact]
    public void Text_that_cant_be_read_on_the_selection_is_in_its_own_ink()
    {
        ShellStyle dark = new(ShellColour.Background, ShellColour.Foreground);

        RowDrawing.Of(new ShellRow([Run(0, "ab", dark)]), (0, 1), 20, Look, Metrics).Texts.Select(text => text.Rgb).ShouldBe([BandInk, Ground]);
    }

    [Fact]
    public void The_character_under_the_cursor_is_in_the_terminals_ground()
    {
        ShellRow row = new([Run(2, "abc", new ShellStyle(ShellColour.Sixteen(4), ShellColour.Background, ShellMarks.Dim | ShellMarks.Bold)), Run(5, "漢", cells: 2)]);

        (RowDrawing drawing, int column, int cells) = RowDrawing.UnderCursor(row, 3, 20, Look, Metrics)!.Value;
        Glyphs text = drawing.Texts.ShouldHaveSingleItem();
        (text.Text, text.Rgb, text.IsBold, column, cells).ShouldBe(("b", Ground, true, 3, 1));

        RowDrawing.UnderCursor(row, 6, 20, Look, Metrics)!.Value.Column.ShouldBe(5);
        RowDrawing.UnderCursor(row, 1, 20, Look, Metrics).ShouldBeNull();
    }

    [Theory]
    [InlineData(ShellUnderline.None, 0)]
    [InlineData(ShellUnderline.Straight, 1)]
    [InlineData(ShellUnderline.Doubled, 2)]
    public void Underlines_are_under_the_text_in_their_own_colour(ShellUnderline kind, int count)
    {
        ShellStyle style = new(ShellColour.Foreground, ShellColour.Background, Underline: kind, UnderlineColour: ShellColour.Exact(0xabcdef));

        IReadOnlyList<Fill> lines = Draw(Run(0, "   ", style)).Lines;

        lines.Count.ShouldBe(count);
        lines.ShouldAllBe(line => line.Rgb == 0xabcdef && line.Box.Y > 14 && line.Box.Y + line.Box.Height <= 20 && line.Box.Width == 22);
    }

    [Theory]
    [InlineData(ShellUnderline.Curly)]
    [InlineData(ShellUnderline.Dotted)]
    [InlineData(ShellUnderline.Dashed)]
    public void Broken_underlines_stay_in_their_cells_and_go_on_from_run_to_run(ShellUnderline kind)
    {
        ShellStyle style = new(ShellColour.Foreground, ShellColour.Background, Underline: kind);

        IReadOnlyList<Fill> whole = Draw(Run(0, "abcdef", style)).Lines, parts = Draw(Run(0, "abc", style), Run(3, "def", style)).Lines;

        whole.Count.ShouldBeGreaterThan(3);
        whole.ShouldAllBe(line => line.Box.X >= 0 && line.Box.X + line.Box.Width <= 43);
        Pixels(parts).ShouldBe(Pixels(whole));

        static List<(int, double)> Pixels(IReadOnlyList<Fill> lines) =>
            [.. lines.SelectMany(line => Enumerable.Range((int)line.Box.X, (int)line.Box.Width).Select(x => (x, line.Box.Y))).Order()];
    }

    [Fact]
    public void Marks_are_drawn()
    {
        ShellStyle style = new(ShellColour.Foreground, ShellColour.Background, ShellMarks.Bold | ShellMarks.Italic | ShellMarks.Strikethrough | ShellMarks.Overline | ShellMarks.Blink);

        RowDrawing drawing = Draw(Run(0, "ab", style));

        (drawing.Texts[0].IsBold, drawing.Texts[0].IsItalic).ShouldBe((true, true));
        drawing.Lines.Select(line => line.Box.Y).ShouldBe([10, 0]);
    }

    /// <summary>V-1: a keycap begins as printable ASCII does, and is two or three characters in two cells.</summary>
    [Theory]
    [InlineData("#\ufe0f", 2)]
    [InlineData("*\ufe0f", 2)]
    [InlineData("1\ufe0f", 2)]
    [InlineData("e\u0301", 2)]
    public void A_character_of_several_is_whole_wherever_it_is(string text, int cells)
    {
        ShellRow row = new([Run(0, "ab"), Run(2, text, cells: cells)]);

        Glyphs plain = Draw([.. row.Runs]).Texts[1];
        (plain.Text, plain.IsPlain).ShouldBe((text, false));
        RowDrawing.Of(row, (0, 3), 20, Look, Metrics).Texts.Select(part => part.Text).ShouldBe(["ab", text]);
        (RowDrawing drawing, int column, int covered) = RowDrawing.UnderCursor(row, 3, 20, Look, Metrics)!.Value;
        (drawing.Texts.ShouldHaveSingleItem().Text, column, covered).ShouldBe((text, 2, cells));

        // The caret on its second cell is before the whole of it, never inside.
        ShellFrame frame = new(new ShellSize(10, 1), 1, 0, 0, 1, [row], new ShellCursor(3, 0, 1, ShellCursorShape.Block, false), null);
        SpokenText.Of(frame).Caret.ShouldBe(2);
    }

    /// <summary>V-11: more marks on one letter than a script puts there are ink on ink, and only take time. The text itself stays whole, to copy and to be read.</summary>
    [Theory]
    [InlineData(8, 8)]
    [InlineData(63, 8)]
    public void Of_a_letter_with_many_marks_the_first_are_drawn(int units, int drawn)
    {
        string text = "a" + new string('\u0301', units - 1);
        Draw(Run(0, text, cells: 1)).Texts.ShouldHaveSingleItem().Text.ShouldBe(text[..drawn]);
    }

    [Fact]
    public void Half_a_character_is_not_drawn()
    {
        string text = string.Concat("a", string.Concat(Enumerable.Repeat("\U0001f3fb", 12)));
        Draw(Run(0, text, cells: 1)).Texts[0].Text.ShouldBe(text[..19]);

        // A family of four with its joiners is whole.
        string family = "\U0001f468\u200d\U0001f469\u200d\U0001f467\u200d\U0001f466";
        Draw(Run(0, family, cells: 2)).Texts[0].Text.ShouldBe(family);
    }

    // ---- Lines and blocks ----

    /// <summary>Every line of a table or a frame reaches the edge of its cell that its neighbour's begins at.</summary>
    [Fact]
    public void Lines_reach_the_edges_they_should_and_no_other()
    {
        for (char character = '\u2500'; character <= '\u257f'; character++)
        {
            if (character is (>= '\u2504' and <= '\u250b') or (>= '\u254c' and <= '\u254f') or (>= '\u256d' and <= '\u2573'))
            {
                continue;
            }

            (int up, int right, int down, int left) = BoxDrawing.Arms(character);
            IReadOnlyList<Box> boxes = BoxDrawing.Of(character, 7, 20)!;
            string name = ((int)character).ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
            boxes.Any(box => box.Y == 0).ShouldBe(up > 0, name);
            boxes.Any(box => box.X + box.Width == 7).ShouldBe(right > 0, name);
            boxes.Any(box => box.Y + box.Height == 20).ShouldBe(down > 0, name);
            boxes.Any(box => box.X == 0).ShouldBe(left > 0, name);
            boxes.ShouldAllBe(box => box.X >= 0 && box.Y >= 0 && box.X + box.Width <= 7 && box.Y + box.Height <= 20);
        }
    }

    [Theory]
    [InlineData('─', 0, 1, 0, 1)]
    [InlineData('┃', 2, 0, 2, 0)]
    [InlineData('┌', 0, 1, 1, 0)]
    [InlineData('┘', 1, 0, 0, 1)]
    [InlineData('├', 1, 1, 1, 0)]
    [InlineData('┼', 1, 1, 1, 1)]
    [InlineData('╋', 2, 2, 2, 2)]
    [InlineData('┝', 1, 2, 1, 0)]
    [InlineData('╔', 0, 3, 3, 0)]
    [InlineData('╣', 3, 0, 3, 3)]
    [InlineData('╪', 1, 3, 1, 3)]
    [InlineData('╸', 0, 0, 0, 2)]
    [InlineData('╿', 2, 0, 1, 0)]
    public void Each_character_has_its_own_strokes(char character, int up, int right, int down, int left) => BoxDrawing.Arms(character).ShouldBe((up, right, down, left));

    [Theory]
    [InlineData('█', 0, 0, 7, 20)]
    [InlineData('▀', 0, 0, 7, 10)]
    [InlineData('▄', 0, 10, 7, 10)]
    [InlineData('▁', 0, 18, 7, 2)]
    [InlineData('▌', 0, 0, 3.5, 20)]
    [InlineData('▐', 4, 0, 3, 20)]
    [InlineData('▔', 0, 0, 7, 2)]
    [InlineData('▖', 0, 10, 4, 10)]
    [InlineData('▝', 4, 0, 3, 10)]
    public void Blocks_fill_their_part_of_the_cell(char character, double x, double y, double width, double height) =>
        BoxDrawing.Of(character, 7, 20).ShouldBe([new Box(x, y, width, height)]);

    [Fact]
    public void Shades_let_the_ground_through_and_a_quarter_is_left_out_of_three()
    {
        "░▒▓".Select(shade => BoxDrawing.Of(shade, 7, 20)!.Single().Opacity).ShouldBe([0.25, 0.5, 0.75]);
        BoxDrawing.Of('▟', 7, 20)!.Select(box => (box.X, box.Y)).ShouldBe([(4, 0), (0, 10), (4, 10)]);
        BoxDrawing.Of('▚', 7, 20)!.Select(box => (box.X, box.Y)).ShouldBe([(0, 0), (4, 10)]);
    }

    [Fact]
    public void Rounded_corners_and_lines_are_not_the_fonts_and_letters_are()
    {
        RowDrawing drawing = Draw(Run(0, "╭"), Run(1, "─"), Run(2, "╮"), Run(3, "é"), Run(4, "╱"));

        drawing.Curves.Select(curve => (curve.Bend.X, curve.Bend.ToRight, curve.Bend.ToBottom)).ShouldBe([(0, true, true), (14, false, true)]);
        drawing.Lines.ShouldAllBe(line => line.Box.X >= 7 && line.Box.X + line.Box.Width <= 14);
        drawing.Texts.Select(text => (text.Text, text.IsPlain)).ShouldBe([("é", false), ("╱", false)]);
    }

    // ---- AC-7: only changed rows ----

    [Fact]
    public void A_row_that_stays_or_only_moves_is_not_drawn_again_and_one_that_goes_is_let_go()
    {
        List<string> made = [], released = [];
        RowCache<string> cache = new(released.Add);
        ShellRow a = new([Run(0, "a")]), b = new([Run(0, "a")]), c = new([]);

        Frame((a, null), (b, null));
        made.Count.ShouldBe(2);
        Frame((b, null), (c, null));

        made.Count.ShouldBe(3);
        released.ShouldBe(["0"]);

        // Its selected part is another picture, and the same blank row twice is one.
        Frame((b, (0, 1)), (c, null), (c, null));
        made.Count.ShouldBe(4);
        released.ShouldBe(["0", "1"]);
        cache.Count.ShouldBe(2);

        cache.Clear();
        released.Order().ShouldBe(["0", "1", "2", "3"]);

        void Frame(params ReadOnlySpan<(ShellRow Row, (int, int)? Selected)> rows)
        {
            foreach ((ShellRow row, (int, int)? selected) in rows)
            {
                cache.Get(row, selected, 20, () =>
                {
                    made.Add($"{made.Count}");
                    return made[^1];
                });
            }

            cache.End();
        }
    }

    [Fact]
    public void A_row_that_moves_to_one_of_another_height_is_made_again()
    {
        List<double> made = [];
        RowCache<double> cache = new(_ => { });
        ShellRow row = new([Run(0, "a")]);

        foreach (double tall in new double[] { 20, 21, 21 })
        {
            cache.Get(row, null, tall, () =>
            {
                made.Add(tall);
                return tall;
            });
            cache.End();
        }

        made.ShouldBe([20, 21]);
    }

    [Fact]
    public void Nothing_drawn_says_what_is_on_the_screen() => Draw(Run(0, "secret")).Texts[0].ToString().ShouldNotContain("secret");

    [Fact]
    public void The_grid_is_used_as_is() => ImmutableArray.Create(0, 1, 2, 5).Select(Metrics.Edge).ShouldBe([0, 7, 14, 36]);
}

/// <summary>What <see cref="TerminalArea"/> and <see cref="PlainGlyphs"/> take GTK's memory to be, against GirCore's own layout of it.</summary>
public sealed class TerminalNativeLayoutTests
{
    [Fact]
    public void The_snapshot_function_is_where_the_class_has_it() =>
        System.Runtime.InteropServices.Marshal.OffsetOf<Gtk.Internal.WidgetClassData>(nameof(Gtk.Internal.WidgetClassData.Snapshot)).ToInt32().ShouldBe(TerminalArea.SnapshotOffset);

    [Fact]
    public void The_plain_characters_are_printable_ascii()
    {
        (PlainGlyphs.All[0], PlainGlyphs.All[^1], PlainGlyphs.All.Length).ShouldBe((' ', '~', 95));
        PlainGlyphs.All.Select(character => character - PlainGlyphs.First).ShouldBe(Enumerable.Range(0, PlainGlyphs.Count));
    }
}
