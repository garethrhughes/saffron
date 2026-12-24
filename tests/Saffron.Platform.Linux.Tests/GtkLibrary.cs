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
