using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using XTerm.Buffer;
using XTerm.Common;
using XTerm.Input;
using XTerm.Selection;

namespace Spike.Terminal;

/// <summary>What the harness asks of each option, so one set of checks runs against all of them.</summary>
public interface ITerm
{
    event Action<byte[]>? Input;                 // bytes for the program: keys, pastes, mouse and answers
    event Action<int, int>? SizeChanged;
    (int Cols, int Rows) Size { get; }
    (double W, double H) Cell { get; }
    void Attach(PosixPty pty);
    void Feed(byte[] data);
    void Paste(string text);
    string[] Screen();
    (int X, int Y) CursorCell { get; }
    int Lines { get; }
    string Selection();
}

/// <summary>Row height, font and colours of the WsTerminal frame.</summary>
public static class Look
{
    public const string Family = "Geist Mono";
    public const double FontSize = 12, RowHeight = 12 * 1.7;
}

/// <summary>Option A's state: the XTerm.NET engine, fed on a reader thread, and a copy of the screen for the UI thread to draw.</summary>
public sealed class EngineTerm : ITerm
{
    public readonly object Gate = new();
    public readonly XTerm.Terminal Terminal = new(Engine.Options(80, 24, Env.Get("SPIKE_LOCKED", "1") == "1"));
    public BufferCell[] Cells = [];
    public int Cols, Rows, CursorX, CursorY;
    public bool CursorShown;
    public ColorSnapshot Colours = null!;
    public event Action<byte[]>? Input;
    public event Action<int, int>? SizeChanged;
    public event Action<string>? Escaped;       // sequences that asked for something outside the screen
    volatile bool _dirty = true;
    public (double W, double H) Cell { get; set; } = (7.2, Look.RowHeight);
    public (int, int) Size => (Cols, Rows);
    public (int X, int Y) CursorCell { get { lock (Gate) return (Terminal.Buffer.X, Terminal.Buffer.Y); } }
    public int Lines { get { lock (Gate) return Terminal.Buffer.Length; } }

    public EngineTerm()
    {
        Terminal.DataReceived += (_, e) => Input?.Invoke(Encoding.UTF8.GetBytes(e.Data));
        Terminal.ClipboardWriteRequested += (_, _) => Escaped?.Invoke("clipboard write");
        Terminal.ClipboardReadRequested += (_, _) => Escaped?.Invoke("clipboard read");
        Terminal.NotificationReceived += (_, _) => Escaped?.Invoke("notification");
        Terminal.TitleChanged += (_, e) => Escaped?.Invoke("title " + e.Title);
        Terminal.HyperlinkChanged += (_, e) => Escaped?.Invoke("hyperlink");
        Terminal.WindowInfoRequested += (_, e) => Escaped?.Invoke("window info");
        Terminal.DirectoryChanged += (_, e) => Escaped?.Invoke("directory");
        Terminal.OscReceived += (_, e) => Escaped?.Invoke("other osc");
    }

    public void Attach(PosixPty pty)
    {
        new Thread(() =>
        {
            byte[] buffer = new byte[65536];
            int n;
            while ((n = pty.Read(buffer)) > 0)
            {
                lock (Gate)
                    Terminal.Write(buffer.AsSpan(0, n));
                _dirty = true;
            }
        }) { IsBackground = true, Name = "pty reader" }.Start();
    }

    public void Feed(byte[] data) { lock (Gate) Terminal.Write(data); _dirty = true; }
    public void Paste(string text) { lock (Gate) Terminal.Paste(text); }
    public void Send(string text) { if (text.Length > 0) Input?.Invoke(Encoding.UTF8.GetBytes(text)); }
    public bool IsDirty => _dirty;
    public readonly List<double> DrawMs = [];

    public void Fit(double width, double height)
    {
        int cols = Math.Max(2, (int)(width / Cell.W + 0.001)), rows = Math.Max(1, (int)(height / Cell.H + 0.001));
        if (cols == Cols && rows == Rows) return;
        lock (Gate) Terminal.Resize(cols, rows);
        (Cols, Rows) = (cols, rows);
        _dirty = true;
        SizeChanged?.Invoke(cols, rows);
    }

