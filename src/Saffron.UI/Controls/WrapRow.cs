using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;

namespace Saffron.UI.Controls;

/// <summary>Where each child of a <see cref="WrapRow"/> goes, and the size the row takes.</summary>
public sealed record WrapPlacement(IReadOnlyList<Rect> Boxes, Size Size);

/// <summary>
/// CSS <c>display: flex; flex-wrap: wrap; align-items: center; gap</c>, with what the frames put last in such a row: a
/// filler with <c>flex: 1; min-width</c> that takes the rest of its line (WsApproval line 101). The arithmetic has no
/// view in it, so it is tested on its own.
/// </summary>
public static class WrapRowArithmetic
{
    /// <param name="sizes">Each child's desired size, in order.</param>
    /// <param name="width">The width the row is given; infinite means one line.</param>
    /// <param name="gap">Between children on a line, and between lines.</param>
    /// <param name="fillerMinWidth">When set, the last child is the filler: the rest of its line, never less than this.</param>
    public static WrapPlacement Place(IReadOnlyList<Size> sizes, double width, double gap, double? fillerMinWidth)
    {
        List<(int Index, double X, double Width, double Height)> line = [];
        Rect[] boxes = new Rect[sizes.Count];
        double x = 0;
        double y = 0;
        double widest = 0;
        for (int index = 0; index < sizes.Count; index++)
        {
            bool filler = fillerMinWidth is { } && index == sizes.Count - 1;
            double wanted = filler ? Math.Max(fillerMinWidth!.Value, sizes[index].Width) : sizes[index].Width;
            if (line.Count > 0 && x + wanted > width)
            {
                y = Close(line, boxes, y, gap);
                x = 0;
            }

            double given = filler && !double.IsInfinity(width) ? Math.Max(wanted, width - x) : wanted;
            line.Add((index, x, given, sizes[index].Height));
            widest = Math.Max(widest, x + given);
            x += given + gap;
        }

        double height = line.Count == 0 ? 0 : Close(line, boxes, y, gap) - gap;
        return new WrapPlacement(boxes, new Size(widest, Math.Max(0, height)));
    }

    // Children on a line are centred on its tallest; returns the top of the next line.
    private static double Close(List<(int Index, double X, double Width, double Height)> line, Rect[] boxes, double top, double gap)
    {
        double tallest = line.Max(child => child.Height);
        foreach ((int index, double x, double width, double height) in line)
        {
            boxes[index] = new Rect(x, top + ((tallest - height) / 2), width, height);
        }

        line.Clear();
        return top + tallest + gap;
    }
}

/// <summary>A row of children that wraps onto more lines when it runs out of width (see <see cref="WrapRowArithmetic"/>).</summary>
public sealed class WrapRow : Layout
{
    public static readonly BindableProperty SpacingProperty =
        BindableProperty.Create(nameof(Spacing), typeof(double), typeof(WrapRow), 0d, propertyChanged: (row, _, _) => ((WrapRow)row).InvalidateMeasure());

    /// <summary>Null: no filler. Otherwise the last child takes the rest of its line, at least this wide.</summary>
    public static readonly BindableProperty FillerMinWidthProperty =
        BindableProperty.Create(nameof(FillerMinWidth), typeof(double?), typeof(WrapRow), null, propertyChanged: (row, _, _) => ((WrapRow)row).InvalidateMeasure());

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double? FillerMinWidth
    {
        get => (double?)GetValue(FillerMinWidthProperty);
        set => SetValue(FillerMinWidthProperty, value);
    }

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    private sealed class Manager(WrapRow row) : ILayoutManager
    {
        private IView[] _shown = [];
        private WrapPlacement _placement = new([], Size.Zero);
        private double _measuredWidth = double.NaN;

        public Size Measure(double widthConstraint, double heightConstraint)
        {
            Thickness padding = row.Padding;
            double inner = widthConstraint - padding.HorizontalThickness;
            _shown = [.. ((IEnumerable<IView>)row).Where(child => child.Visibility != Visibility.Collapsed)];
            Size[] sizes = [.. _shown.Select(child => child.Measure(inner, double.PositiveInfinity))];
            _placement = WrapRowArithmetic.Place(sizes, inner, row.Spacing, row.FillerMinWidth);
            _measuredWidth = widthConstraint;
            return new Size(
                double.IsInfinity(widthConstraint) ? _placement.Size.Width + padding.HorizontalThickness : widthConstraint,
                _placement.Size.Height + padding.VerticalThickness);
        }

        public Size ArrangeChildren(Rect bounds)
        {
            Thickness padding = row.Padding;
            // Arranged at another width than it was measured at (or never measured): place the children for this one.
            if (_placement.Boxes.Count != _shown.Length || bounds.Width != _measuredWidth)
            {
                Measure(bounds.Width, bounds.Height);
            }

            for (int index = 0; index < _shown.Length; index++)
            {
                Rect box = _placement.Boxes[index];
                _shown[index].Arrange(new Rect(bounds.X + padding.Left + box.X, bounds.Y + padding.Top + box.Y, box.Width, box.Height));
            }

            return bounds.Size;
        }
    }
}
