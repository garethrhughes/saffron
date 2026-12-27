using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Shells;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>What is over the shell's text: its cursor, and what an input method is making there.</summary>
/// <param name="ShowsCursor">False in the dark half of its blinking.</param>
/// <param name="HasKeys">Without the keys the cursor is a ring.</param>
/// <param name="PreEdit">Not sent yet; empty for none.</param>
internal readonly record struct TerminalOverlay(bool ShowsCursor, bool HasKeys, string PreEdit)
{
    /// <summary>Its type alone: never what the user typed.</summary>
    public override string ToString() => nameof(TerminalOverlay);
}

/// <summary>
/// Draws a shell's frame as GTK's render nodes (feature 0045, AC-7). A row's node is made once and used for as long as the row is on the screen (<see cref="RowCache{TDrawn}"/>); GTK then compares nodes, and paints
/// only where they differ. What throws in a row costs that row: it is drawn blank, and every push has its pop. Called with GTK's own <c>GtkSnapshot</c>: GirCore 0.8.1 can neither override a widget's snapshot nor keep a node, so this is plain calls.
/// </summary>
internal sealed unsafe partial class TerminalPainter
{
    private const string Gtk4 = "libgtk-4.so.1";
    private const string PangoLibrary = "libpango-1.0.so.0";
    private const string GObjectLibrary = "libgobject-2.0.so.0";
    private const int PangoScale = 1024;
    private const int BytesOnStack = 512;

    // Where a row's ground and its clip begin, left of its first cell, in the padding: see PushWhole.
    private const double GroundLeft = -8;
    private const double ClipLeft = -4;
    private const int ClipsApart = 4096;
    private const double ClipStep = 1.0 / 16 / ClipsApart;

    /// <summary>
    /// For making rows, in one frame: about half of what 60 frames a second leave. A program can fill the screen with characters of many marks, each to be laid out by itself, which would take a second or
    /// more in one go; no keys would be read meanwhile.
    /// </summary>
    internal static readonly TimeSpan MostTime = TimeSpan.FromMilliseconds(8);

    // Wider than its cells by less than this is the font's rounding.
    private const double WidthSlack = 0.5;

    private readonly TerminalMetrics _metrics;
    private readonly RowCache<nint> _rows = new(Unref);

    // The node last drawn in each place, with a reference of its own: shown on while the row that comes there isn't made.
    private readonly List<nint> _places = [];

    private readonly TimeProvider _time;
    private readonly Action<string> _failed;
    private readonly Func<ShellRow, (int From, int To)?, double, TerminalLook, RowDrawing> _drawing;
    private readonly nint _context;
    private readonly nint _layout;
    private readonly nint[] _fonts;
    private readonly PlainGlyphs?[] _plain;
    private TerminalLook? _look;

    // What the layout has.
    private nint _font;
    private int _clips;

    /// <param name="context">The widget's own Pango context, as it is on its display. Kept until <see cref="Release"/>.</param>
    /// <param name="failed">Told the type of what a row threw, and no more: its text can be the user's.</param>
    /// <param name="drawing">What a row is made of; for a test.</param>
    public TerminalPainter(
        TerminalMetrics metrics, nint context, TimeProvider time, Action<string> failed, Func<ShellRow, (int From, int To)?, double, TerminalLook, RowDrawing>? drawing = null)
    {
        (_time, _failed) = (time, failed);
        _drawing = drawing ?? ((row, selected, tall, look) => RowDrawing.Of(row, selected, tall, look, metrics));
        _metrics = metrics;
        _context = g_object_ref(context);

        // Letters keep the font's distances (7.2), as in the frame: rounded, a line would end some cells off.
        pango_context_set_round_glyph_positions(_context, 0);
        _layout = pango_layout_new(_context);
        nint attributes = pango_attr_list_new();

        // Two characters are two cells: no "=>" as one arrow.
        pango_attr_list_insert(attributes, pango_attr_font_features_new("liga=0, clig=0, calt=0, dlig=0"));
        pango_layout_set_attributes(_layout, attributes);
        pango_attr_list_unref(attributes);
        _fonts = [Font(false, false), Font(true, false), Font(false, true), Font(true, true)];
        _plain = [.. _fonts.Select(font =>
        {
            SetText(PlainGlyphs.All, font);
            return PlainGlyphs.From(_layout);
        })];
    }

    /// <summary>How many rows' nodes are kept, and how many were made: for the bench.</summary>
    public int RowsMade { get; private set; }