    /// <summary>Copies what is visible, so painting holds no lock. False when nothing changed since the last copy.</summary>
    public bool Snapshot()
    {
        if (!_dirty) return false;
        lock (Gate)
        {
            _dirty = false;
            TerminalBuffer b = Terminal.Buffer;
            if (Cells.Length != Cols * Rows) Cells = new BufferCell[Cols * Rows];
            for (int y = 0; y < Rows; y++)
            {
                BufferLine? line = b.GetLine(b.YDisp + y);
                for (int x = 0; x < Cols; x++)
                    Cells[y * Cols + x] = line != null && x < line.Length ? line[x] : BufferCell.Space;
            }
            CursorX = b.X; CursorY = b.Y + b.YBase - b.YDisp; CursorShown = Terminal.CursorVisible;
            Colours = Terminal.Colors.Take();
        }
        return true;
    }

    public string[] Screen() { lock (Gate) return Terminal.GetVisibleLines(); }

    /// <summary>The screen as one text, and where the cursor is in it (in UTF-16 units: the spike ignores surrogate pairs here).</summary>
    public (string Text, int Caret) Spoken()
    {
        lock (Gate)
        {
            string[] lines = [.. Terminal.GetVisibleLines().Select(l => l.TrimEnd())];
            int row = Terminal.Buffer.Y;
            lines[row] = lines[row].PadRight(Terminal.Buffer.X);
            return (string.Join('\n', lines), lines.Take(row).Sum(l => l.Length + 1) + Terminal.Buffer.X);
        }
    }
    public string Selection() { lock (Gate) return Terminal.Selection.HasSelection ? Terminal.Selection.GetSelectionText() : ""; }

    /// <summary>Splits the copy into backgrounds and runs of one look; the two painters differ only in how they put these on screen.</summary>
    public void Paint(Action<double, double, double, int> rect, Action<string, double, double, int, bool> text)
    {
        (double w, double h) = Cell;
        var run = new StringBuilder();
        for (int y = 0; y < Rows; y++)
        {
            Span<BufferCell> row = Cells.AsSpan(y * Cols, Cols);
            for (int x = 0; x < Cols;)
            {
                (int fg, int? bg) = Resolve(row[x].Attributes, x, y);
                int from = x;
                while (x < Cols && Resolve(row[x].Attributes, x, y).Item2 == bg) x++;
                if (bg is { } colour) rect(from * w, y * h, (x - from) * w, colour);
            }
            for (int x = 0; x < Cols;)
            {
                ref BufferCell cell = ref row[x];
                if (cell.Width == 0 || cell.CodePoint is 0 or 32) { x++; continue; }
                AttributeData look = cell.Attributes;
                int from = x;
                run.Clear();
                if (cell.CodePoint > 126 || cell.ClusterId != 0)
                {
                    // Not plain ASCII: placed cell by cell, since a fallback font's advance is not the grid's.
                    run.Append(cell.Content);
                    x += Math.Max(1, cell.Width);
                }
                else
                {
                    while (x < Cols && row[x].CodePoint is >= 32 and <= 126 && row[x].ClusterId == 0 && row[x].Attributes == look)
                        run.Append((char)row[x++].CodePoint);
                }
                text(run.ToString(), from * w, y * h, Resolve(look, from, y).Item1, look.IsBold());
            }
        }
        if (CursorShown && CursorY < Rows) rect(CursorX * w, CursorY * h, w, Colours.Cursor);
    }

    (int, int?) Resolve(in AttributeData a, int x, int y)
    {
        int fg = Colours.ResolveForeground(a, true);
        int? bg = Colours.ResolveBackground(a);
        if (a.IsInverse()) (fg, bg) = (bg ?? Colours.Background, fg);
        if (_selection is { } s && s.TryGetRowSpan(y, Cols, out int from, out int to) && x >= from && x <= to) bg = 0x33506B;
        return (fg, bg);
    }

    public void Scroll(int lines) { lock (Gate) Terminal.ScrollLines(lines); _dirty = true; }

    SelectionRange? _selection;
    public void Select(int x, int y, bool begin)
    {
        lock (Gate)
        {
            int row = y + Terminal.Buffer.YDisp;
            if (begin) Terminal.Selection.StartSelection(x, y); else Terminal.Selection.UpdateSelection(x, y);
            _selection = Terminal.Selection.TryGetSelection(out SelectionRange r) ? r : null;
        }
        _dirty = true;
    }
}

