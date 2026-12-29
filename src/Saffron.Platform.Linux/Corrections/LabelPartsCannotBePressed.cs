using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// A MAUI label's spans take no press, and the backend draws no gesture on one. GTK's own label has links, but only from markup, and opens them by itself, which a
/// reply's must not (feature 0041, AC-13a). So the text is plain, and this finds what is under the pointer: a press that begins and ends on the same part
/// (<see cref="IPressableParts"/>) without moving is its press, and the pointer is a hand there. Nothing is claimed, so the text is selected across it as ever.
/// Delete when MAUI's span gestures work on this backend.
/// </summary>
public static partial class LabelPartsCannotBePressed
{
    private const string Gtk4 = "libgtk-4.so.1";
    private const string PangoLibrary = "libpango-1.0.so.0";

    // PangoLayoutLine's ranges are pairs of ints.
    private const int RangeSize = 2 * sizeof(int);

    private static readonly OncePerInstance<Gtk.Widget> Listening = new();

    public static void Register() => SelectableLabelHandler.Mapper.AppendToMapping(nameof(IPressableText.PressableParts), (handler, label) =>
    {
        // Most labels never have a part: they get no controllers.
        if (handler is SelectableLabelHandler && label is IPressableText { PressableParts: not null } && handler.PlatformView is { } native && Listening.TryClaim(native))
        {
            Listen(native, FieldOfHandler.Of(handler));
        }
    });

    /// <summary>The character of <paramref name="label"/>'s text at a point in it; -1 beside or under the text.</summary>
    internal static int IndexAt(Gtk.Label label, double x, double y)
    {
        Pango.Layout layout = label.GetLayout();
        gtk_label_get_layout_offsets(label.Handle.DangerousGetHandle(), out int left, out int top);
        return pango_layout_xy_to_index(layout.Handle.DangerousGetHandle(), InPango(x - left), InPango(y - top), out int index, out _)
            ? Encoding.UTF8.GetCharCount(Encoding.UTF8.GetBytes(layout.GetText()).AsSpan(0, index))
            : -1;
    }

    /// <summary>Where each of <paramref name="parts"/> is drawn in <paramref name="layout"/>, wrapped at <paramref name="width"/>: of one that wraps, what is on its first line, and what is on its last.</summary>
    internal static (TextPartBox[] Firsts, TextPartBox[] Lasts) Boxes(Pango.Layout layout, double width, IReadOnlyList<TextPart> parts)
    {
        using (layout)
        {
            layout.SetWidth(InPango(width));
            string text = layout.GetText();
            (int First, int End)[] bytes = [.. parts.Select(part => Bytes(text, part))];
            TextPartBox?[] boxes = new TextPartBox?[parts.Count];
            TextPartBox[] lasts = new TextPartBox[parts.Count];
            nint lines = pango_layout_get_iter(layout.Handle.DangerousGetHandle());
            try
            {
                do
                {
                    nint line = pango_layout_iter_get_line_readonly(lines);
                    int from = pango_layout_line_get_start_index(line);
                    int to = from + pango_layout_line_get_length(line);
                    for (int part = 0; part < bytes.Length; part++)
                    {
                        if (from < bytes[part].End && to > bytes[part].First)
                        {
                            lasts[part] = BoxOn(lines, line, Math.Max(from, bytes[part].First), Math.Min(to, bytes[part].End));
                            boxes[part] ??= lasts[part];
                        }
                    }
                }
                while (pango_layout_iter_next_line(lines));
            }
            finally
            {
                pango_layout_iter_free(lines);
            }

            return ([.. boxes.Select(box => box ?? default)], lasts);
        }
    }

    private static (int First, int End) Bytes(string text, TextPart part)
    {
        int start = Math.Min(part.Start, text.Length);
        int first = Encoding.UTF8.GetByteCount(text.AsSpan(0, start));
        return (first, first + Encoding.UTF8.GetByteCount(text.AsSpan(start, Math.Min(part.Length, text.Length - start))));
    }

