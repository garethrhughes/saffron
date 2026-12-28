using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// GTK's label selects its own text and no other's, puts it on the primary selection by itself, and draws nothing that it is told. A thread's selection runs over many labels, and
/// is kept by the UI (feature 0048): a label of this type, GTK's own with its drawing taken over, is told which of its letters are selected, and draws them on their ground and
/// in their ink. It is laid out and measured as any other label. GirCore 0.8.1 can't override a virtual function, so the type is registered with GObject by hand, as the
/// terminal's is. A label that isn't selectable can't be a keyboard stop in GTK, and holds the keyboard up all the same; this one can be one.
/// Stays until GTK has a selection over several widgets. No exception passes from here to GTK, and nothing here writes a label's text anywhere.
/// </summary>
public static unsafe partial class SelectionEndsWithItsLabel
{
    /// <summary>Where these are in GtkWidgetClass (gtkwidget.h); a test compares them with GirCore's own layout.</summary>
    internal const int GrabFocusOffset = 248;
    internal const int FocusOffset = 256;
    internal const int SnapshotOffset = 320;

    private const string Gtk4 = "libgtk-4.so.1";
    private const string GObjectLibrary = "libgobject-2.0.so.0";
    private const string PangoLibrary = "libpango-1.0.so.0";

    // PangoLayoutLine's ranges are pairs of ints.
    private const int RangeSize = 2;

    // Past the text on every side: what a letter has outside its own line's box belongs to the line.
    private const float Beyond = 4_096;

    // pango-attributes.h: what gives letters a colour of their own.
    private const int Foreground = 9;
    private const int UnderlineColour = 18;
    private const int StrikethroughColour = 19;
    private const int ForegroundAlpha = 24;

    private static readonly Dictionary<nint, Selected> Labels = [];
    private static nuint _type;
    private static bool _isRefused;
    private static nint _labelClass;
    private static nint _widgetClass;
    private static Rgba _ground;
    private static Rgba _ink;

    /// <summary>The ground behind selected letters and their one ink. The head gives the theme's, and again as it changes.</summary>
    public static void SetColours(Gdk.RGBA ground, Gdk.RGBA ink)
    {
        (_ground, _ink) = (Of(ground), Of(ink));
        foreach (nint label in Labels.Keys)
        {
            gtk_widget_queue_draw(label);
        }

        static Rgba Of(Gdk.RGBA colour) => new() { Red = colour.Red, Green = colour.Green, Blue = colour.Blue, Alpha = colour.Alpha };
    }

    /// <summary>A label of this type; null where GObject won't have it, and the plain one does everything but this.</summary>
    public static Gtk.Label? New()
    {
        if (_type == 0 && !_isRefused)
        {
            _type = Register();
            _isRefused = _type == 0;
        }

        if (_isRefused)
        {
            return null;
        }

        // As the backend makes its own.
        Gtk.Label label = (Gtk.Label)GObject.Internal.InstanceWrapper.WrapHandle<Gtk.Label>(g_object_new(_type, 0), false);
        label.SetWrap(true);
        return label;
    }

    /// <summary>Has <paramref name="label"/> draw these letters as selected; null for none.</summary>
    /// <param name="of">Says which labels stand in one line with it: the ground is as high as the highest of them.</param>
    public static void Show(Gtk.Label label, TextPart? letters, IPartOfSelection? of = null)
    {
        nint native = label.Handle.DangerousGetHandle();
        bool had = Labels.TryGetValue(native, out Selected? selected);
        if (letters is not { Length: > 0 } part)
        {
            if (had)
            {
                Labels.Remove(native);
                g_object_weak_unref(native, Gone, 0);
                selected!.LetGo();
                gtk_widget_queue_draw(native);
            }

            return;
        }

        if (!had)
        {
            selected = new Selected();
            Labels.Add(native, selected);
            g_object_weak_ref(native, Gone, 0);
        }

        selected!.Of = of is null ? null : new WeakReference<IPartOfSelection>(of);
        if (selected.Letters != part)
        {
            selected.Letters = part;
            gtk_widget_queue_draw(native);
        }
    }

