using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Saffron.UI.Controls;

/// <summary>Which side of its anchor a popover opens on. A chip's list opens above it, over the thread (DQ-61).</summary>
public enum PopoverSide { Above, Below }

/// <summary>
/// Where a popover's surface sits in its host: a margin from the host's edges and the vertical alignment that margin
/// is measured from. The surface is laid over the host's other content, so nothing under it moves (DQ-61).
/// </summary>
public readonly record struct PopoverPosition(Thickness Margin, LayoutOptions Vertical)
{
    /// <summary>
    /// The surface's left edge on the anchor's, clamped into the host. Above: its bottom edge <paramref name="gap"/>
    /// over the anchor's top. Below: its top edge <paramref name="gap"/> under the anchor's bottom. A surface whose
    /// <paramref name="width"/> is known and doesn't fit to the right of there has its right edge on the anchor's.
    /// </summary>
    /// <param name="anchor">The anchor's box in the host's coordinates.</param>
    public static PopoverPosition Compute(Rect anchor, Size host, PopoverSide side, double gap, double width = 0)
    {
        double start = anchor.Left + width > host.Width ? anchor.Right - width : anchor.Left;
        double left = Math.Clamp(start, 0, Math.Max(0, host.Width));
        return side == PopoverSide.Above
            ? new(new Thickness(left, 0, 0, Math.Clamp(host.Height - anchor.Top + gap, 0, Math.Max(0, host.Height))), LayoutOptions.End)
            : new(new Thickness(left, Math.Clamp(anchor.Bottom + gap, 0, Math.Max(0, host.Height)), 0, 0), LayoutOptions.Start);
    }

    /// <summary>
    /// <paramref name="element"/>'s box in <paramref name="host"/>'s coordinates, from the arranged positions of every
    /// element between them (a scroll view's offset included). Null when it is not inside the host.
    /// </summary>
    public static Rect? BoxIn(VisualElement element, Element host)
    {
        ArgumentNullException.ThrowIfNull(element);
        double x = 0;
        double y = 0;
        Element? current = element;
        while (current is not null && !ReferenceEquals(current, host))
        {
            if (current is VisualElement visual)
            {
                x += visual.X + visual.TranslationX;
                y += visual.Y + visual.TranslationY;
            }

            current = current.Parent;
            if (current is ScrollView scroll)
            {
                x -= scroll.ScrollX;
                y -= scroll.ScrollY;
            }
        }

        return current is null ? null : new Rect(x, y, element.Width, element.Height);
    }
}
