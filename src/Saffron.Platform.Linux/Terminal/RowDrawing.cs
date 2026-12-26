using Saffron.Contracts.Shells;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>A box of one colour in a row.</summary>
internal readonly record struct Fill(Box Box, int Rgb);

/// <summary>A rounded corner in a row.</summary>
internal readonly record struct Curve(Bend Bend, int Rgb);

/// <summary>Text in a row that a font draws, on the row's baseline.</summary>
/// <param name="X">Not on a whole pixel: letters keep the font's own distances.</param>
/// <param name="Width">The room it has.</param>
/// <param name="IsPlain">Printable ASCII, which the terminal's font has at exactly the grid's width; any other character may come from another font, and is made to fit.</param>
internal readonly record struct Glyphs(double X, double Width, string Text, int Rgb, bool IsBold, bool IsItalic, bool IsPlain)
{
    /// <summary>Its type alone: never what is on the screen.</summary>
    public override string ToString() => nameof(Glyphs);
}

/// <summary>What a row is made of, in the order it is drawn: no GTK in it, so it can be tested without a display.</summary>
internal sealed record RowDrawing(IReadOnlyList<Fill> Grounds, IReadOnlyList<Glyphs> Texts, IReadOnlyList<Fill> Lines, IReadOnlyList<Curve> Curves)
{
    /// <param name="selected">The selected cells, from the first to before the last.</param>
    /// <param name="height">The row's own, 20 or 21.</param>
    public static RowDrawing Of(ShellRow row, (int From, int To)? selected, double height, TerminalLook look, TerminalMetrics metrics)
    {
        Builder builder = new(height, look, metrics);
        foreach (ShellRun run in row.Runs)
        {
            builder.AddGround(run);
        }

        if (selected is { } cells)
        {
            builder.AddFill(cells.From, cells.To, look.Selection);
        }

        foreach (ShellRun run in row.Runs)
        {
            foreach ((ShellRun part, bool isSelected) in Split(run, selected))
            {
                builder.AddText(part, isSelected);
            }
        }

        return builder.Build();
    }

    /// <summary>The character in a cell of a row as it is drawn on a cursor that covers it: in the terminal's own ground. Null for a blank.</summary>
    public static (RowDrawing Drawing, int Column, int Cells)? UnderCursor(ShellRow row, int column, double height, TerminalLook look, TerminalMetrics metrics)
    {
        foreach (ShellRun run in row.Runs)
        {
            if (column < run.Column || column >= run.Column + run.Cells)
            {
                continue;
            }

            ShellRun at = IsPlain(run) ? run with { Column = column, Cells = 1, Text = run.Text[column - run.Column].ToString() } : run;
            ShellStyle style = run.Style with { Foreground = ShellColour.Exact(look.Background), Background = ShellColour.Exact(look.Cursor), Marks = run.Style.Marks & ~ShellMarks.Dim, UnderlineColour = null };
            Builder builder = new(height, look, metrics);
            builder.AddText(at with { Style = style }, isSelected: false);
            return (builder.Build(), at.Column, at.Cells);
        }

        return null;
    }

    /// <summary>Printable ASCII, a character a cell. Anything else is one character, however many it is written with: a "#" can be the beginning of a keycap.</summary>
    public static bool IsPlain(ShellRun run) => run.Text.Length > 0 && run.Text.Length == run.Cells && !run.Text.AsSpan().ContainsAnyExceptInRange(PlainGlyphs.First, PlainGlyphs.Last);

    // A character's own text, cut where no real one goes on: a program can pile more marks on a letter than anyone can see, and laying them out takes long.
    private static string DrawnOf(ShellRun run)
    {
        // An emoji of several people is up to 20; a letter with its marks is none of that.
        const int mostOfEmoji = 20, mostOfLetter = 8;
        int most = run.Text.AsSpan().ContainsAnyInRange('\ud800', '\udfff') ? mostOfEmoji : mostOfLetter;
        return IsPlain(run) || run.Text.Length <= most ? run.Text : run.Text[..(char.IsHighSurrogate(run.Text[most - 1]) ? most - 1 : most)];
    }