    // One for each label in Labels, for as long as it is there.
    private static nint Gone => (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnGone;

    /// <summary>The letters <paramref name="label"/> draws as selected.</summary>
    public static TextPart? Shown(Gtk.Label label) => Labels.TryGetValue(label.Handle.DangerousGetHandle(), out Selected? selected) ? selected.Letters : null;

    /// <summary>The place between two letters nearest to a point in the label, and the letter the point is on (-1 beside the text).</summary>
    public static (int Letter, int On) LetterAt(Gtk.Label label, double x, double y)
    {
        nint native = label.Handle.DangerousGetHandle();
        nint layout = gtk_label_get_layout(native);
        gtk_label_get_layout_offsets(native, out int left, out int top);
        bool isOn = pango_layout_xy_to_index(layout, InPango(x - left), InPango(y - top), out int at, out int trailing);
        ReadOnlySpan<byte> text = TextOf(layout);
        int letter = Encoding.UTF8.GetCharCount(text[..at]);

        // Pango counts what is after a wide place in characters: as many as the whole of what looks like one letter has.
        int end = at;
        for (int passed = 0; passed < trailing && end < text.Length; passed++)
        {
            _ = Rune.DecodeFromUtf8(text[end..], out _, out int length);
            end += length;
        }

        return (letter + Encoding.UTF8.GetCharCount(text[at..end]), isOn ? letter : -1);
    }

    /// <summary>Where the place before a letter is, in the label.</summary>
    public static TextPartBox PlaceOf(Gtk.Label label, int letter)
    {
        nint native = label.Handle.DangerousGetHandle();
        nint layout = gtk_label_get_layout(native);
        gtk_label_get_layout_offsets(native, out int left, out int top);
        Rectangle place;
        pango_layout_get_cursor_pos(layout, BytesBefore(TextOf(layout), letter), &place, 0);
        return new TextPartBox(left + InPixels(place.X), top + InPixels(place.Y), 0, InPixels(place.Height));
    }

    /// <summary>The boxes of the ground behind the letters, in the label's own space: for each line, one for each run in one direction.</summary>
    internal static IReadOnlyList<TextPartBox> Boxes(Gtk.Label label, TextPart letters)
    {
        nint native = label.Handle.DangerousGetHandle();
        gtk_label_get_layout_offsets(native, out int left, out int top);
        List<Line> lines = LinesOf(gtk_label_get_layout(native), letters);
        (float Top, float Bottom)? all = Labels.TryGetValue(native, out Selected? selected) ? HeightOfItsLine(native, top, lines, selected) : null;
        return
        [
            .. lines.SelectMany(line =>
            {
                (float from, float to) = all ?? (line.Top, line.Bottom);
                return line.Ranges.Select(range => new TextPartBox(left + range.From, top + from, range.To - range.From, to - from));
            }),
        ];
    }

    // From the top of the highest line of text beside the label's own, to the bottom of it, in the label's layout; null when that has several lines, or nothing beside it is higher.
    // Asked for as it is drawn: only then is each where it stays.
    private static (float Top, float Bottom)? HeightOfItsLine(nint label, int offset, List<Line> lines, Selected selected)
    {
        if (lines is not [Line own] || selected.Of?.TryGetTarget(out IPartOfSelection? of) != true || of is null)
        {
            return null;
        }

        (float Top, float Bottom)? highest = null;
        float most = own.Bottom - own.Top;
        foreach (IPartOfSelection other in of.InItsLine)
        {
            if ((other as Microsoft.Maui.IView)?.Handler?.PlatformView is not Gtk.Label { Handle: { IsInvalid: false } handle })
            {
                continue;
            }

            nint beside = handle.DangerousGetHandle();
            nint layout = beside == label || gtk_widget_is_visible(beside) == 0 ? 0 : gtk_label_get_layout(beside);
            if (layout == 0 || pango_layout_get_line_count(layout) != 1)
            {
                continue;
            }

            Line line = LinesOf(layout, default)[0];
            gtk_label_get_layout_offsets(beside, out _, out int top);
            Point from = new() { Y = top };
            Point to;
            if (line.Bottom - line.Top > most && gtk_widget_compute_point(beside, label, &from, &to) != 0)
            {
                most = line.Bottom - line.Top;
                highest = (to.Y - offset + line.Top, to.Y - offset + line.Bottom);
            }
        }

        return highest;
    }

    private static nuint Register()
    {
        nuint label = gtk_label_get_type();
        TypeQuery query;
        g_type_query(label, &query);
        _labelClass = g_type_class_ref(label);
        _widgetClass = g_type_class_ref(gtk_widget_get_type());
        return g_type_register_static_simple(label, "SaffronSelectedLabel", query.ClassSize, (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&ClassInit, query.InstanceSize, 0, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ClassInit(nint widgetClass, nint data)
    {
        *(nint*)(widgetClass + SnapshotOffset) = (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnSnapshot;
        *(nint*)(widgetClass + FocusOffset) = (nint)(delegate* unmanaged[Cdecl]<nint, int, int>)&OnFocus;
        *(nint*)(widgetClass + GrabFocusOffset) = (nint)(delegate* unmanaged[Cdecl]<nint, int>)&OnGrabFocus;
    }

    // The next label can have its address.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnGone(nint data, nint native)
    {
        if (Labels.Remove(native, out Selected? selected))
        {
            selected.LetGo();
        }
    }

    // GTK's own label answers for a label that selects by itself; for one that doesn't it says that it took the keyboard, and doesn't.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnFocus(nint self, int direction) =>
        ((delegate* unmanaged[Cdecl]<nint, int, int>)Function(self, FocusOffset))(self, direction);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnGrabFocus(nint self) => ((delegate* unmanaged[Cdecl]<nint, int>)Function(self, GrabFocusOffset))(self);

    private static nint Function(nint label, int offset) => *(nint*)((gtk_label_get_selectable(label) != 0 ? _labelClass : _widgetClass) + offset);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSnapshot(nint self, nint snapshot)
    {
        try
        {
            if (Labels.TryGetValue(self, out Selected? selected))
            {
                Draw(self, snapshot, selected);
                return;
            }
        }
        catch (Exception)
        {
            // GTK can't take one, and what it says could be the user's text.
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)(*(nint*)(_labelClass + SnapshotOffset)))(self, snapshot);
    }

    // The ground, then the text twice: in its own colours outside the selection, and in the one ink inside it. Never one over the other, as a letter's edge would be darker.
    private static void Draw(nint label, nint snapshot, Selected selected)
    {
        nint layout = gtk_label_get_layout(label);
        gtk_label_get_layout_offsets(label, out int left, out int top);
        List<Line> lines = LinesOf(layout, selected.Letters);
        Rgba own;
        gtk_widget_get_color(label, &own);
        Point corner = new() { X = left, Y = top };
        gtk_snapshot_save(snapshot);
        gtk_snapshot_translate(snapshot, &corner);
        Rgba ground = _ground;
        (float Top, float Bottom)? all = HeightOfItsLine(label, top, lines, selected);
        foreach (Line line in lines)
        {
            (float over, float under) = all ?? (line.Top, line.Bottom);
            foreach ((float from, float to) in line.Ranges)
            {
                Rect box = new() { X = from, Y = over, Width = to - from, Height = under - over };
                gtk_snapshot_append_color(snapshot, &ground, &box);
            }
        }

        nint inked = selected.InOneInk(layout);
        Rgba ink = _ink;
        foreach ((Rect clip, bool isSelected) in Clips(lines))
        {
            Rect part = clip;
            gtk_snapshot_push_clip(snapshot, &part);
            gtk_snapshot_append_layout(snapshot, isSelected ? inked : layout, isSelected ? &ink : &own);
            gtk_snapshot_pop(snapshot);
        }

        gtk_snapshot_restore(snapshot);
    }

    // A block of whole lines is one part, however many it has: each part draws the layout once.
    private static IEnumerable<(Rect Clip, bool IsSelected)> Clips(List<Line> lines)
    {
        float from = -Beyond;
        for (int index = 0; index < lines.Count;)
        {
            Line line = lines[index];
            int next = index + 1;
            while (line.Is is not Part.Some && next < lines.Count && lines[next].Is == line.Is)
            {
                next++;
            }

            float to = next == lines.Count ? lines[^1].Bottom + Beyond : lines[next].Top;
            if (line.Is is not Part.Some)
            {
                yield return (Across(-Beyond, line.Width + Beyond), line.Is == Part.All);
            }
            else
            {
                float at = -Beyond;
                foreach ((float first, float last) in line.Ranges.OrderBy(range => range.From))
                {
                    if (first > at)
                    {
                        yield return (Across(at, first), false);
                    }

                    yield return (Across(first, last), true);
                    at = last;
                }

                yield return (Across(at, line.Width + Beyond), false);
            }

            (from, index) = (to, next);

            Rect Across(float x, float end) => new() { X = x, Y = from, Width = end - x, Height = to - from };
        }
    }

    private static List<Line> LinesOf(nint layout, TextPart letters)
    {
        ReadOnlySpan<byte> text = TextOf(layout);
        int first = BytesBefore(text, letters.Start);
        int end = BytesBefore(text, letters.Start + letters.Length);
        pango_layout_get_pixel_size(layout, out int width, out _);
        List<Line> lines = [];
        nint iter = pango_layout_get_iter(layout);
        try
        {
            do
            {
                nint line = pango_layout_iter_get_line_readonly(iter);
                int from = pango_layout_line_get_start_index(line);
                int to = from + pango_layout_line_get_length(line);
                pango_layout_iter_get_line_yrange(iter, out int top, out int bottom);

                // At whole pixels: two boxes that each cover a part of one row of pixels show a seam.
                (float y, float under) = ((float)Math.Round(InPixels(top)), (float)Math.Round(InPixels(bottom)));
                bool isIn = first < to && end > from;
                Part part = !isIn ? (from == to && first <= from && end > from ? Part.All : Part.None) : first <= from && end >= to ? Part.All : Part.Some;
                lines.Add(new Line(y, under, width, part, isIn ? RangesOf(line, Math.Max(from, first), Math.Min(to, end)) : []));
            }
            while (pango_layout_iter_next_line(iter));
        }
        finally
        {
            pango_layout_iter_free(iter);
        }

        return lines;
    }

    // Asked for no more than the line has: a range that goes past its end reaches to the edge of the layout.
    private static (float From, float To)[] RangesOf(nint line, int first, int end)
    {
        pango_layout_line_get_x_ranges(line, first, end, out nint ranges, out int count);
        try
        {
            ReadOnlySpan<int> places = new((void*)ranges, count * RangeSize);
            List<(float, float)> found = [];
            for (int range = 0; range < count; range++)
            {
                (int from, int to) = (places[range * RangeSize], places[(range * RangeSize) + 1]);
                if (to > from)
                {
                    found.Add(((float)InPixels(from), (float)InPixels(to)));
                }
            }

            return [.. found];
        }
        finally
        {
            g_free(ranges);
        }
    }

    private static ReadOnlySpan<byte> TextOf(nint layout) => MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)pango_layout_get_text(layout));

    private static int BytesBefore(ReadOnlySpan<byte> text, int letters)
    {
        int at = 0;
        for (int passed = 0; passed < letters && at < text.Length;)
        {
            _ = Rune.DecodeFromUtf8(text[at..], out Rune rune, out int length);
            passed += rune.Utf16SequenceLength;
            at += length;
        }

        return at;
    }

    private static int InPango(double pixels) => (int)(pixels * Pango.Constants.SCALE);

    private static double InPixels(int units) => (double)units / Pango.Constants.SCALE;

    private enum Part
    {
        None,
        Some,
        All,
    }

    private sealed record Line(float Top, float Bottom, float Width, Part Is, (float From, float To)[] Ranges);

    private sealed class Selected
    {
        // The label's layout without the colours of its own letters, made once for what the layout is: with a colour for a range it would be laid out again for each move.
        private nint _of;
        private uint _serial;
        private nint _inOneInk;

        public TextPart Letters { get; set; }

        // Weak: Labels is there as long as the app is.
        public WeakReference<IPartOfSelection>? Of { get; set; }

        public nint InOneInk(nint layout)
        {
            uint serial = pango_layout_get_serial(layout);
            if (_of != layout || _serial != serial)
            {
                LetGo();
                _of = g_object_ref(layout);
                _serial = serial;
                _inOneInk = WithoutColours(layout);
            }

            return _inOneInk == 0 ? layout : _inOneInk;
        }

        public void LetGo()
        {
            foreach (nint held in new[] { _of, _inOneInk })
            {
                if (held != 0)
                {
                    g_object_unref(held);
                }
            }

            (_of, _inOneInk) = (0, 0);
        }

        private static nint WithoutColours(nint layout)
        {
            nint attributes = pango_layout_get_attributes(layout);
            if (attributes == 0)
            {
                return 0;
            }

            nint rest = pango_attr_list_copy(attributes);
            nint colours = pango_attr_list_filter(rest, (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&IsColour, 0);
            nint plain = 0;
            if (colours != 0)
            {
                pango_attr_list_unref(colours);
                plain = pango_layout_copy(layout);
                pango_layout_set_attributes(plain, rest);
            }

            pango_attr_list_unref(rest);
            return plain;
        }

        // PangoAttribute begins with its class, and that with its type.
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int IsColour(nint attribute, nint data) => **(int**)attribute is Foreground or UnderlineColour or StrikethroughColour or ForegroundAlpha ? 1 : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TypeQuery
    {
        public nuint Type;
        public nint Name;
        public uint ClassSize;
        public uint InstanceSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rgba
    {
        public float Red;
        public float Green;
        public float Blue;
        public float Alpha;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public float X;
        public float Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }

    [LibraryImport(Gtk4)]
    private static partial nuint gtk_label_get_type();

    [LibraryImport(Gtk4)]
    private static partial nuint gtk_widget_get_type();

    [LibraryImport(Gtk4)]
    private static partial int gtk_label_get_selectable(nint self);

    [LibraryImport(Gtk4)]
    private static partial nint gtk_label_get_layout(nint self);

    [LibraryImport(Gtk4)]
    private static partial void gtk_label_get_layout_offsets(nint self, out int x, out int y);

    [LibraryImport(Gtk4)]
    private static partial void gtk_widget_queue_draw(nint self);

    [LibraryImport(Gtk4)]
    private static partial int gtk_widget_is_visible(nint self);

    [LibraryImport(Gtk4)]
    private static partial int gtk_widget_compute_point(nint self, nint target, Point* point, Point* found);

    [LibraryImport(Gtk4)]
    private static partial void gtk_widget_get_color(nint self, Rgba* colour);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_save(nint self);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_restore(nint self);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_translate(nint self, Point* point);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_push_clip(nint self, Rect* bounds);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_pop(nint self);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_append_color(nint self, Rgba* colour, Rect* bounds);

    [LibraryImport(Gtk4)]
    private static partial void gtk_snapshot_append_layout(nint self, nint layout, Rgba* colour);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_type_query(nuint type, TypeQuery* query);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_type_class_ref(nuint type);

    [LibraryImport(GObjectLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nuint g_type_register_static_simple(nuint parent, string name, uint classSize, nint classInit, uint instanceSize, nint instanceInit, uint flags);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_object_new(nuint type, nint end);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_object_ref(nint self);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_object_unref(nint self);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_object_weak_ref(nint self, nint notify, nint data);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_object_weak_unref(nint self, nint notify, nint data);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_free(nint memory);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_layout_get_text(nint layout);

    [LibraryImport(PangoLibrary)]
    private static partial int pango_layout_get_line_count(nint layout);

    [LibraryImport(PangoLibrary)]
    private static partial uint pango_layout_get_serial(nint layout);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_layout_copy(nint layout);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_layout_get_attributes(nint layout);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_set_attributes(nint layout, nint attributes);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_attr_list_copy(nint list);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_attr_list_filter(nint list, nint matches, nint data);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_attr_list_unref(nint list);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_get_pixel_size(nint layout, out int width, out int height);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_get_cursor_pos(nint layout, int index, Rectangle* strong, nint weak);

    [LibraryImport(PangoLibrary)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool pango_layout_xy_to_index(nint layout, int x, int y, out int index, out int trailing);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_layout_get_iter(nint layout);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_iter_free(nint iter);

    [LibraryImport(PangoLibrary)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool pango_layout_iter_next_line(nint iter);

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_layout_iter_get_line_readonly(nint iter);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_iter_get_line_yrange(nint iter, out int top, out int bottom);

    [LibraryImport(PangoLibrary)]
    private static partial int pango_layout_line_get_start_index(nint line);

    [LibraryImport(PangoLibrary)]
    private static partial int pango_layout_line_get_length(nint line);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_line_get_x_ranges(nint line, int start, int end, out nint ranges, out int count);
}