    /// <summary>The widget is on no display any more.</summary>
    public void Release()
    {
        Forget();
        foreach (PlainGlyphs? plain in _plain)
        {
            plain?.Release();
        }

        foreach (nint font in _fonts)
        {
            pango_font_description_free(font);
        }

        g_object_unref(_layout);
        g_object_unref(_context);
    }

    /// <summary>Lets go of every row: the colours changed, or the shell.</summary>
    public void Forget()
    {
        _rows.Clear();
        foreach (nint node in _places)
        {
            Unref(node);
        }

        _places.Clear();
    }

    private static void Unref(nint node)
    {
        if (node != 0)
        {
            gsk_render_node_unref(node);
        }
    }

    /// <summary>Draws a frame, or as much of it as there is time for.</summary>
    /// <returns>False when rows are still to be made (<see cref="MostTime"/>): those places show what they did, and the same frame is to be drawn again.</returns>
    public bool Draw(nint snapshot, TerminalPicture picture, TerminalOverlay overlay, double width, double height)
    {
        ShellFrame frame = picture.Frame;
        TerminalLook look = picture.Look;
        if (_look is null || !HasSameColours(_look, look))
        {
            Forget();
        }

        _look = look;
        bool isWhole = true, hasCursorsRow = true;
        GrapheneRect all = new(0, 0, width, height);
        gtk_snapshot_push_clip(snapshot, &all);
        Fill(snapshot, new Box(0, 0, width, height), look.Background);
        gtk_snapshot_save(snapshot);
        Move(snapshot, _metrics.Left, picture.Top);
        long began = _time.GetTimestamp();
        int made = RowsMade;
        for (int row = 0; row < frame.Rows.Length; row++)
        {
            double top = _metrics.RowTop(row), tall = _metrics.RowTop(row + 1) - top;
            ShellRow drawn = frame.Rows[row];
            (int, int)? selected = frame.SelectedCells(row);
            if (_places.Count == row)
            {
                _places.Add(0);
            }

            if (RowsMade > made && !_rows.Has(drawn, selected, tall) && _time.GetElapsedTime(began) > MostTime)
            {
                isWhole = false;
                hasCursorsRow &= frame.Cursor?.Row != row;
            }
            else
            {
                Place(row, _rows.Get(drawn, selected, tall, () => Node(drawn, selected, frame.Size.Columns * _metrics.ColumnWidth, tall, look)));
            }

            nint node = _places[row];
            if (node != 0)
            {
                gtk_snapshot_save(snapshot);
                Move(snapshot, 0, top);
                gtk_snapshot_append_node(snapshot, node);
                gtk_snapshot_restore(snapshot);
            }
        }

        // A frame with fewer rows than the one before.
        while (_places.Count > frame.Rows.Length)
        {
            Unref(_places[^1]);
            _places.RemoveAt(_places.Count - 1);
        }

        _rows.End();
        // Over the row that was there it would show a character of the one that comes.
        if (hasCursorsRow && frame.Cursor is { } cursor && cursor.Row >= 0 && cursor.Row < frame.Rows.Length)
        {
            try
            {
                DrawCursor(snapshot, frame, cursor, overlay, look);
            }
            catch (Exception error)
            {
                _failed(error.GetType().Name);
            }
        }

        gtk_snapshot_restore(snapshot);
        if (picture.Thumb is { } thumb)
        {
            RoundedRect round = RoundedRect.Of(thumb.X, thumb.Y, thumb.Width, thumb.Height, _metrics.ThumbRadius);
            gtk_snapshot_push_rounded_clip(snapshot, &round);
            Fill(snapshot, new Box(thumb.X, thumb.Y, thumb.Width, thumb.Height), look.ScrollThumb);
            gtk_snapshot_pop(snapshot);
        }

        gtk_snapshot_pop(snapshot);
        return isWhole;
    }

    private void Place(int row, nint node)
    {
        if (_places[row] != node)
        {
            Unref(_places[row]);
            _places[row] = node != 0 ? gsk_render_node_ref(node) : 0;
        }
    }

    /// <summary>The cursor's place in the widget, for an input method's window.</summary>
    /// <param name="top">The picture's space over the first row.</param>
    public Rect CursorIn(ShellCursor cursor, double top) => new(
        _metrics.Left + (cursor.Column * _metrics.ColumnWidth), top + _metrics.RowTop(cursor.Row), _metrics.CursorWidth, _metrics.RowTop(cursor.Row + 1) - _metrics.RowTop(cursor.Row));

