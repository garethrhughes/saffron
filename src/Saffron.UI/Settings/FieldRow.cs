using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

/// <summary>
/// Two fields side by side, each half of what a link at their end leaves, and the link in the middle of their boxes (ConnectionsAdd: a header and its key). In a
/// narrow column one is under the other. The link can be left out.
/// </summary>
public sealed class FieldRow : Layout
{
    public static readonly BindableProperty IsNarrowProperty =
        BindableProperty.Create(nameof(IsNarrow), typeof(bool), typeof(FieldRow), false, propertyChanged: (row, _, _) => ((FieldRow)row).InvalidateMeasure());

    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        set => SetValue(IsNarrowProperty, value);
    }

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    private sealed class Manager(FieldRow row) : ILayoutManager
    {
        private const double Gap = Metrics.Connections.PartGap;

        public Size Measure(double widthConstraint, double heightConstraint) => Place(widthConstraint, arrange: null);

        public Size ArrangeChildren(Rect bounds) => Place(bounds.Width, bounds);

        private Size Place(double width, Rect? arrange)
        {
            IView[] shown = [.. row.Children.Where(child => child.Visibility != Visibility.Collapsed)];
            Size link = shown.Length > 2 ? shown[2].Measure(width, double.PositiveInfinity) : Size.Zero;
            double atEnd = link.Width > 0 ? link.Width + Gap : 0;
            double half = row.IsNarrow ? width : Math.Floor((width - atEnd - Gap) / 2);
            double x = 0;
            double y = 0;
            double height = 0;
            foreach (IView field in shown.Take(2))
            {
                Size size = field.Measure(half, double.PositiveInfinity);
                if (arrange is { } to)
                {
                    field.Arrange(new Rect(to.X + x, to.Y + y, half, size.Height));
                }

                height = Math.Max(height, y + size.Height);
                x += row.IsNarrow ? 0 : half + Gap;
                y += row.IsNarrow ? size.Height + Gap : 0;
            }

            if (link.Width > 0)
            {
                double top = row.IsNarrow ? height + Gap : height - Metrics.Connections.FieldLinkBottom - link.Height;
                if (arrange is { } to)
                {
                    shown[2].Arrange(new Rect(to.X + (row.IsNarrow ? 0 : width - link.Width), to.Y + top, link.Width, link.Height));
                }

                height = Math.Max(height, top + link.Height);
            }

            return new Size(width, height);
        }
    }
}
