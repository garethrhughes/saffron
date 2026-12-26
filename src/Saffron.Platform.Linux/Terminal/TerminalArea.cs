using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>What GTK asks of a <see cref="TerminalArea"/>, on its main thread.</summary>
internal interface ITerminalAreaOwner
{
    void Snapshot(nint snapshot);

    /// <summary>The text as it is now, for a screen reader.</summary>
    SpokenText Read();
}

/// <summary>
/// A widget of Saffron's own: a <c>GtkDrawingArea</c> that draws itself with render nodes, has the role "terminal" and implements <c>GtkAccessibleText</c>, so a screen reader can read it
/// (feature 0045, AC-12). GirCore 0.8.1 can neither override a virtual function nor implement an interface, so the type is registered with GObject by hand. The .deb takes GTK 4.14, the
/// first with that interface; with an older one the terminal works and has only its name for a screen reader. No exception passes from here to GTK.
/// </summary>
internal static unsafe partial class TerminalArea
{
    private const string Gtk4 = "libgtk-4.so.1";
    private const string GObjectLibrary = "libgobject-2.0.so.0";
    private const string GLibLibrary = "libglib-2.0.so.0";

    /// <summary>Where <c>snapshot</c> is in GtkWidgetClass (gtkwidget.h); a test compares it with GirCore's own layout.</summary>
    internal const int SnapshotOffset = 320;

    // gtkenums.h and gtkaccessibletext.h.
    private const int TerminalRole = 84;
    private const int FirstMinorWithText = 14;
    private const int Insert = 0;
    private const int Remove = 1;

    private static readonly Dictionary<nint, ITerminalAreaOwner> Owners = [];
    private static nuint _type;

    private static bool HasText { get; } = Gtk.Functions.GetMinorVersion() >= FirstMinorWithText || Gtk.Functions.GetMajorVersion() > 4;

    /// <summary>How many of the widgets GObject still has: for the leak check.</summary>
    public static int Living { get; private set; }