/// <summary>Raw keys for option A: GTK's key controller with an input method context, turned into bytes by the engine's encoder.</summary>
public static class EngineKeys
{
    static readonly Dictionary<uint, Key> Named = new()
    {
        [0xff0d] = Key.Enter, [0xff09] = Key.Tab, [0xfe20] = Key.Tab, [0xff08] = Key.Backspace, [0xff1b] = Key.Escape,
        [0xff52] = Key.UpArrow, [0xff54] = Key.DownArrow, [0xff53] = Key.RightArrow, [0xff51] = Key.LeftArrow,
        [0xff50] = Key.Home, [0xff57] = Key.End, [0xff55] = Key.PageUp, [0xff56] = Key.PageDown, [0xff63] = Key.Insert, [0xffff] = Key.Delete,
        [0xff8d] = Key.KeypadEnter,
    };

    public static void Attach(Gtk.Widget widget, EngineTerm term)
    {
        widget.SetFocusable(true);
        var im = Gtk.IMMulticontext.New();
        var keys = Gtk.EventControllerKey.New();
        keys.SetImContext(im);
        im.OnCommit += (_, e) => term.Send(e.Str);
        keys.OnKeyPressed += (_, e) =>
        {
            KeyModifiers mods = (e.State.HasFlag(Gdk.ModifierType.ShiftMask) ? KeyModifiers.Shift : 0)
                | (e.State.HasFlag(Gdk.ModifierType.AltMask) ? KeyModifiers.Alt : 0)
                | (e.State.HasFlag(Gdk.ModifierType.ControlMask) ? KeyModifiers.Control : 0);
            string bytes;
            if (Named.TryGetValue(e.Keyval, out Key key) || (e.Keyval is >= 0xffbe and <= 0xffc9 && (key = Key.F1 + (int)(e.Keyval - 0xffbe)) >= 0))
                lock (term.Gate) bytes = term.Terminal.GenerateKeyInput(key, mods);
            else if (Gdk.Functions.KeyvalToUnicode(e.Keyval) is var c and > 0 and < 0x10000)
                lock (term.Gate) bytes = term.Terminal.GenerateCharInput((char)c, mods);
            else
                return false;
            term.Send(bytes);
            return true;
        };
        widget.AddController(keys);

        double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
        bool down = false;
        var click = Gtk.GestureClick.New();
        click.SetButton(1);
        click.OnPressed += (_, e) => { down = true; widget.GrabFocus(); Mouse(term, e.X, e.Y, MouseEventType.Down); };
        click.OnReleased += (_, e) => { down = false; Mouse(term, e.X, e.Y, MouseEventType.Up); };
        widget.AddController(click);
        var drag = Gtk.GestureDrag.New();
        drag.OnDragBegin += (_, e) => { (x0, y0) = (e.StartX, e.StartY); };
        drag.OnDragUpdate += (_, e) =>
        {
            if (term.Terminal.MouseTrackingMode != MouseTrackingMode.None) return;
            (double w, double h) = term.Cell;
            term.Select((int)(x0 / w), (int)(y0 / h), true);
            term.Select((int)((x0 + e.OffsetX) / w), (int)((y0 + e.OffsetY) / h), false);
        };
        widget.AddController(drag);
        var motion = Gtk.EventControllerMotion.New();
        motion.OnMotion += (_, e) =>
        {
            (x1, y1) = (e.X, e.Y);
            if (term.Terminal.MouseTrackingMode is MouseTrackingMode.ButtonEvent or MouseTrackingMode.AnyEvent && down) Mouse(term, e.X, e.Y, MouseEventType.Drag);
        };
        widget.AddController(motion);
        var wheel = Gtk.EventControllerScroll.New(Gtk.EventControllerScrollFlags.Vertical);
        wheel.OnScroll += (_, e) =>
        {
            if (term.Terminal.MouseTrackingMode != MouseTrackingMode.None)
                Mouse(term, x1, y1, e.Dy > 0 ? MouseEventType.WheelDown : MouseEventType.WheelUp, e.Dy > 0 ? MouseButton.WheelDown : MouseButton.WheelUp);
            else
                term.Scroll((int)(e.Dy * 3));
            return true;
        };
        widget.AddController(wheel);
    }

    static void Mouse(EngineTerm term, double x, double y, MouseEventType type, MouseButton button = MouseButton.Left)
    {
        lock (term.Gate)
        {
            if (term.Terminal.MouseTrackingMode != MouseTrackingMode.None)
                term.Send(term.Terminal.GenerateMouseEvent(button, (int)(x / term.Cell.W), (int)(y / term.Cell.H), type));
        }
    }
}