    private static bool HasSameColours(TerminalLook one, TerminalLook other) => ReferenceEquals(one, other)
        || (one.Foreground == other.Foreground && one.Background == other.Background && one.Cursor == other.Cursor && one.Selection == other.Selection && one.SelectedText == other.SelectedText
            && one.Inks.SequenceEqual(other.Inks) && one.Grounds.SequenceEqual(other.Grounds));

    private void DrawCursor(nint snapshot, ShellFrame frame, ShellCursor cursor, TerminalOverlay overlay, TerminalLook look)
    {
        double top = _metrics.RowTop(cursor.Row), tall = _metrics.RowTop(cursor.Row + 1) - top;
        gtk_snapshot_save(snapshot);
        try
        {
            Move(snapshot, 0, top);
            DrawCursor(snapshot, frame, cursor, overlay, look, tall);
        }
        finally
        {
            gtk_snapshot_restore(snapshot);
        }
    }

    private void DrawCursor(nint snapshot, ShellFrame frame, ShellCursor cursor, TerminalOverlay overlay, TerminalLook look, double tall)
    {
        double left = cursor.Column * _metrics.ColumnWidth;
        if (overlay.PreEdit.Length > 0)
        {
            left = DrawPreEdit(snapshot, overlay.PreEdit, left, tall, look);
        }

        // The frame's 7 by 14; over a wide character a cell more.
        Box box = new(Math.Round(left), _metrics.CursorTop, _metrics.CursorWidth + Math.Round((cursor.Cells - 1) * _metrics.ColumnWidth), _metrics.CursorHeight);
        if (!overlay.HasKeys)
        {
            RoundedRect ring = RoundedRect.Of(box.X, box.Y, box.Width, box.Height, 0);
            Border(snapshot, ring, _metrics.CursorRing, look.Cursor);
        }
        else if (overlay.ShowsCursor)
        {
            switch (cursor.Shape)
            {
                case ShellCursorShape.Underline:
                    Fill(snapshot, box with { Y = box.Y + box.Height - _metrics.CursorLine, Height = _metrics.CursorLine }, look.Cursor);
                    break;
                case ShellCursorShape.Bar:
                    Fill(snapshot, box with { Width = _metrics.CursorLine }, look.Cursor);
                    break;
                default:
                    Fill(snapshot, box, look.Cursor);
                    if (overlay.PreEdit.Length == 0 && RowDrawing.UnderCursor(frame.Rows[cursor.Row], cursor.Column, tall, look, _metrics) is { } under)
                    {
                        GrapheneRect clip = new(box.X, box.Y, box.Width, box.Height);
                        gtk_snapshot_push_clip(snapshot, &clip);
                        try
                        {
                            Append(snapshot, under.Drawing);
                        }
                        finally
                        {
                            gtk_snapshot_pop(snapshot);
                        }
                    }

                    break;
            }
        }
    }

    /// <summary>What the input method has so far, underlined, over what is there. Gives where it ends.</summary>
    private double DrawPreEdit(nint snapshot, string text, double left, double tall, TerminalLook look)
    {
        SetText(text, _fonts[0]);
        double width = Width();
        gtk_snapshot_save(snapshot);
        Move(snapshot, left, 0);
        PushWhole(snapshot, width, tall, look.Background, 0);
        AppendLayout(snapshot, 0, look.Foreground);
        Fill(snapshot, new Box(0, _metrics.Baseline + (2 * _metrics.Line), width, _metrics.Line), look.Foreground);
        gtk_snapshot_pop(snapshot);
        gtk_snapshot_restore(snapshot);
        return left + width;
    }

    /// <summary>
    /// A clip with a ground of its own, no two alike, so that GTK paints all of it when what is in it changes. Of two texts it paints only their own bounds, which stop short of the
    /// faintest part of a letter: the top of an "i" stayed unpainted. The clips differ by less than a sixteenth of a pixel at their left end, where the ground is on the same ground.
    /// </summary>
    private void PushWhole(nint snapshot, double width, double tall, int background, double left)
    {
        _clips = (_clips + 1) % ClipsApart;
        double from = left - (_clips * ClipStep);
        GrapheneRect clip = new(from, 0, width - from, tall);
        gtk_snapshot_push_clip(snapshot, &clip);
        Fill(snapshot, new Box(GroundLeft, 0, width - GroundLeft + 1, tall), background);
    }

    private nint Node(ShellRow row, (int From, int To)? selected, double width, double tall, TerminalLook look)
    {
        RowsMade++;
        try
        {
            return Node(_drawing(row, selected, tall, look), width, tall, look);
        }
        catch (Exception error)
        {
            _failed(error.GetType().Name);
            return 0;
        }
    }

