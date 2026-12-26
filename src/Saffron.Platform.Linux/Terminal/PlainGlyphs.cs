using System.Runtime.InteropServices;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>
/// The printable ASCII characters of one of the terminal's fonts, laid out once: most of what a program prints is these, and laying out each run anew took three quarters of a frame's time (feature 0045,
/// AC-7). In a font with one width for all, a run is their glyphs beside each other.
/// </summary>
internal sealed unsafe partial class PlainGlyphs
{
    public const char First = ' ';
    public const char Last = '~';
    public const int Count = Last - First + 1;

    private const string PangoLibrary = "libpango-1.0.so.0";
    private const string Gtk4 = "libgtk-4.so.1";
    private const string GObjectLibrary = "libgobject-2.0.so.0";

    private readonly GlyphInfo[] _glyphs;
    private readonly GlyphString* _run;
    private nint _font;

    private PlainGlyphs(nint font, GlyphInfo[] glyphs)
    {
        _font = g_object_ref(font);
        _glyphs = glyphs;
        _run = pango_glyph_string_new();
    }

    /// <summary>Every character, to be laid out in the font.</summary>
    public static string All { get; } = string.Create(Count, First, static (span, first) =>
    {
        for (int at = 0; at < span.Length; at++)
        {
            span[at] = (char)(first + at);
        }
    });

    /// <summary>
    /// Takes the glyphs from a layout of <see cref="All"/>; null when it isn't of one font with a glyph of one width for each: the runs are then laid out as other text is.
    /// </summary>
    public static PlainGlyphs? From(nint layout)
    {
        nint at = pango_layout_get_iter(layout);
        try
        {
            GlyphItem* only = pango_layout_iter_get_run_readonly(at);
            if (only is null || only->Glyphs->Count != Count || (pango_layout_iter_next_run(at) != 0 && pango_layout_iter_get_run_readonly(at) is not null))
            {
                return null;
            }

            GlyphInfo[] glyphs = new ReadOnlySpan<GlyphInfo>(only->Glyphs->Glyphs, Count).ToArray();
            return Array.TrueForAll(glyphs, glyph => glyph.Width == glyphs[0].Width) ? new PlainGlyphs(only->Item->Font, glyphs) : null;
        }
        finally
        {
            pango_layout_iter_free(at);
        }
    }

    /// <summary>The node of <paramref name="text"/>, printable ASCII, with its baseline's beginning at a point; 0 when there is nothing to see in it.</summary>
    /// <param name="colour">A GdkRGBA.</param>
    /// <param name="origin">A graphene_point_t.</param>
    public nint Node(string text, void* colour, void* origin)
    {
        pango_glyph_string_set_size(_run, text.Length);
        for (int at = 0; at < text.Length; at++)
        {
            _run->Glyphs[at] = _glyphs[text[at] - First];
            _run->Clusters[at] = at;
        }

        return gsk_text_node_new(_font, _run, colour, origin);
    }

    public void Release()
    {
        if (_font != 0)
        {
            pango_glyph_string_free(_run);
            g_object_unref(_font);
            _font = 0;
        }
    }

    /// <summary>PangoGlyphInfo.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GlyphInfo
    {
        public uint Glyph;
        public int Width;
        public int X;
        public int Y;
        public uint Attributes;
    }

    /// <summary>PangoGlyphString, as far as pango-glyph.h shows it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GlyphString
    {
        public int Count;
        public GlyphInfo* Glyphs;
        public int* Clusters;
    }

    /// <summary>The beginning of PangoItem, to its analysis's font.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Item
    {
        public int Offset;
        public int Length;
        public int Characters;
        public nint ShapeEngine;
        public nint LanguageEngine;
        public nint Font;
    }

    /// <summary>The beginning of PangoGlyphItem.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GlyphItem
    {
        public Item* Item;
        public GlyphString* Glyphs;
    }

    [LibraryImport(PangoLibrary)]
    private static partial nint pango_layout_get_iter(nint layout);

    [LibraryImport(PangoLibrary)]
    private static partial GlyphItem* pango_layout_iter_get_run_readonly(nint at);

    [LibraryImport(PangoLibrary)]
    private static partial int pango_layout_iter_next_run(nint at);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_iter_free(nint at);

    [LibraryImport(PangoLibrary)]
    private static partial GlyphString* pango_glyph_string_new();

    [LibraryImport(PangoLibrary)]
    private static partial void pango_glyph_string_set_size(GlyphString* glyphs, int size);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_glyph_string_free(GlyphString* glyphs);

    [LibraryImport(Gtk4)]
    private static partial nint gsk_text_node_new(nint font, GlyphString* glyphs, void* colour, void* origin);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_object_ref(nint instance);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_object_unref(nint instance);
}