/// <summary>Option A drawn with Cairo and Pango directly, from a handler of Saffron's own.</summary>
public sealed class DirectView : View { public required EngineTerm Term { get; init; } }

public sealed class DirectViewHandler() : GtkViewHandler<DirectView, Gtk.DrawingArea>(new PropertyMapper<DirectView, DirectViewHandler>(ViewMapper))
{
    Pango.Layout? _layout;
    Pango.FontDescription? _regular, _bold;

    protected override Gtk.DrawingArea CreatePlatformView()
    {
        EngineTerm term = VirtualView.Term;
        Gtk.DrawingArea area = AccessibleArea.New();
        area.SetDrawFunc((_, cr, width, height) =>
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_layout == null)
            {
                _layout = area.CreatePangoLayout("");
                _regular = Font(400);
                _bold = Font(600);
            }
            term.Fit(width, height);
            term.Snapshot();
            Source(cr, term.Colours.Background);
            cr.Paint();
            int ink = -1; bool? heavy = null;
            term.Paint(
                (x, y, w, colour) => { Source(cr, colour); ink = -1; cr.Rectangle(x, y, w, term.Cell.H); cr.Fill(); },
                (text, x, y, colour, bold) =>
                {
                    if (ink != colour) { Source(cr, colour); ink = colour; }
                    if (heavy != bold) { _layout.SetFontDescription(bold ? _bold : _regular); heavy = bold; }
                    _layout.SetText(text, -1);
                    cr.MoveTo(x, y + (term.Cell.H - Look.FontSize * 1.3) / 2);
                    PangoCairo.Functions.ShowLayout(cr, _layout);
                });
            term.DrawMs.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        });
        area.AddTickCallback((w, _) => { if (term.IsDirty) { w.QueueDraw(); if (Env.Get("GTK_A11Y", "none") != "none") { (string text, int caret) = term.Spoken(); AccessibleArea.Update(w, text, caret); } } return true; });
        EngineKeys.Attach(area, term);
        return area;
    }

    static Pango.FontDescription Font(int weight)
    {
        var d = Pango.FontDescription.New();
        d.SetFamily(Look.Family);
        d.SetAbsoluteSize(Look.FontSize * 1024);
        d.SetWeight((Pango.Weight)weight);
        return d;
    }

    static void Source(Cairo.Context cr, int rgb) => cr.SetSourceRgb((rgb >> 16 & 255) / 255.0, (rgb >> 8 & 255) / 255.0, (rgb & 255) / 255.0);
}

/// <summary>Option A drawn through MAUI's own ICanvas on a GraphicsView, as proposal 0001 has it.</summary>
public sealed class CanvasDrawable(EngineTerm term) : IDrawable
{
    static readonly Microsoft.Maui.Graphics.Font Mono = new(Look.Family), MonoBold = new(Look.Family, 600);

    public void Draw(ICanvas canvas, RectF area)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        term.Fit(area.Width, area.Height);
        term.Snapshot();
        canvas.FillColor = Rgb(term.Colours.Background);
        canvas.FillRectangle(area);
        canvas.FontSize = (float)Look.FontSize;
        term.Paint(
            (x, y, w, colour) => { canvas.FillColor = Rgb(colour); canvas.FillRectangle((float)x, (float)y, (float)w, (float)term.Cell.H); },
            (text, x, y, colour, bold) =>
            {
                canvas.FontColor = Rgb(colour);
                canvas.Font = bold ? MonoBold : Mono;
                canvas.DrawString(text, (float)x, (float)(y + (term.Cell.H - Look.FontSize * 1.3) / 2), HorizontalAlignment.Left);
            });
        term.DrawMs.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    static Color Rgb(int rgb) => Color.FromRgb(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);
}

/// <summary>Option C: VTE's own GTK4 widget behind a MAUI handler.</summary>
public sealed class VteView : View { public required VteTerm Term { get; init; } }

public sealed class VteViewHandler() : GtkViewHandler<VteView, Gtk.Widget>(new PropertyMapper<VteView, VteViewHandler>(ViewMapper))
{
    protected override Gtk.Widget CreatePlatformView()
    {
        nint native = VirtualView.Term.Create();
        // GirCore knows no VteTerminal, so the wrapper is of the nearest ancestor it does know: Gtk.Widget.
        return (Gtk.Widget)GObject.Internal.InstanceWrapper.WrapHandle<Gtk.Widget>(native, false);
    }
}

