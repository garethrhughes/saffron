using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Spike.Terminal;

/// <summary>
/// A Gtk.DrawingArea of our own GType with the role "terminal" that implements GtkAccessibleText (GTK 4.14), so a screen reader
/// can read option A's screen. GirCore can't implement a GObject interface in C#, so the type is registered by hand.
/// </summary>
internal static unsafe partial class AccessibleArea
{
    const string Gtk4 = "libgtk-4.so.1", GObj = "libgobject-2.0.so.0", Glib = "libglib-2.0.so.0";
    const int TerminalRole = 84, Insert = 0, Remove = 1;

    [StructLayout(LayoutKind.Sequential)] struct TypeQuery { public nuint Type; public nint Name; public uint ClassSize, InstanceSize; }
    [StructLayout(LayoutKind.Sequential)] struct InterfaceInfo { public nint Init, Finalize, Data; }

    static nuint s_type;
    static string s_text = "";   // one terminal in the spike; a product would look it up by instance
    static uint s_caret;

    public static Gtk.DrawingArea New()
    {
        if (s_type == 0)
        {
            nuint parent = gtk_drawing_area_get_type();
            TypeQuery q;
            g_type_query(parent, &q);
            s_type = g_type_register_static_simple(parent, "SpikeTerminalArea", q.ClassSize, (nint)(delegate* unmanaged<nint, nint, void>)&ClassInit, q.InstanceSize, 0, 0);
            var info = new InterfaceInfo { Init = (nint)(delegate* unmanaged<nint*, nint, void>)&InterfaceInit };
            g_type_add_interface_static(s_type, gtk_accessible_text_get_type(), &info);
        }
        return (Gtk.DrawingArea)GObject.Internal.InstanceWrapper.WrapHandle<Gtk.DrawingArea>(g_object_new(s_type, 0), false);
    }

    /// <summary>Tells the reader what changed: the span between the common start and the common end of the two texts.</summary>
    public static void Update(Gtk.Widget widget, string text, int caret)
    {
        nint self = widget.Handle.DangerousGetHandle();
        if (text != s_text)
        {
            string old = s_text;
            int from = 0, tail = 0, shorter = Math.Min(old.Length, text.Length);
            while (from < shorter && old[from] == text[from]) from++;
            while (tail < shorter - from && old[^(tail + 1)] == text[^(tail + 1)]) tail++;
            if (old.Length - tail > from) gtk_accessible_text_update_contents(self, Remove, (uint)from, (uint)(old.Length - tail));
            s_text = text;
            if (text.Length - tail > from) gtk_accessible_text_update_contents(self, Insert, (uint)from, (uint)(text.Length - tail));
        }
        if (s_caret != caret)
        {
            s_caret = (uint)caret;
            gtk_accessible_text_update_caret_position(self);
        }
    }

    [UnmanagedCallersOnly] static void ClassInit(nint klass, nint data) => gtk_widget_class_set_accessible_role(klass, TerminalRole);

    [UnmanagedCallersOnly]
    static void InterfaceInit(nint* table, nint data)
    {
        // GtkAccessibleTextInterface: two words of GTypeInterface, then the functions in order.
        table[2] = (nint)(delegate* unmanaged<nint, uint, uint, nint>)&Contents;
        table[3] = (nint)(delegate* unmanaged<nint, uint, int, uint*, uint*, nint>)&ContentsAt;
        table[4] = (nint)(delegate* unmanaged<nint, uint>)&Caret;
    }

    [UnmanagedCallersOnly] static nint Contents(nint self, uint start, uint end) => Bytes((int)Math.Min(start, (uint)s_text.Length), (int)Math.Min(end, (uint)s_text.Length));
    [UnmanagedCallersOnly] static uint Caret(nint self) => s_caret;

    [UnmanagedCallersOnly]
    static nint ContentsAt(nint self, uint offset, int granularity, uint* start, uint* end)
    {
        int at = (int)Math.Min(offset, (uint)s_text.Length), from = at, to = Math.Min(at + 1, s_text.Length);
        if (granularity != 0) // a word for 1, a line for the rest
        {
            Func<char, bool> stop = granularity == 1 ? char.IsWhiteSpace : c => c == '\n';
            while (from > 0 && !stop(s_text[from - 1])) from--;
            to = at;
            while (to < s_text.Length && !stop(s_text[to])) to++;
        }
        (*start, *end) = ((uint)from, (uint)to);
        return Bytes(from, to);
    }

    static nint Bytes(int from, int to)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(from < to ? s_text[from..to] : "");
        byte* copy = (byte*)g_malloc((nuint)utf8.Length + 1);
        utf8.CopyTo(new Span<byte>(copy, utf8.Length));
        copy[utf8.Length] = 0;
        return g_bytes_new_take(copy, (nuint)utf8.Length);
    }

    [LibraryImport(Gtk4)] private static partial nuint gtk_drawing_area_get_type();
    [LibraryImport(Gtk4)] private static partial nuint gtk_accessible_text_get_type();
    [LibraryImport(Gtk4)] private static partial void gtk_widget_class_set_accessible_role(nint klass, int role);
    [LibraryImport(Gtk4)] private static partial void gtk_accessible_text_update_contents(nint self, int change, uint start, uint end);
    [LibraryImport(Gtk4)] private static partial void gtk_accessible_text_update_caret_position(nint self);
    [LibraryImport(GObj)] private static partial void g_type_query(nuint type, TypeQuery* query);
    [LibraryImport(GObj, StringMarshalling = StringMarshalling.Utf8)] private static partial nuint g_type_register_static_simple(nuint parent, string name, uint classSize, nint classInit, uint instanceSize, nint instanceInit, int flags);
    [LibraryImport(GObj)] private static partial void g_type_add_interface_static(nuint type, nuint interfaceType, InterfaceInfo* info);
    [LibraryImport(GObj)] private static partial nint g_object_new(nuint type, nint none);
    [LibraryImport(Glib)] private static partial void* g_malloc(nuint size);
    [LibraryImport(Glib)] private static partial nint g_bytes_new_take(void* data, nuint size);
}
