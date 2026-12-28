using System.Runtime.InteropServices;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Reads a selection of the display as another program does: over a connection to the X server of its own, in the pieces that a large text comes in. It says nothing to GTK but
/// through the server, and needs no program that CI would have to install.
/// </summary>
internal static partial class AnotherProgram
{
    private const string X11 = "libX11.so.6";
    private const int PropertyNotify = 28;
    private const int SelectionNotify = 31;
    private const nint PropertyChangeMask = 1 << 22;

    /// <summary>What the owner of the selection gives for a kind, <c>UTF8_STRING</c> for one; null when it refuses. Blocks: never on the thread that has to answer.</summary>
    /// <param name="selection"><c>CLIPBOARD</c> or <c>PRIMARY</c>.</param>
    public static byte[]? Read(string selection, string kind)
    {
        nint display = XOpenDisplay(null);
        if (display == 0)
        {
            throw new InvalidOperationException("There is no display.");
        }

        try
        {
            nint window = XCreateSimpleWindow(display, XDefaultRootWindow(display), 0, 0, 1, 1, 0, 0, 0);
            nint property = XInternAtom(display, "SAFFRON_TEST", 0);
            _ = XSelectInput(display, window, PropertyChangeMask);
            _ = XConvertSelection(display, XInternAtom(display, selection, 0), XInternAtom(display, kind, 0), property, window, 0);
            if (Next(display, SelectionNotify).Property == 0)
            {
                return null;
            }

            (nint type, byte[] first) = Take(display, window, property);
            if (type != XInternAtom(display, "INCR", 0))
            {
                return first;
            }

            // Each piece is there once the one before is taken away; an empty one is the end.
            List<byte> all = [];
            while (true)
            {
                XEvent changed = Next(display, PropertyNotify);
                if (changed.Atom != property || changed.State != 0)
                {
                    continue;
                }

                (_, byte[] piece) = Take(display, window, property);
                if (piece.Length == 0)
                {
                    return [.. all];
                }

                all.AddRange(piece);
            }
        }
        finally
        {
            _ = XCloseDisplay(display);
        }
    }

    private static XEvent Next(nint display, int kind)
    {
        while (true)
        {
            _ = XNextEvent(display, out XEvent next);
            if (next.Kind == kind)
            {
                return next;
            }
        }
    }

    private static (nint Type, byte[] Bytes) Take(nint display, nint window, nint property)
    {
        _ = XGetWindowProperty(display, window, property, 0, int.MaxValue, 1, 0, out nint type, out int format, out nuint count, out _, out nint value);
        try
        {
            byte[] bytes = new byte[format == 8 ? (int)count : 0];
            if (bytes.Length > 0)
            {
                Marshal.Copy(value, bytes, 0, bytes.Length);
            }

            return (type, bytes);
        }
        finally
        {
            _ = XFree(value);
        }
    }

    // The fields read here of XPropertyEvent and XSelectionEvent, in the room of any event (24 longs).
    [StructLayout(LayoutKind.Explicit, Size = 192)]
    private readonly struct XEvent
    {
        [FieldOffset(0)]
        public readonly int Kind;

        [FieldOffset(40)]
        public readonly nint Atom;

        [FieldOffset(56)]
        public readonly int State;

        [FieldOffset(56)]
        public readonly nint Property;
    }

    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XOpenDisplay(string? name);

    [LibraryImport(X11)]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport(X11)]
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport(X11)]
    private static partial nint XCreateSimpleWindow(nint display, nint parent, int x, int y, uint width, uint height, uint border, nuint ink, nuint ground);

    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string name, int onlyIfExists);

    [LibraryImport(X11)]
    private static partial int XSelectInput(nint display, nint window, nint mask);

    [LibraryImport(X11)]
    private static partial int XConvertSelection(nint display, nint selection, nint target, nint property, nint window, nuint time);

    [LibraryImport(X11)]
    private static partial int XNextEvent(nint display, out XEvent next);

    [LibraryImport(X11)]
    private static partial int XGetWindowProperty(
        nint display, nint window, nint property, nint offset, nint length, int delete, nint wanted, out nint type, out int format, out nuint count, out nuint left, out nint value);

    [LibraryImport(X11)]
    private static partial int XFree(nint data);
}