public sealed unsafe class VteTerm : ITerm
{
    nint _t;
    static VteTerm s_current = null!;
    public event Action<byte[]>? Input;
    public event Action<int, int>? SizeChanged { add { } remove { } } // VTE resizes its terminal itself
    public nint Native => _t;

    public nint Create()
    {
        s_current = this;
        _t = Vte.vte_terminal_new();
        var palette = stackalloc Vte.Rgba[16];
        for (int i = 0; i < 16; i++) palette[i] = Vte.Colour(Engine.Palette[i]);
        Vte.Rgba fg = Vte.Colour(Engine.Foreground), bg = Vte.Colour(Engine.Background), cursor = Vte.Colour(Engine.Cursor), highlight = Vte.Colour("#33506b");
        Vte.vte_terminal_set_colors(_t, &fg, &bg, palette, 16);
        Vte.vte_terminal_set_color_cursor(_t, &cursor);
        Vte.vte_terminal_set_color_cursor_foreground(_t, &bg);
        Vte.vte_terminal_set_color_highlight(_t, &highlight);
        nint font = Vte.pango_font_description_from_string(Look.Family);
        Vte.pango_font_description_set_absolute_size(font, Look.FontSize * 1024);
        Vte.vte_terminal_set_font(_t, font);
        Vte.vte_terminal_set_cell_height_scale(_t, double.Parse(Env.Get("SPIKE_VTE_SCALE", "1.2"), System.Globalization.CultureInfo.InvariantCulture));
        Vte.vte_terminal_set_scrollback_lines(_t, new CLong(10_000));
        Vte.vte_terminal_set_cursor_blink_mode(_t, 2);
        Vte.vte_terminal_set_audible_bell(_t, 0);
        Vte.vte_terminal_set_enable_sixel(_t, 0);
        Vte.vte_terminal_set_allow_hyperlink(_t, Env.Get("SPIKE_LOCKED", "1") == "1" ? 0 : 1);
        Vte.g_signal_connect_data(_t, "commit", (nint)(delegate* unmanaged<nint, byte*, uint, nint, void>)&OnCommit, 0, 0, 0);
        return _t;
    }

    [UnmanagedCallersOnly]
    static void OnCommit(nint t, byte* text, uint size, nint data) => s_current.Input?.Invoke(new ReadOnlySpan<byte>(text, (int)size).ToArray());

    public (int Cols, int Rows) Size => ((int)Vte.vte_terminal_get_column_count(_t).Value, (int)Vte.vte_terminal_get_row_count(_t).Value);
    public (double W, double H) Cell => (Vte.vte_terminal_get_char_width(_t).Value, Vte.vte_terminal_get_char_height(_t).Value);
    public int Lines => (int)Vte.gtk_adjustment_get_upper(Vte.gtk_scrollable_get_vadjustment(_t));
    public (int X, int Y) CursorCell { get { CLong c, r; Vte.vte_terminal_get_cursor_position(_t, &c, &r); return ((int)c.Value, (int)r.Value); } }

    public void Attach(PosixPty pty)
    {
        nint error;
        nint vte = Vte.vte_pty_new_foreign_sync(pty.Master, 0, &error);
        if (vte == 0) throw new InvalidOperationException("vte_pty_new_foreign_sync");
        Vte.vte_terminal_set_pty(_t, vte);
    }

    public void Feed(byte[] data) { fixed (byte* p = data) Vte.vte_terminal_feed(_t, p, data.Length); }
    public void Paste(string text) => Vte.vte_terminal_paste_text(_t, text);

    // The visible part. Rows of VTE's range calls count from the first line ever printed and its adjustment from the first
    // line kept, and no call relates the two once scrollback has been cleared, so this can't be asked row by row.
    public string[] Screen()
    {
        string[] lines = Vte.Take(Vte.vte_terminal_get_text_format(_t, 1)).Split('\n');
        return [.. lines.Select(l => l.TrimEnd()).Concat(Enumerable.Repeat("", Math.Max(0, Size.Rows - lines.Length))).Take(Size.Rows)];
    }

    public string Selection() => Vte.vte_terminal_get_text_selected(_t, 1) is var p and not 0 ? Vte.Take(p) : "";
}
