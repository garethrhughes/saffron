using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.UI.Design;

namespace Saffron.UI.Workspace;

/// <summary>Where a row's text columns start and how wide they are, and where its button starts.</summary>
public sealed record AllThreadsColumns(double TitleX, double TitleWidth, double ProjectX, double ProjectWidth, double SentenceX, double SentenceWidth, double ActionX)
{
    /// <summary>
    /// WsAll's flex row in <paramref name="width"/>: padding 12, a gap of 12, the mark, then title, project and sentence of
    /// <c>flex: 2 1 220px</c>, <c>1 1 120px</c> and <c>2 1 200px</c>, then the button. Room left over is shared 2 : 1 : 2;
    /// room missing is taken in proportion to the bases.
    /// </summary>
    public static AllThreadsColumns For(double width, double mark, double action)
    {
        const double Bases = Metrics.AllThreads.TitleBasis + Metrics.AllThreads.ProjectBasis + Metrics.AllThreads.SentenceBasis;
        const double Shares = Metrics.AllThreads.WideShare + Metrics.AllThreads.NarrowShare + Metrics.AllThreads.WideShare;
        double room = Math.Max(0, width - (2 * Metrics.AllThreads.RowPaddingHorizontal) - mark - action - (4 * Metrics.AllThreads.RowGap));
        double spare = room - Bases;
        double Wide(double basis, double share) => spare >= 0 ? basis + (spare * share / Shares) : room * basis / Bases;

        double title = Wide(Metrics.AllThreads.TitleBasis, Metrics.AllThreads.WideShare);
        double project = Wide(Metrics.AllThreads.ProjectBasis, Metrics.AllThreads.NarrowShare);
        double sentence = Wide(Metrics.AllThreads.SentenceBasis, Metrics.AllThreads.WideShare);
        double titleX = Metrics.AllThreads.RowPaddingHorizontal + mark + Metrics.AllThreads.RowGap;
        double projectX = titleX + title + Metrics.AllThreads.RowGap;
        double sentenceX = projectX + project + Metrics.AllThreads.RowGap;
        return new AllThreadsColumns(titleX, title, projectX, project, sentenceX, sentence, sentenceX + sentence + Metrics.AllThreads.RowGap);
    }
}

/// <summary>
/// The face of a row's own button: the mark, the title, the project and the sentence, leaving <see cref="ActionWidth"/> at the
/// right for the button that lies over it. A button inside a button is not something a platform or a screen reader has.
/// </summary>
internal sealed class AllThreadsRowFace : Layout
{
    /// <summary>The mark's slot, by kind (WsAll).</summary>
    public double MarkSlot { get; set; } = Metrics.AllThreads.MarkSlot;

    /// <summary>How wide the row's button is, as last measured by the row.</summary>
    public double ActionWidth { get; set; }

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    private sealed class Manager(AllThreadsRowFace face) : ILayoutManager
    {
        public Size Measure(double widthConstraint, double heightConstraint)
        {
            AllThreadsColumns columns = AllThreadsColumns.For(double.IsInfinity(widthConstraint) ? Metrics.AllThreads.ListMaxWidth : widthConstraint, face.MarkSlot, face.ActionWidth);
            face[0].Measure(face.MarkSlot, heightConstraint);
            face[1].Measure(columns.TitleWidth, heightConstraint);
            face[2].Measure(columns.ProjectWidth, heightConstraint);
            face[3].Measure(columns.SentenceWidth, heightConstraint);
            return new Size(
                double.IsInfinity(widthConstraint) ? Metrics.AllThreads.ListMaxWidth : widthConstraint,
                double.IsInfinity(heightConstraint) ? Metrics.AllThreads.RowHeight - Metrics.AllThreads.RowRule : heightConstraint);
        }

        public Size ArrangeChildren(Rect bounds)
        {
            AllThreadsColumns columns = AllThreadsColumns.For(bounds.Width, face.MarkSlot, face.ActionWidth);
            Size mark = face[0].Measure(face.MarkSlot, bounds.Height);
            Place(face[0], Metrics.AllThreads.RowPaddingHorizontal + ((face.MarkSlot - mark.Width) / 2), mark.Width, mark.Height);
            Text(face[1], columns.TitleX, columns.TitleWidth);
            Text(face[2], columns.ProjectX, columns.ProjectWidth);
            Text(face[3], columns.SentenceX, columns.SentenceWidth);
            return bounds.Size;

            void Text(IView label, double x, double width) => Place(label, x, width, label.Measure(width, bounds.Height).Height);

            void Place(IView view, double x, double width, double height) =>
                view.Arrange(new Rect(bounds.X + x, bounds.Y + ((bounds.Height - height) / 2), width, height));
        }
    }
}

