using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Two gaps in the stock <c>BorderHandler</c>, both fixed here because a handler can only be subclassed once.
/// Gap 1 (spike S1): it measures only its content, so <c>WidthRequest</c> and <c>HeightRequest</c> on a
/// <see cref="Border"/> are ignored (a 38x38 rail button comes out 18x18, an empty 3x20 indicator 0x0).
/// Stroke offset (spike S6): with a stroke, MAUI insets the content by stroke + padding and GTK's CSS border
/// then insets the widget's content box by the stroke again, so content lands one stroke width too far right
/// and down. Delete each override when the backend's own method is right.
/// </summary>
public sealed class SizedBorderHandler : BorderHandler
{
    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        Size measured = base.GetDesiredSize(widthConstraint, heightConstraint);
        if (VirtualView is not VisualElement element)
        {
            return measured;
        }

        return new Size(
            Requested(element.WidthRequest, element.MaximumWidthRequest, widthConstraint, measured.Width),
            Requested(element.HeightRequest, element.MaximumHeightRequest, heightConstraint, measured.Height));
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        if (VirtualView is IBorderView { Stroke: not null, StrokeThickness: > 0 } border && VirtualView is ICrossPlatformLayout layout)
        {
            double inset = NativeStrokeInset(border.StrokeThickness);
            layout.CrossPlatformArrange(new Rect(-inset, -inset, rect.Width, rect.Height));
        }
    }

    /// <summary>
    /// The width GTK's CSS border takes: the backend writes whole pixels, at least one, and
    /// <see cref="BorderStrokeIsWholePixels"/> replaces that with the exact value when it is fractional.
    /// </summary>
    public static double NativeStrokeInset(double strokeThickness) =>
        strokeThickness != Math.Floor(strokeThickness) ? strokeThickness : Math.Max(1, strokeThickness);

    /// <summary>The explicit request when there is one, else the measured size, never above the maximum or the constraint.</summary>
    public static double Requested(double request, double maximum, double constraint, double measured)
    {
        double size = request >= 0 ? request : measured;
        return Math.Min(Math.Min(size, maximum), constraint);
    }
}
