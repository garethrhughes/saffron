using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;

namespace Saffron.UI.Controls;

/// <summary>
/// A column whose parts each begin on a whole pixel: a part of a fractional height gets the rest of its last pixel too. GTK 4.22 repaints too
/// little of what stands on a fractional one (the Linux platform's gap 31), and a page that is scrolled then keeps lines of what was there.
/// Its padding, its spacing and its parts' margins are whole, and so is where it stands itself.
/// </summary>
public sealed class WholePixelColumn : VerticalStackLayout
{
    // What adding up doubles leaves: a whole height must not become the one above it.
    private const double Noise = 1e-6;

    /// <summary>The one that lays it out, for a test.</summary>
    internal ILayoutManager LayoutManager => field ??= CreateLayoutManager();

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    private static double Whole(double height) => Math.Ceiling(height - Noise);

    private sealed class Manager(WholePixelColumn stack) : ILayoutManager
    {
        private IEnumerable<IView> Shown => ((IEnumerable<IView>)stack).Where(part => part.Visibility != Visibility.Collapsed);

        public Size Measure(double widthConstraint, double heightConstraint)
        {
            double inner = widthConstraint - stack.Padding.HorizontalThickness;
            double width = 0;
            double height = 0;
            int parts = 0;
            foreach (IView part in Shown)
            {
                Size size = part.Measure(inner, double.PositiveInfinity);
                width = Math.Max(width, size.Width);
                height += Whole(size.Height);
                parts++;
            }

            height += (Math.Max(0, parts - 1) * stack.Spacing) + stack.Padding.VerticalThickness;
            return new Size(
                Microsoft.Maui.Layouts.LayoutManager.ResolveConstraints(widthConstraint, ((IView)stack).Width, width + stack.Padding.HorizontalThickness, ((IView)stack).MinimumWidth, ((IView)stack).MaximumWidth),
                Microsoft.Maui.Layouts.LayoutManager.ResolveConstraints(heightConstraint, ((IView)stack).Height, height, ((IView)stack).MinimumHeight, ((IView)stack).MaximumHeight));
        }

        public Size ArrangeChildren(Rect bounds)
        {
            double top = bounds.Y + stack.Padding.Top;
            foreach (IView part in Shown)
            {
                double height = Whole(part.DesiredSize.Height);
                part.Arrange(new Rect(bounds.X + stack.Padding.Left, top, bounds.Width - stack.Padding.HorizontalThickness, height));
                top += height + stack.Spacing;
            }

            return bounds.Size;
        }
    }
}
