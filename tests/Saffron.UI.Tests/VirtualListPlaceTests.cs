using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Re-check of 476eff0, n2, held at the list itself (feature 0023's brief): rows removed above the view, as a live
/// output's window slides, leave the view on the row it showed.
/// </summary>
public sealed class VirtualListPlaceTests
{
    private const double RowHeight = 20;

    [Fact]
    public void A_list_scrolled_up_keeps_its_row_when_rows_above_it_are_removed()
    {
        VirtualRows<string> rows = new();
        rows.Reset(Enumerable.Range(0, 100).Select(number => "line " + number));
        List<Action> posted = [];
        List<double> asked = [];
        VirtualList list = new() { FixedRowHeight = RowHeight, RowTemplate = new Lines(), Source = rows, Post = posted.Add };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        ((IView)list).Arrange(new Rect(0, 0, 400, 200));
        ((IScrollViewController)list).SetScrolledPosition(0, 1800);
        ((IScrollViewController)list).SetScrolledPosition(0, 800);
        Run(posted);
        asked.Clear();

        rows.RemoveRange(0, 10);
        Run(posted);

        // Row 40 was at the top; it is row 30 now, 200 px higher.
        list.StickToBottom.ShouldBeFalse();
        asked.ShouldBe([600]);
    }

    /// <summary>Feature 0041, AC-16: a block that closes as another kind takes the place of its row, and the reader stays where they were in it.</summary>
    [Theory]
    [InlineData(5, 100, 45)]
    [InlineData(5, 20, 20)]
    [InlineData(2, 100, 45)]
    public void A_list_scrolled_up_keeps_its_place_when_a_row_gives_way_to_another(int replaced, double height, double offsetInRow)
    {
        // Rows of 60: the view's top is 45 into row 5. Row 5, or one above it, gives way to a taller or a shorter row.
        VirtualRows<Tall> rows = new();
        rows.Reset(Enumerable.Range(0, 40).Select(_ => new Tall(60)));
        List<Action> posted = [];
        List<double> asked = [];
        VirtualList list = new() { RowTemplate = new TallRows(), RowEstimate = 60, Source = rows, Post = posted.Add };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        ((IView)list).Arrange(new Rect(0, 0, 400, 200));
        ((IScrollViewController)list).SetScrolledPosition(0, 1800);
        ((IScrollViewController)list).SetScrolledPosition(0, 345);
        Run(posted);
        asked.Clear();

        rows.Replace(replaced, new Tall(height));
        Run(posted);

        double top = Enumerable.Range(0, 5).Sum(index => rows[index].Height);
        double stays = top + offsetInRow;
        asked.ShouldBe(stays == 345 ? [] : [stays]);
        list.RealisedViewAt(replaced)!.BindingContext.ShouldBeSameAs(rows[replaced]);
        list.StickToBottom.ShouldBeFalse();
    }

    private sealed record Tall(double Height)
    {
        public bool Equals(Tall? other) => ReferenceEquals(this, other);

        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }

    private sealed class TallRows : IVirtualRowTemplate
    {
        public object KeyOf(object row) => "tall";

        public View Create(object key) => new TallView();
    }

    private sealed class TallView : ContentView
    {
        protected override Size MeasureOverride(double widthConstraint, double heightConstraint) => new(widthConstraint, ((Tall)BindingContext).Height);
    }

    private static void Run(List<Action> posted)
    {
        Action[] now = [.. posted];
        posted.Clear();
        foreach (Action action in now)
        {
            action();
        }
    }

    private sealed class Lines : IVirtualRowTemplate
    {
        public object KeyOf(object row) => "line";

        public View Create(object key) => new Label();
    }
}