    private static IEnumerable<(ShellRun Part, bool IsSelected)> Split(ShellRun run, (int From, int To)? selected)
    {
        int end = run.Column + run.Cells;
        if (selected is not { } cells || cells.To <= run.Column || cells.From >= end)
        {
            return [(run, false)];
        }

        if (!IsPlain(run))
        {
            return [(run, true)];
        }

        int from = Math.Max(cells.From, run.Column), to = Math.Min(cells.To, end);
        return new[] { (Part(run.Column, from), false), (Part(from, to), true), (Part(to, end), false) }.Where(part => part.Item1.Cells > 0);

        ShellRun Part(int begin, int until) => run with { Column = begin, Cells = until - begin, Text = run.Text[(begin - run.Column)..(until - run.Column)] };
    }

    private sealed class Builder(double height, TerminalLook look, TerminalMetrics metrics)
    {
        private readonly List<Fill> _grounds = [];
        private readonly List<Glyphs> _texts = [];
        private readonly List<Fill> _lines = [];
        private readonly List<Curve> _curves = [];

        public RowDrawing Build() => new(_grounds, _texts, _lines, _curves);

        public void AddGround(ShellRun run)
        {
            if (look.GroundOf(run.Style) is { } ground)
            {
                AddFill(run.Column, run.Column + run.Cells, ground);
            }
        }

        public void AddFill(int from, int to, int rgb)
        {
            double left = metrics.Edge(from);
            if (_grounds.Count > 0 && _grounds[^1] is var last && last.Rgb == rgb && last.Box.X + last.Box.Width == left)
            {
                _grounds[^1] = last with { Box = last.Box with { Width = metrics.Edge(to) - last.Box.X } };
                return;
            }

            _grounds.Add(new Fill(new Box(left, 0, metrics.Edge(to) - left, height), rgb));
        }

        public void AddText(ShellRun run, bool isSelected)
        {
            int ink = look.InkOf(run.Style, isSelected);
            double left = metrics.Edge(run.Column), right = metrics.Edge(run.Column + run.Cells);
            if (run is { Text.Length: 1, Cells: 1 } && BoxDrawing.Of(run.Text[0], right - left, height) is { } boxes)
            {
                _lines.AddRange(boxes.Select(box => new Fill(box with { X = box.X + left }, ink)));
            }
            else if (run is { Text.Length: 1, Cells: 1 } && BoxDrawing.BendOf(run.Text[0], right - left, height) is { } bend)
            {
                _curves.Add(new Curve(bend with { X = left }, ink));
            }
            else if (!string.IsNullOrWhiteSpace(run.Text))
            {
                _texts.Add(new Glyphs(
                    run.Column * metrics.ColumnWidth, run.Cells * metrics.ColumnWidth, DrawnOf(run), ink, run.Style.Marks.HasFlag(ShellMarks.Bold), run.Style.Marks.HasFlag(ShellMarks.Italic), IsPlain(run)));
            }

            AddMarks(run.Style, ink, left, right);
        }

        private void AddMarks(ShellStyle style, int ink, double left, double right)
        {
            double width = right - left, line = metrics.Line, under = metrics.Baseline + (2 * line);
            int colour = look.UnderlineOf(style, ink);
            switch (style.Underline)
            {
                case ShellUnderline.Straight:
                    _lines.Add(new Fill(new Box(left, under, width, line), colour));
                    break;
                case ShellUnderline.Doubled:
                    _lines.Add(new Fill(new Box(left, under, width, line), colour));
                    _lines.Add(new Fill(new Box(left, under + (2 * line), width, line), colour));
                    break;
                case ShellUnderline.Curly:
                    // Steps up and down: at this size a wave is no more than that.
                    Steps(4 * line, 2 * line, 0);
                    Steps(4 * line, 2 * line, 2 * line);
                    break;
                case ShellUnderline.Dotted:
                    Steps(2 * line, line, 0);
                    break;
                case ShellUnderline.Dashed:
                    Steps(5 * line, 3 * line, 0);
                    break;
                default:
                    break;
            }

            if (style.Marks.HasFlag(ShellMarks.Strikethrough))
            {
                _lines.Add(new Fill(new Box(left, metrics.Baseline - (4 * line), width, line), ink));
            }

            if (style.Marks.HasFlag(ShellMarks.Overline))
            {
                _lines.Add(new Fill(new Box(left, 0, width, line), ink));
            }

            void Steps(double every, double length, double shift)
            {
                // From the row's first cell, so that runs beside each other go on.
                for (double x = Math.Floor(left / every) * every; x < right; x += every)
                {
                    double from = Math.Max(left, x + shift), to = Math.Min(right, x + shift + length);
                    if (to > from)
                    {
                        _lines.Add(new Fill(new Box(from, under + (shift > 0 ? line : 0), to - from, line), colour));
                    }
                }
            }
        }
    }
}
