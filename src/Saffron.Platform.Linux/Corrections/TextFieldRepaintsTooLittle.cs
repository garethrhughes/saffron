using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Gap 31: GTK 4.22 repaints too little under a widget offset whose x is whole and whose y is not, so in a field under text of a
/// fractional height the letters were cut off as they were typed, and the focus ring was left behind when the focus moved on (feature 0040,
/// the field for a key). A field and all it is in are therefore put on whole pixels, once the backend has placed them. Only where they are
/// drawn moves, up by less than a pixel: MAUI's own layout stays as it was. Delete with the two handlers below when GTK's fix is out.
/// </summary>
public static class TextFieldRepaintsTooLittle
{
    // What adding up doubles leaves: a whole pixel must not become the one above it.
    private const double Noise = 1e-6;

    /// <summary>
    /// The top of each container within the one before it, on whole pixels, for the tops MAUI arranged; outermost first. What is rounded is
    /// each one's place from the outermost, so the rounding never adds up. It is rounded up the page: down, a container would be drawn over
    /// the edge of what stands right under it.
    /// </summary>
    public static IReadOnlyList<double> WholePixels(IReadOnlyList<double> tops)
    {
        ArgumentNullException.ThrowIfNull(tops);

        double[] places = new double[tops.Count];
        double arranged = 0;
        double placed = 0;
        for (int depth = 0; depth < places.Length; depth++)
        {
            arranged += tops[depth];
            double place = Math.Floor(arranged + Noise);
            places[depth] = place - placed;
            placed = place;
        }

        return places;
    }

    /// <summary>
    /// Puts <paramref name="field"/> and its containers on whole pixels. Called as the field is arranged: MAUI arranges from the outside in,
    /// so each container has its new place by then, and a container that is arranged again arranges the field again after it.
    /// </summary>
    internal static void Place(VisualElement? field)
    {
        List<VisualElement> chain = [];
        for (Element? element = field; element is not null; element = element.Parent)
        {
            if (element is VisualElement { Handler.PlatformView: Gtk.Widget } visual)
            {
                chain.Add(visual);
            }
        }

        chain.Reverse();
        IReadOnlyList<double> places = WholePixels([.. chain.Select(visual => visual.Frame.Y)]);
        for (int depth = 0; depth < chain.Count; depth++)
        {
            VisualElement visual = chain[depth];
            Rect frame = visual.Frame;
            if (places[depth] != frame.Y && !IsMoved(visual) && visual.Handler?.PlatformView is Gtk.Widget widget && widget.GetParent() is GtkLayoutPanel panel)
            {
                panel.SetChildBounds(widget, frame.X, places[depth], (int)frame.Width, (int)frame.Height);
            }
        }
    }

    // The backend places these through a transform of its own, which this would undo.
    private static bool IsMoved(VisualElement visual) =>
        visual.TranslationX != 0 || visual.TranslationY != 0 || visual.Rotation != 0 || visual.Scale != 1 || visual.ScaleX != 1 || visual.ScaleY != 1;
}

/// <summary>The stock entry, kept on whole pixels (<see cref="TextFieldRepaintsTooLittle"/>).</summary>
public sealed class WholePixelEntryHandler : EntryHandler
{
    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        TextFieldRepaintsTooLittle.Place(VirtualView as VisualElement);
    }
}

/// <summary>
/// The stock editor, kept on whole pixels (<see cref="TextFieldRepaintsTooLittle"/>), and its text replaced in one step
/// (<see cref="EditorReportsAPassingEmptyText"/>): both here because a handler can only be subclassed once.
/// </summary>
public sealed class WholePixelEditorHandler : EditorHandler
{
    /// <summary>Null while the handler has no text view.</summary>
    internal EditorTextInOneStep? TextInOneStep { get; private set; }

    protected override void ConnectHandler(Gtk.TextView platformView)
    {
        // Before the backend listens, so that it is not told what this keeps back.
        TextInOneStep = platformView.GetBuffer() is { } buffer ? new EditorTextInOneStep(buffer) : null;
        base.ConnectHandler(platformView);
    }

    protected override void DisconnectHandler(Gtk.TextView platformView)
    {
        base.DisconnectHandler(platformView);
        TextInOneStep?.Dispose();
        TextInOneStep = null;
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        TextFieldRepaintsTooLittle.Place(VirtualView as VisualElement);
    }
}
