using System.Runtime.InteropServices;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// GTK for the tests that use the real thing. The binding's own start (<c>Gtk.Module.Initialize</c>) calls <c>gtk_init</c>, which ends the process where
/// there is no display, as in CI's test job. So the library is asked first: with a display GTK is started, without one it is only found, which is enough
/// for what is no widget (a text buffer).
/// </summary>
internal static class GtkLibrary
{
    private const string Name = "libgtk-4.so.1";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InitCheck();

    /// <summary>Whether there is a display, so that widgets can be made. Reading it makes the library ready.</summary>
    public static bool HasDisplay { get; } = Start();

    /// <summary>Whether that display is an X server's. On a Wayland desktop GTK takes that one, also under Xvfb, and a window there is painted only while somebody can see it.</summary>
    public static bool IsX11 { get; } = HasDisplay && KindOf(Gdk.Display.GetDefault()!) == "GdkX11Display";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint TypeNameFromInstance(nint instance);

    // The binding has no package for GDK's X11 part, so GLib is asked what the display is.
    private static string? KindOf(Gdk.Display display)
    {
        nint library = NativeLibrary.Load("libgobject-2.0.so.0");
        return Marshal.PtrToStringUTF8(Marshal.GetDelegateForFunctionPointer<TypeNameFromInstance>(NativeLibrary.GetExport(library, "g_type_name_from_instance"))(display.Handle.DangerousGetHandle()));
    }

    private static bool Start()
    {
        nint library = NativeLibrary.Load(Name);
        if (Marshal.GetDelegateForFunctionPointer<InitCheck>(NativeLibrary.GetExport(library, "gtk_init_check"))() != 0)
        {
            Gtk.Module.Initialize();
            return true;
        }

        GObject.Module.Initialize();
        NativeLibrary.SetDllImportResolver(typeof(Gtk.TextBuffer).Assembly, (name, _, _) => name == "Gtk" ? library : IntPtr.Zero);
        return false;
    }
}
