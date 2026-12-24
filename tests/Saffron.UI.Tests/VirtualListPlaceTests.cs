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

    /// <summary>
    /// Feature 0041: a long table streams while the thread is followed (its end is drawn), or below or above a reader further up (who stays where they were).
    /// Only the part near the view is asked for, and the rest of the rows are never told of parts.
    /// </summary>
    [Theory]
    [InlineData(39, null, 7140d, 4800d, 5000d)]
    [InlineData(39, 300, null, null, null)]
    [InlineData(7, 300, null, -120d, 80d)]
    [InlineData(2, 300, 5240d, 5120d, 5320d)]
    public void A_row_taller_than_the_view_draws_the_part_near_it(int table, int? reader, double? asks, double? from, double? to)
    {
        VirtualRows<Tall> rows = new();
        rows.Reset(Enumerable.Range(0, 40).Select(_ => new Tall(60)));
        List<Action> posted = [];
        List<double> asked = [];
        VirtualList list = new() { RowTemplate = new TallRows(), RowEstimate = 60, Source = rows, Post = posted.Add };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        ((IView)list).Arrange(new Rect(0, 0, 400, 200));
        ((IScrollViewController)list).SetScrolledPosition(0, 2200);
        if (reader is { } at)
        {
            ((IScrollViewController)list).SetScrolledPosition(0, at);
        }

        Run(posted);
        asked.Clear();

        rows.Replace(table, new Tall(5000));
        Run(posted);

        asked.LastOrDefault(reader ?? 0).ShouldBe(asks ?? reader ?? 0);
        View? view = list.RealisedViewAt(table);
        (view is null).ShouldBe(from is null);
        if (view is TallView { Part: { } part })
        {
            // Never less than what is shown, and not much more.
            part.Top.ShouldBeLessThanOrEqualTo(from!.Value);
            part.Bottom.ShouldBeGreaterThanOrEqualTo(to!.Value);
            part.Bottom.ShouldBeLessThanOrEqualTo(to.Value + SomeMore);
        }
    }

    [Fact]
    public void A_reader_who_scrolls_in_a_tall_row_is_shown_the_next_part_of_it()
    {
        VirtualRows<Tall> rows = new();
        rows.Reset([new Tall(5000), new Tall(60)]);
        List<Action> posted = [];
        VirtualList list = new() { RowTemplate = new TallRows(), RowEstimate = 60, Source = rows, Post = posted.Add };
        ((IView)list).Arrange(new Rect(0, 0, 400, 200));
        Run(posted);

        ((IScrollViewController)list).SetScrolledPosition(0, 4860);
        ((IScrollViewController)list).SetScrolledPosition(0, 3000);
        Run(posted);

        TallView view = list.RealisedViewAt(0).ShouldBeOfType<TallView>();
        view.Part!.Value.Top.ShouldBeInRange(3000 - SomeMore, 3000);
        view.Part.Value.Bottom.ShouldBeInRange(3200, 3200 + SomeMore);
    }

    private const double SomeMore = 1000;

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

    private sealed class TallView : ContentView, IPartlyShown
    {
        public (double Top, double Bottom)? Part { get; private set; }

        public void ShowPart(double top, double bottom) => Part = (top, bottom);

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