    private nint Node(RowDrawing drawing, double width, double tall, TerminalLook look)
    {
        if (drawing.Grounds.Count + drawing.Texts.Count + drawing.Lines.Count + drawing.Curves.Count == 0)
        {
            return 0;
        }

        nint drawn = 0;
        nint snapshot = gtk_snapshot_new();
        PushWhole(snapshot, width, tall, look.Background, ClipLeft);
        bool isDrawn = false;
        try
        {
            Append(snapshot, drawing);
            isDrawn = true;
        }
        finally
        {
            gtk_snapshot_pop(snapshot);
            nint node = gtk_snapshot_free_to_node(snapshot);
            if (!isDrawn)
            {
                Unref(node);
            }
            else
            {
                drawn = node;
            }
        }

        return drawn;
    }

    private void Append(nint snapshot, RowDrawing drawing)
    {
        foreach (Fill ground in drawing.Grounds)
        {
            Fill(snapshot, ground.Box, ground.Rgb);
        }

        foreach (Glyphs glyphs in drawing.Texts)
        {
            int face = (glyphs.IsBold ? 1 : 0) + (glyphs.IsItalic ? 2 : 0);
            if (glyphs.IsPlain && _plain[face] is { } plain)
            {
                GdkRgba colour = new(glyphs.Rgb, 1);
                GraphenePoint origin = new() { X = (float)glyphs.X, Y = (float)_metrics.Baseline };
                nint node = plain.Node(glyphs.Text, &colour, &origin);
                if (node != 0)
                {
                    gtk_snapshot_append_node(snapshot, node);
                    gsk_render_node_unref(node);
                }

                continue;
            }

            nint font = _fonts[face];
            SetText(glyphs.Text, font);
            if (!glyphs.IsPlain && Width() is var width && width > glyphs.Width + WidthSlack)
            {
                // From another font, and wider than its cells: smaller, so that it lies on none of its neighbours.
                nint smaller = pango_font_description_copy(font);
                pango_font_description_set_absolute_size(smaller, _metrics.FontSize * PangoScale * glyphs.Width / width);
                SetText(glyphs.Text, smaller);
                AppendLayout(snapshot, glyphs.X, glyphs.Rgb);
                pango_font_description_free(smaller);
                _font = 0;
                continue;
            }

            AppendLayout(snapshot, glyphs.X, glyphs.Rgb);
        }

        foreach (Fill line in drawing.Lines)
        {
            Fill(snapshot, line.Box, line.Rgb);
        }

        foreach (Curve curve in drawing.Curves)
        {
            Append(snapshot, curve);
        }
    }

    // A corner of a rounded frame that is larger than the cell, cut to the cell.
    private static void Append(nint snapshot, Curve curve)
    {
        Bend bend = curve.Bend;
        double x = bend.X + Math.Floor(bend.Width / 2), y = bend.Y + Math.Floor(bend.Height / 2);
        double wide = bend.Width * 2, tall = bend.Height * 2;
        RoundedRect frame = RoundedRect.Of(
            bend.ToRight ? x : x + bend.Line - wide, bend.ToBottom ? y : y + bend.Line - tall, wide, tall, Math.Floor(bend.Width / 2) + bend.Line);
        GrapheneRect cell = new(bend.X, bend.Y, bend.Width, bend.Height);
        gtk_snapshot_push_clip(snapshot, &cell);
        Border(snapshot, frame, bend.Line, curve.Rgb);
        gtk_snapshot_pop(snapshot);
    }

    private void SetText(string text, nint font)
    {
        // A copy each time, and then it is compared.
        if (_font != font)
        {
            pango_layout_set_font_description(_layout, font);
            _font = font;
        }

        int most = Encoding.UTF8.GetMaxByteCount(text.Length);
        byte[]? rented = most > BytesOnStack ? ArrayPool<byte>.Shared.Rent(most) : null;
        Span<byte> bytes = rented ?? stackalloc byte[BytesOnStack];
        int length = Encoding.UTF8.GetBytes(text, bytes);
        fixed (byte* start = bytes)
        {
            pango_layout_set_text(_layout, start, length);
        }

        if (rented is not null)
        {
            // It is the user's text: not left in a shared buffer.
            ArrayPool<byte>.Shared.Return(rented, clearArray: true);
        }
    }

    private double Width()
    {
        int width, height;
        pango_layout_get_size(_layout, &width, &height);
        return (double)width / PangoScale;
    }

    private void AppendLayout(nint snapshot, double x, int rgb)
    {
        GdkRgba colour = new(rgb, 1);
        gtk_snapshot_save(snapshot);
        Move(snapshot, x, _metrics.Baseline - ((double)pango_layout_get_baseline(_layout) / PangoScale));
        gtk_snapshot_append_layout(snapshot, _layout, &colour);
        gtk_snapshot_restore(snapshot);
    }

