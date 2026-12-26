using System.Runtime.InteropServices;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>The few calls of GDK and GLib that GirCore 0.8.1 has no wrapper for.</summary>
internal static unsafe partial class TerminalCalls
{
    private const string Gtk4 = "libgtk-4.so.1";
    private const string GLibLibrary = "libglib-2.0.so.0";

    /// <summary>What a key types in another of the user's layouts, when that is ASCII; null when it is in none.</summary>
    public static uint? LatinOf(Gdk.Display display, uint keycode, bool shift)
    {
        KeymapKey* keys;
        uint* values;
        int count;
        if (gdk_display_map_keycode(display.Handle.DangerousGetHandle(), keycode, &keys, &values, &count) == 0)
        {
            return null;
        }

        uint? found = null;
        for (int at = 0; at < count && found is null; at++)
        {
            if (values[at] is > ' ' and <= '~' && keys[at].Level == (shift ? 1 : 0))
            {
                found = values[at];
            }
        }

        g_free(keys);
        g_free(values);
        return found;
    }

    /// <summary>Ends a timer that has not ended itself.</summary>
    public static void StopTimer(uint source) => _ = g_source_remove(source);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeymapKey
    {
        public uint Keycode;
        public int Group;
        public int Level;
    }

    [LibraryImport(Gtk4)]
    private static partial int gdk_display_map_keycode(nint display, uint keycode, KeymapKey** keys, uint** values, int* count);

    [LibraryImport(GLibLibrary)]
    private static partial void g_free(void* memory);

    [LibraryImport(GLibLibrary)]
    private static partial int g_source_remove(uint source);
}
