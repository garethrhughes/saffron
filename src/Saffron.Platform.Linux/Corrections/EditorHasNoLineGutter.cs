using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>A colour as the gutter paints it, each channel 0 to 1.</summary>
public readonly record struct Gtk4Colour(double Red, double Green, double Blue, double Alpha);

/// <summary>
/// What an editor's line gutter draws (DQ-88): the 1-based lines to mark with the bar, the one line a refusal names (its
/// bar and a tint across the line), the colours, and where the bar and the numbers go in it. Numbers are drawn in the
/// text view's own font, so they match its text.
/// </summary>
public sealed record Gtk4EditorGutter(
    IReadOnlyCollection<int> Changed,
    int? Marked,
    Gtk4Colour Number,
    Gtk4Colour Bar,
    Gtk4Colour MarkedBar,
    Gtk4Colour MarkedTint,
    double Width,
    double BarLeft,
    double BarWidth,
    double NumberEnd);

/// <summary>
/// MAUI's <c>Editor</c> has no line-number gutter, and the Markdown view of an agent file needs one (AgentsMarkdown,
/// DQ-88): each line's number, a bar beside the lines changed since the file was saved, and the line a refusal names
/// tinted. GTK's text view has gutters of its own that follow its wrapping and scrolling
/// (<c>gtk_text_view_set_gutter</c>); this puts a drawing area in the left one for every editor the head gives a gutter
/// to, draws the visible lines' numbers and marks from the text view's own line positions, and tints the marked line
/// with a paragraph-background tag. The text is never read here, only its line positions. Stays until MAUI has a
/// gutter or a text view the head can draw beside.
/// </summary>
public static class EditorHasNoLineGutter
{
    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string MappingKey = "SaffronEditorGutter";

    private static readonly ConditionalWeakTable<Gtk.TextView, Gutter> Gutters = [];

    /// <param name="gutterOf">The gutter an editor shows, read again at every draw; null for an editor with none.</param>
    public static void Register(Func<BindableObject, Gtk4EditorGutter?> gutterOf) =>
        EditorHandler.Mapper.AppendToMapping(MappingKey, (handler, editor) =>
        {
            if (handler.PlatformView is not Gtk.TextView view || editor is not BindableObject bindable
                || gutterOf(bindable) is null || Gutters.TryGetValue(view, out _))
            {
                return;
            }

            Gutters.Add(view, new Gutter(view, bindable, gutterOf));
        });

    /// <summary>The x at which a number <paramref name="width"/> wide is drawn so that it ends at the gutter's number edge.</summary>
    public static double NumberLeft(Gtk4EditorGutter gutter, double width)
    {
        ArgumentNullException.ThrowIfNull(gutter);
        return gutter.NumberEnd - width;
    }

    /// <summary>
    /// The y at which a number <paramref name="height"/> tall is drawn: centred on the glyphs of the line's first row, which
    /// start <paramref name="rowOffset"/> below the line's top (the half of the line height GTK puts above the text).
    /// </summary>
    public static double NumberTop(double lineTop, double rowOffset, double rowHeight, double height) =>
        lineTop + rowOffset + ((rowHeight - height) / 2);

    /// <summary>How a line is marked: the refusal's line wins over a changed one.</summary>
    public static GutterMark MarkOf(Gtk4EditorGutter gutter, int line)
    {
        ArgumentNullException.ThrowIfNull(gutter);
        return gutter.Marked == line ? GutterMark.Refused : gutter.Changed.Contains(line) ? GutterMark.Changed : GutterMark.None;
    }

    private sealed class Gutter
    {
        private const string MarkedTagName = "saffron-gutter-marked";

        private readonly Gtk.TextView _view;
        private readonly BindableObject _editor;
        private readonly Func<BindableObject, Gtk4EditorGutter?> _gutterOf;
        private readonly Gtk.DrawingArea _area;
        private Gtk.Adjustment? _followed;
        private int? _tinted;
        private Gtk4Colour _tint;

        public Gutter(Gtk.TextView view, BindableObject editor, Func<BindableObject, Gtk4EditorGutter?> gutterOf)
        {
            _view = view;
            _editor = editor;
            _gutterOf = gutterOf;
            _area = Gtk.DrawingArea.New();
            _area.SetContentWidth((int)Math.Ceiling(gutterOf(editor)?.Width ?? 0));
            _area.SetDrawFunc(Draw);
            view.SetGutter(Gtk.TextWindowType.Left, _area);
            editor.PropertyChanged += (_, _) => Refresh();
            view.GetBuffer().OnChanged += (_, _) => Refresh(retint: true);
            view.OnMap += (_, _) => Follow();
        }

