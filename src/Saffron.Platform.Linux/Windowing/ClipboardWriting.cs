using System.Runtime.InteropServices;
using System.Text;

namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// Backend gap: a string on GDK's clipboard goes to an X11 program through a character filter. As the last of that is let go of it is closed on the main thread, which then waits
/// for the program's next question, that only the main thread could answer: with more than one request of X's holds, some 256 KB, the app hung for ever as soon as any program
/// read it (GTK 4.22.4). The bytes themselves go by no filter. Nothing here is logged.
/// </summary>
internal static partial class ClipboardWriting
{
    private static readonly string[] Kinds = ["text/plain;charset=utf-8", "text/plain"];

    /// <summary>Puts a text of any size on a clipboard or a primary selection. Called on GTK's main thread.</summary>
    public static void Write(this Gdk.Clipboard clipboard, string text)
    {
        GLib.Bytes bytes = GLib.Bytes.New(Encoding.UTF8.GetBytes(text));

        // The bytes come first: GDK takes the first that has what is asked for. The string is for the app's own fields.
        Gdk.ContentProvider[] all = [.. Kinds.Select(kind => Gdk.ContentProvider.NewForBytes(kind, bytes)), Gdk.ContentProvider.NewForValue(new GObject.Value(text))];

        // The union takes a reference of each over; the one that .NET holds stays its own.
        nint[] handles = [.. all.Select(static one => ObjectRef(one.Handle.DangerousGetHandle()))];
        nint union = ContentProviderNewUnion(handles, (nuint)handles.Length);
        _ = ClipboardSetContent(clipboard.Handle.DangerousGetHandle(), union);
        ObjectUnref(union);
        GC.KeepAlive(all);
        GC.KeepAlive(clipboard);
    }

    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_content_provider_new_union")]
    private static partial nint ContentProviderNewUnion([In] nint[] providers, nuint count);

    [LibraryImport("libgtk-4.so.1", EntryPoint = "gdk_clipboard_set_content")]
    private static partial int ClipboardSetContent(nint clipboard, nint provider);

    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_ref")]
    private static partial nint ObjectRef(nint instance);

    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_unref")]
    private static partial void ObjectUnref(nint instance);
}
