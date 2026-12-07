using Microsoft.Maui.Graphics;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>Where a tooltip sits (DQ-92, frame Details): 6 px below its control, centred on it, kept inside the window.</summary>
public static class TooltipPlacement
{
    /// <summary>
    /// The tooltip's top-left corner in the window. Where there is no room below, it goes 6 px above the control instead.
    /// </summary>
    /// <param name="anchor">The control's box in the window.</param>
    /// <param name="tip">The tooltip's measured size.</param>
    /// <param name="window">The window's size.</param>
    public static Point Compute(Rect anchor, Size tip, Size window)
    {
        double x = Math.Clamp(anchor.Center.X - (tip.Width / 2), 0, Math.Max(0, window.Width - tip.Width));
        double below = anchor.Bottom + Metrics.Tooltip.Gap;
        double y = below + tip.Height <= window.Height ? below : Math.Max(0, anchor.Top - Metrics.Tooltip.Gap - tip.Height);
        return new Point(x, y);
    }
}