        // The view scrolls inside a scroller it is given later: follow whichever adjustment it has now.
        private void Follow()
        {
            Gtk.Adjustment? adjustment = _view.GetVadjustment();
            if (adjustment is null || ReferenceEquals(adjustment, _followed))
            {
                return;
            }

            _followed = adjustment;
            adjustment.OnValueChanged += (_, _) => _area.QueueDraw();
        }

        private void Refresh(bool retint = false)
        {
            Follow();
            Gtk4EditorGutter? gutter = _gutterOf(_editor);
            if (retint || gutter?.Marked != _tinted || (gutter is not null && gutter.MarkedTint != _tint))
            {
                Tint(gutter);
            }

            _area.QueueDraw();
        }

        // The tag is applied again after every change of the text: replacing the text drops it.
        private void Tint(Gtk4EditorGutter? gutter)
        {
            Gtk.TextBuffer buffer = _view.GetBuffer();
            Gtk.TextTagTable table = buffer.GetTagTable();
            Gtk.TextTag? tag = table.Lookup(MarkedTagName);
            if (tag is null)
            {
                tag = Gtk.TextTag.New(MarkedTagName);
                table.Add(tag);
            }

            buffer.GetStartIter(out Gtk.TextIter start);
            buffer.GetEndIter(out Gtk.TextIter end);
            buffer.RemoveTagByName(MarkedTagName, start, end);
            _tinted = gutter?.Marked;
            if (gutter is not { Marked: int line } || line < 1 || line > buffer.GetLineCount())
            {
                return;
            }

            _tint = gutter.MarkedTint;
            Gdk.RGBA colour = new()
            {
                Red = (float)_tint.Red,
                Green = (float)_tint.Green,
                Blue = (float)_tint.Blue,
                Alpha = (float)_tint.Alpha,
            };
            tag.ParagraphBackgroundRgba = colour;
            buffer.GetIterAtLine(out Gtk.TextIter from, line - 1);
            Gtk.TextIter to = from.Copy();
            to.ForwardLine();
            buffer.ApplyTagByName(MarkedTagName, from, to);
        }

        private void Draw(Gtk.DrawingArea area, Cairo.Context context, int width, int height)
        {
            if (_gutterOf(_editor) is not { } gutter)
            {
                return;
            }

            _view.GetVisibleRect(out Gdk.Rectangle visible);
            _view.GetLineAtY(out Gtk.TextIter iter, visible.Y, out _);
            while (true)
            {
                _view.GetLineYrange(iter, out int top, out int lineHeight);
                if (top > visible.Y + visible.Height)
                {
                    break;
                }

                _view.BufferToWindowCoords(Gtk.TextWindowType.Left, 0, top, out _, out int y);
                int number = iter.GetLine() + 1;
                switch (MarkOf(gutter, number))
                {
                    case GutterMark.Refused:
                        Fill(context, gutter.MarkedTint, gutter.BarLeft, y, width - gutter.BarLeft, lineHeight);
                        Fill(context, gutter.MarkedBar, gutter.BarLeft, y, gutter.BarWidth, lineHeight);
                        break;
                    case GutterMark.Changed:
                        Fill(context, gutter.Bar, gutter.BarLeft, y, gutter.BarWidth, lineHeight);
                        break;
                    default:
                        break;
                }

                Pango.Layout layout = _view.CreatePangoLayout(number.ToString(CultureInfo.InvariantCulture));
                layout.GetPixelSize(out int numberWidth, out int numberHeight);
                _view.GetIterLocation(iter, out Gdk.Rectangle firstRow);
                Paint(context, gutter.Number);
                context.MoveTo(NumberLeft(gutter, numberWidth), NumberTop(y, firstRow.Y - top, firstRow.Height, numberHeight));
                PangoCairo.Functions.ShowLayout(context, layout);

                if (!iter.ForwardLine())
                {
                    break;
                }
            }
        }

        private static void Paint(Cairo.Context context, Gtk4Colour colour) =>
            context.SetSourceRgba(colour.Red, colour.Green, colour.Blue, colour.Alpha);

        private static void Fill(Cairo.Context context, Gtk4Colour colour, double x, double y, double width, double height)
        {
            Paint(context, colour);
            context.Rectangle(x, y, width, height);
            context.Fill();
        }
    }
}

/// <summary>How the gutter marks a line.</summary>
public enum GutterMark
{
    None,
    Changed,
    Refused,
}
