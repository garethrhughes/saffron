using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Spike.Terminal;

/// <summary>The part of libvte-2.91-gtk4 the spike needs. GirCore has no VTE package, so this is by hand.</summary>
internal static unsafe partial class Vte
{
    const string L = "vte-2.91-gtk4", G = "libgobject-2.0.so.0", Gtk4 = "libgtk-4.so.1", P = "libpango-1.0.so.0", Glib = "libglib-2.0.so.0";

    /// <summary>SPIKE_VTE names the unpacked library; a product would load the system's.</summary>
    [ModuleInitializer]
    internal static void Resolve() => NativeLibrary.SetDllImportResolver(typeof(Vte).Assembly, (name, _, _) =>
        name == L ? NativeLibrary.Load(Environment.GetEnvironmentVariable("SPIKE_VTE") ?? "libvte-2.91-gtk4.so.0") : 0);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rgba { public float R, G, B, A; }

    internal static Rgba Colour(string hex, float alpha = 1) => new()
    {
        R = Convert.ToInt32(hex[1..3], 16) / 255f, G = Convert.ToInt32(hex[3..5], 16) / 255f, B = Convert.ToInt32(hex[5..7], 16) / 255f, A = alpha,
    };

    [LibraryImport(L)] internal static partial nint vte_terminal_new();
    [LibraryImport(L)] internal static partial void vte_terminal_set_colors(nint t, Rgba* fg, Rgba* bg, Rgba* palette, nuint size);
    [LibraryImport(L)] internal static partial void vte_terminal_set_color_cursor(nint t, Rgba* c);
    [LibraryImport(L)] internal static partial void vte_terminal_set_color_cursor_foreground(nint t, Rgba* c);
    [LibraryImport(L)] internal static partial void vte_terminal_set_color_highlight(nint t, Rgba* c);
    [LibraryImport(L)] internal static partial void vte_terminal_set_font(nint t, nint desc);
    [LibraryImport(L)] internal static partial void vte_terminal_set_cell_height_scale(nint t, double scale);
    [LibraryImport(L)] internal static partial void vte_terminal_set_scrollback_lines(nint t, CLong lines);
    [LibraryImport(L)] internal static partial void vte_terminal_set_allow_hyperlink(nint t, int on);
    [LibraryImport(L)] internal static partial void vte_terminal_set_audible_bell(nint t, int on);
    [LibraryImport(L)] internal static partial void vte_terminal_set_cursor_blink_mode(nint t, int mode);
    [LibraryImport(L)] internal static partial void vte_terminal_set_enable_sixel(nint t, int on);
    [LibraryImport(L)] internal static partial CLong vte_terminal_get_char_width(nint t);
    [LibraryImport(L)] internal static partial CLong vte_terminal_get_char_height(nint t);
    [LibraryImport(L)] internal static partial CLong vte_terminal_get_column_count(nint t);
    [LibraryImport(L)] internal static partial CLong vte_terminal_get_row_count(nint t);
    [LibraryImport(L)] internal static partial void vte_terminal_get_cursor_position(nint t, CLong* col, CLong* row);
    [LibraryImport(L)] internal static partial void vte_terminal_feed(nint t, byte* data, nint length);
    [LibraryImport(L, StringMarshalling = StringMarshalling.Utf8)] internal static partial void vte_terminal_paste_text(nint t, string text);
    [LibraryImport(L)] internal static partial nint vte_terminal_get_text_format(nint t, int format);
    [LibraryImport(L)] internal static partial nint vte_terminal_get_text_selected(nint t, int format);
    [LibraryImport(L)] internal static partial nint vte_pty_new_foreign_sync(int fd, nint cancellable, nint* error);
    [LibraryImport(L)] internal static partial void vte_terminal_set_pty(nint t, nint pty);
    [LibraryImport(Gtk4)] internal static partial nint gtk_scrollable_get_vadjustment(nint scrollable);
    [LibraryImport(Gtk4)] internal static partial double gtk_adjustment_get_upper(nint a);
    [LibraryImport(G, StringMarshalling = StringMarshalling.Utf8)] internal static partial CULong g_signal_connect_data(nint o, string signal, nint handler, nint data, nint destroy, int flags);
    [LibraryImport(P, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint pango_font_description_from_string(string s);
    [LibraryImport(P)] internal static partial void pango_font_description_set_absolute_size(nint d, double size);
    [LibraryImport(Glib)] internal static partial void g_free(nint p);

    internal static string Take(nint utf8)
    {
        string text = Marshal.PtrToStringUTF8(utf8) ?? "";
        g_free(utf8);
        return text;
    }
}