    public static Gtk.DrawingArea New(ITerminalAreaOwner owner)
    {
        if (_type == 0)
        {
            _type = Register();
        }

        nint native = g_object_new(_type, 0);
        Owners.Add(native, owner);
        Living++;
        g_object_weak_ref(native, (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnGone, 0);
        return (Gtk.DrawingArea)GObject.Internal.InstanceWrapper.WrapHandle<Gtk.DrawingArea>(native, false);
    }

    /// <summary>The widget is let go of: GTK may ask it for a while yet, and gets nothing.</summary>
    public static void Forget(Gtk.Widget widget) => Owners.Remove(widget.Handle.DangerousGetHandle());

    public static bool IsTerminal(Gtk.Widget? widget) => widget is not null && Owners.ContainsKey(widget.Handle.DangerousGetHandle());

    /// <summary>Tells a screen reader of a change.</summary>
    public static void Tell(Gtk.Widget widget, TextEdit edit)
    {
        if (HasText)
        {
            gtk_accessible_text_update_contents(widget.Handle.DangerousGetHandle(), edit.IsInsert ? Insert : Remove, (uint)edit.Start, (uint)edit.End);
        }
    }

    public static void TellCaret(Gtk.Widget widget)
    {
        if (HasText)
        {
            gtk_accessible_text_update_caret_position(widget.Handle.DangerousGetHandle());
        }
    }

    private static nuint Register()
    {
        nuint parent = gtk_drawing_area_get_type();
        TypeQuery query;
        g_type_query(parent, &query);
        nuint type = g_type_register_static_simple(
            parent, "SaffronTerminalArea", query.ClassSize, (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&ClassInit, query.InstanceSize, 0, 0);
        if (HasText)
        {
            InterfaceInfo text = new() { Init = (nint)(delegate* unmanaged[Cdecl]<nint*, nint, void>)&TextInit };
            g_type_add_interface_static(type, gtk_accessible_text_get_type(), &text);
        }

        return type;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnGone(nint data, nint native)
    {
        Living--;

        // One that nobody let go of: the next widget can have its address.
        Owners.Remove(native);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ClassInit(nint widgetClass, nint data)
    {
        *(nint*)(widgetClass + SnapshotOffset) = (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnSnapshot;
        if (HasText)
        {
            gtk_widget_class_set_accessible_role(widgetClass, TerminalRole);
        }
    }

    // GtkAccessibleTextInterface: GTypeInterface's two words, then its functions in order. GTK has filled in the rest.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void TextInit(nint* table, nint data)
    {
        table[2] = (nint)(delegate* unmanaged[Cdecl]<nint, uint, uint, nint>)&OnContents;
        table[3] = (nint)(delegate* unmanaged[Cdecl]<nint, uint, int, uint*, uint*, nint>)&OnContentsAt;
        table[4] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&OnCaret;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSnapshot(nint self, nint snapshot)
    {
        try
        {
            if (Owners.TryGetValue(self, out ITerminalAreaOwner? owner))
            {
                owner.Snapshot(snapshot);
            }
        }
        catch (Exception)
        {
            // GTK can't take one, and its text could be the user's: this frame is not drawn.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint OnContents(nint self, uint start, uint end)
    {
        try
        {
            return Bytes(TextOf(self)?.Slice(start, end));
        }
        catch (Exception)
        {
            return Bytes(null);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint OnContentsAt(nint self, uint offset, int part, uint* start, uint* end)
    {
        (*start, *end) = (0, 0);
        try
        {
            (string text, int from, int to) = TextOf(self)?.At(offset, (TextPart)part) ?? (string.Empty, 0, 0);
            nint bytes = Bytes(text);
            (*start, *end) = ((uint)from, (uint)to);
            return bytes;
        }
        catch (Exception)
        {
            return Bytes(null);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint OnCaret(nint self)
    {
        try
        {
            return (uint)(TextOf(self)?.Caret ?? 0);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static SpokenText? TextOf(nint self) => Owners.TryGetValue(self, out ITerminalAreaOwner? owner) ? owner.Read() : null;

    // GTK reads it as a string, so it ends in a zero that isn't counted.
    private static nint Bytes(string? text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes((text ?? string.Empty) + '\0');
        fixed (byte* start = bytes)
        {
            nint counted = g_bytes_new(start, (nuint)bytes.Length);
            nint part = g_bytes_new_from_bytes(counted, 0, (nuint)bytes.Length - 1);
            g_bytes_unref(counted);
            return part;
        }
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
    private struct InterfaceInfo
    {
        public nint Init;
        public nint Finalize;
        public nint Data;
    }

    [LibraryImport(Gtk4)]
    private static partial nuint gtk_drawing_area_get_type();

    [LibraryImport(Gtk4)]
    private static partial nuint gtk_accessible_text_get_type();

    [LibraryImport(Gtk4)]
    private static partial void gtk_widget_class_set_accessible_role(nint widgetClass, int role);

    [LibraryImport(Gtk4)]
    private static partial void gtk_accessible_text_update_contents(nint self, int change, uint start, uint end);

    [LibraryImport(Gtk4)]
    private static partial void gtk_accessible_text_update_caret_position(nint self);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_type_query(nuint type, TypeQuery* query);

    [LibraryImport(GObjectLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nuint g_type_register_static_simple(nuint parent, string name, uint classSize, nint classInit, uint instanceSize, nint instanceInit, int flags);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_type_add_interface_static(nuint type, nuint interfaceType, InterfaceInfo* info);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_object_new(nuint type, nint none);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_object_weak_ref(nint instance, nint notify, nint data);

    [LibraryImport(GLibLibrary)]
    private static partial nint g_bytes_new(byte* data, nuint size);

    [LibraryImport(GLibLibrary)]
    private static partial nint g_bytes_new_from_bytes(nint bytes, nuint offset, nuint length);

    [LibraryImport(GLibLibrary)]
    private static partial void g_bytes_unref(nint bytes);
}

/// <summary>For the leak check of the fidelity hooks.</summary>
public static class TerminalWidgets
{
    /// <summary>How many terminals' widgets are not gone.</summary>
    public static int Living => TerminalArea.Living;
}