/// <summary>
/// One line's place in the list: 12 px from its left, 1040 wide at most (WsAll). A thread's line is its 1 px rule, the row's own
/// button filling the rest, and its action button over that; a heading's is its label, on the line's bottom edge, with Resume at the
/// right of it while its threads are paused.
/// </summary>
internal sealed class AllThreadsLine : Layout
{
    /// <summary>The row's face, told of the action button's width before it is laid out; null for a heading.</summary>
    public AllThreadsRowFace? Face { get; init; }

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    private sealed class Manager(AllThreadsLine line) : ILayoutManager
    {
        public Size Measure(double widthConstraint, double heightConstraint)
        {
            double width = WidthIn(widthConstraint);
            if (line.Face is { } face)
            {
                MeasureAction(face);
                line[0].Measure(width, Metrics.AllThreads.RowRule);
                line[1].Measure(width, heightConstraint - Metrics.AllThreads.RowRule);
            }
            else
            {
                line[0].Measure(width, heightConstraint);
                line[1].Measure(width, heightConstraint);
            }

            return new Size(widthConstraint, heightConstraint);
        }

        public Size ArrangeChildren(Rect bounds)
        {
            double x = bounds.X + Metrics.AllThreads.ListPaddingHorizontal;
            double width = WidthIn(bounds.Width);
            if (line.Face is not { } face)
            {
                double heading = bounds.Bottom - Metrics.AllThreads.HeadingHeight;
                if (line[1].Visibility != Visibility.Visible)
                {
                    line[0].Arrange(new Rect(x, heading, width, Metrics.AllThreads.HeadingLineHeight));
                    return bounds.Size;
                }

                // Its line is higher than the heading's: it stands about the same middle, on a whole pixel and inside the row, and moves nothing.
                Size resume = line[1].Measure(double.PositiveInfinity, double.PositiveInfinity);
                double left = x + width - Metrics.AllThreads.RowPaddingHorizontal - resume.Width;
                double y = Math.Max(bounds.Y, Math.Floor(heading + ((Metrics.AllThreads.HeadingLineHeight - resume.Height) / 2)));
                line[1].Arrange(new Rect(left, y, resume.Width, resume.Height));
                line[0].Arrange(new Rect(x, heading, left - x, Metrics.AllThreads.HeadingLineHeight));
                return bounds.Size;
            }

            // Measured here too: the list knows its rows' heights, so a row whose button says something else is only placed again.
            Size action = MeasureAction(face);
            double top = bounds.Y + Metrics.AllThreads.RowRule;
            double height = bounds.Height - Metrics.AllThreads.RowRule;
            line[0].Arrange(new Rect(x, bounds.Y, width, Metrics.AllThreads.RowRule));
            line[1].Arrange(new Rect(x, top, width, height));

            // On a whole pixel, and never above the row's middle: Tab goes by each button's middle, and a focus ring on a part of a
            // pixel leaves a line behind.
            double inset = Math.Ceiling((height - action.Height) / 2);
            line[2].Arrange(new Rect(x + width - Metrics.AllThreads.RowPaddingHorizontal - action.Width, top + inset, action.Width, action.Height));
            return bounds.Size;
        }

        /// <summary>The button's size as it reads now, told to the face, whose columns give way to it.</summary>
        private Size MeasureAction(AllThreadsRowFace face)
        {
            Size action = line[2].Measure(double.PositiveInfinity, double.PositiveInfinity);
            if (action.Width != face.ActionWidth)
            {
                face.ActionWidth = action.Width;
                ((IView)face).InvalidateMeasure();
            }

            return action;
        }

        private static double WidthIn(double width) =>
            Math.Max(0, Math.Min(width - (2 * Metrics.AllThreads.ListPaddingHorizontal), Metrics.AllThreads.ListMaxWidth));
    }
}