    private static TextPartBox BoxOn(nint lines, nint line, int first, int end)
    {
        pango_layout_iter_get_line_extents(lines, 0, out PangoRectangle place);
        pango_layout_line_get_x_ranges(line, first, end, out nint ranges, out int count);
        try
        {
            // Words that run both ways are in more than one range: the box is round all of them.
            int left = int.MaxValue;
            int right = int.MinValue;
            for (int range = 0; range < count; range++)
            {
                left = Math.Min(left, Marshal.ReadInt32(ranges, range * RangeSize));
                right = Math.Max(right, Marshal.ReadInt32(ranges, (range * RangeSize) + sizeof(int)));
            }

            return count == 0 ? default : new TextPartBox(InPixels(left), InPixels(place.Y), InPixels(right - left), InPixels(place.Height));
        }
        finally
        {
            g_free(ranges);
        }
    }

    private static int InPango(double pixels) => (int)(pixels * Pango.Constants.SCALE);

    private static double InPixels(int units) => (double)units / Pango.Constants.SCALE;

    private static void Listen(Gtk.Label native, Func<BindableObject?> label)
    {
        PressOnPart pressed = new();
        HoverOnPart hover = new();

        Gtk.GestureClick press = Gtk.GestureClick.New();
        press.SetButton(Gdk.Constants.BUTTON_PRIMARY);
        press.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        press.OnPressed += (sender, args) =>
        {
            (IPressableParts? parts, int part) = PartUnder(sender.GetWidget(), (args.X, args.Y));
            pressed.Begin(parts, part, (args.X, args.Y));
            Over(hover.Press(part));
        };
        press.OnCancel += (_, _) => pressed.Lose();
        native.AddController(press);

        Gtk.EventControllerMotion motion = Gtk.EventControllerMotion.New();
        motion.OnMotion += (sender, args) =>
        {
            bool isHeld = sender.GetCurrentEventState().HasFlag(Gdk.ModifierType.Button1Mask);
            int part = PartUnder(sender.GetWidget(), (args.X, args.Y)).Part;
            pressed.Move((args.X, args.Y), isHeld);
            sender.GetWidget()?.SetCursorFromName(part >= 0 ? "pointer" : "text");
            Over(hover.Move(part, isHeld));
        };
        motion.OnLeave += (_, _) => Over(hover.Leave());
        native.AddController(motion);

        // The label's own gesture claims a press to select with it, and one that is claimed never tells another gesture that it ended.
        // The event itself still comes by.
        Gtk.EventControllerLegacy events = Gtk.EventControllerLegacy.New();
        events.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        events.OnEvent += (sender, _) =>
        {
            if (sender.GetCurrentEvent() is not { } now)
            {
                return false;
            }

            switch (now.GetEventType())
            {
                case Gdk.EventType.ButtonRelease when ButtonOf(now) == Gdk.Constants.BUTTON_PRIMARY:
                    (IPressableParts? parts, int part) = PartUnder(sender.GetWidget(), pressed.At);
                    if (pressed.End(parts, part))
                    {
                        parts!.Press(part);
                    }

                    break;
                case Gdk.EventType.ButtonPress when ButtonOf(now) != Gdk.Constants.BUTTON_PRIMARY:
                case Gdk.EventType.GrabBroken:
                    pressed.Lose();
                    break;
                default:
                    break;
            }

            return false;
        };
        native.AddController(events);

        void Over(int part) => (label() as IPressableText)?.PressableParts?.Over(part);

        (IPressableParts? Parts, int Part) PartUnder(Gtk.Widget? widget, (double X, double Y) point) =>
            widget is Gtk.Label text && label() is IPressableText { PressableParts: { } parts } && parts.PartAt(IndexAt(text, point.X, point.Y)) is >= 0 and int found
                ? (parts, found)
                : (null, -1);
    }

    private static uint ButtonOf(Gdk.Event button) => gdk_button_event_get_button(button.Handle);

    [LibraryImport(Gtk4)]
    private static partial uint gdk_button_event_get_button(nint self);

    [LibraryImport(Gtk4)]
    private static partial void gtk_label_get_layout_offsets(nint self, out int x, out int y);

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
    private static partial void pango_layout_iter_get_line_extents(nint iter, nint ink, out PangoRectangle logical);

    [LibraryImport(PangoLibrary)]
    private static partial int pango_layout_line_get_start_index(nint line);

    [LibraryImport(PangoLibrary)]
    private static partial int pango_layout_line_get_length(nint line);

    [LibraryImport(PangoLibrary)]
    private static partial void pango_layout_line_get_x_ranges(nint line, int start, int end, out nint ranges, out int count);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_free(nint memory);

    [StructLayout(LayoutKind.Sequential)]
    private struct PangoRectangle
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }
}