    private static void Fill(nint snapshot, Box box, int rgb)
    {
        GdkRgba colour = new(rgb, box.Opacity);
        GrapheneRect bounds = new(box.X, box.Y, box.Width, box.Height);
        gtk_snapshot_append_color(snapshot, &colour, &bounds);
    }

    private static void Border(nint snapshot, RoundedRect outline, double width, int rgb)
    {
        float* widths = stackalloc float[4] { (float)width, (float)width, (float)width, (float)width };
        GdkRgba colour = new(rgb, 1);
        GdkRgba* colours = stackalloc GdkRgba[4] { colour, colour, colour, colour };
        gtk_snapshot_append_border(snapshot, &outline, widths, colours);
    }

    private static void Move(nint snapshot, double x, double y)
    {
        GraphenePoint by = new() { X = (float)x, Y = (float)y };
        gtk_snapshot_translate(snapshot, &by);
    }

    private nint Font(bool bold, bool italic)
    {
        const int semiBold = 600, regular = 400, slanted = 2;
        nint font = pango_font_description_new();
        pango_font_description_set_family(font, _metrics.FontFamily);
        pango_font_description_set_absolute_size(font, _metrics.FontSize * PangoScale);
        pango_font_description_set_weight(font, bold ? semiBold : regular);
        pango_font_description_set_style(font, italic ? slanted : 0);
        return font;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GraphenePoint
    {
        public float X;
        public float Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct GrapheneRect(double x, double y, double width, double height)
    {
        public readonly float X = (float)x;
        public readonly float Y = (float)y;
        public readonly float Width = (float)width;
        public readonly float Height = (float)height;
    }

    /// <summary>GskRoundedRect: the bounds, then each corner's width and height from the top left, clockwise.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RoundedRect
    {
        public GrapheneRect Bounds;
        public fixed float Corners[8];

        public static RoundedRect Of(double x, double y, double width, double height, double radius)
        {
            RoundedRect rect = new() { Bounds = new GrapheneRect(x, y, width, height) };
            for (int corner = 0; corner < 8; corner++)
            {
                rect.Corners[corner] = (float)radius;
            }

            return rect;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct GdkRgba(int rgb, double alpha)
    {
        public readonly float Red = ((rgb >> 16) & 255) / 255f;
        public readonly float Green = ((rgb >> 8) & 255) / 255f;
        public readonly float Blue = (rgb & 255) / 255f;
        public readonly float Alpha = (float)alpha;
    }

    [LibraryImport(Gtk4)]
    private static partial nint gtk_snapshot_new();

    [LibraryImport(Gtk4)]
    private static partial nint gtk_snapshot_free_to_node(nint snapshot);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_append_node(nint snapshot, nint node);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_append_color(nint snapshot, GdkRgba* colour, GrapheneRect* bounds);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_append_layout(nint snapshot, nint layout, GdkRgba* colour);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_append_border(nint snapshot, RoundedRect* outline, float* widths, GdkRgba* colours);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_push_clip(nint snapshot, GrapheneRect* bounds);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_push_rounded_clip(nint snapshot, RoundedRect* bounds);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_pop(nint snapshot);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_save(nint snapshot);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_restore(nint snapshot);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_translate(nint snapshot, GraphenePoint* by);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_render_node_ref(nint node);

    [LibraryImport(Gtk4)]
    private static partial void gsk_render_node_unref(nint node);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_context_set_round_glyph_positions(nint context, int round);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_layout_new(nint context);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_set_attributes(nint layout, nint attributes);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_set_font_description(nint layout, nint font);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_set_text(nint layout, byte* text, int length);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_get_size(nint layout, int* width, int* height);

    [LibraryImport(PangoLibrary)]
    private static partial int pango_layout_get_baseline(nint layout);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_attr_list_new();

    [LibraryImport(PangoLibrary)]
    private static partial void pango_attr_list_insert(nint list, nint attribute);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_attr_list_unref(nint list);

    [LibraryImport(PangoLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint pango_attr_font_features_new(string features);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_font_description_new();

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_font_description_copy(nint font);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_font_description_free(nint font);

    [LibraryImport(PangoLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial void pango_font_description_set_family(nint font, string family);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_font_description_set_absolute_size(nint font, double size);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_font_description_set_weight(nint font, int weight);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_font_description_set_style(nint font, int style);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_object_ref(nint instance);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_object_unref(nint instance);
}
