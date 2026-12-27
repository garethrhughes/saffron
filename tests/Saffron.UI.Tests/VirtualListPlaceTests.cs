using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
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

    /// <summary>Feature 0041, AC-16: the space above the first row is a place to read from too. A thread that streamed moved a reader at its very top down by it.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void A_list_scrolled_to_its_top_stays_there_when_rows_come_in_at_its_end(double scrollY)
    {
        VirtualRows<Tall> rows = new();
        rows.Reset(Enumerable.Range(0, 40).Select(_ => new Tall(60)));
        List<Action> posted = [];
        List<double> asked = [];
        VirtualList list = new() { RowTemplate = new TallRows(), RowEstimate = 60, TopInset = 20, Source = rows, Post = posted.Add };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        ((IView)list).Arrange(new Rect(0, 0, 400, 200));
        ((IScrollViewController)list).SetScrolledPosition(0, 1800);
        ((IScrollViewController)list).SetScrolledPosition(0, scrollY);
        Run(posted);
        asked.Clear();

        rows.Add(new Tall(60));
        rows.Replace(40, new Tall(100));
        rows.RemoveRange(40, 1);
        Run(posted);

        asked.ShouldBeEmpty();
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

    /// <summary>
    /// Feature 0041: a row not measured yet counts as a line or two, so forty tall tables seemed to be in view as a thread opened, and all were measured
    /// at once. Rows are measured outwards from where the view is and no further than it is full.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_list_of_tall_rows_measures_only_those_it_needs(bool followsTail)
    {
        VirtualRows<Tall> rows = new();
        rows.Reset(Enumerable.Range(0, 80).Select(_ => new Tall(1000)));
        List<Action> posted = [];
        List<double> asked = [];
        List<int> measured = [];
        VirtualList list = new() { RowTemplate = new TallRows(), RowEstimate = 60, FollowsTail = followsTail, Source = rows, Post = posted.Add };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        list.RowMeasured += measured.Add;

        ((IView)list).Arrange(new Rect(0, 0, 400, 900));
        if (followsTail)
        {
            // What the platform still shows until the scroll lands, at the top, and the end it is going to.
            measured.Order().ShouldBe([0, 1, 78, 79]);
            Run(posted);
            asked[^1].ShouldBe(list.Extent - 900);
            ((IScrollViewController)list).SetScrolledPosition(0, asked[^1]);
        }

        measured.Count.ShouldBe(followsTail ? 4 : 2, "nothing is measured as the scroll lands");
        measured.Clear();
        ((IScrollViewController)list).SetScrolledPosition(0, 2500);
        Run(posted);

        // In the middle of rows not measured yet: the ones above and below the view's top, no others.
        measured.Count.ShouldBeInRange(1, 4);
        measured.ShouldBeUnique();
    }

    /// <summary>
    /// D-30's neighbours of a row higher than the view are for the keyboard, where the view is going. The place a scroll is leaving is drawn once more, and
    /// opening a thread of long tables would make one there for nothing.
    /// </summary>
    [Fact]
    public void Only_where_the_view_is_going_has_a_row_higher_than_it_neighbours()
    {
        VirtualRows<Tall> rows = new();
        rows.Reset(Enumerable.Range(0, 80).Select(_ => new Tall(3000)));
        List<Action> posted = [];
        List<double> asked = [];
        List<int> measured = [];
        VirtualList list = new() { RowTemplate = new TallRows(), RowEstimate = 60, FollowsTail = true, Source = rows, Post = posted.Add };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        list.RowMeasured += measured.Add;

        ((IView)list).Arrange(new Rect(0, 0, 400, 900));
        measured.Order().ShouldBe([0, 78, 79]);

        Run(posted);
        ((IScrollViewController)list).SetScrolledPosition(0, asked[^1]);
        measured.Clear();
        ((IScrollViewController)list).SetScrolledPosition(0, asked[^1] - 4000);
        Run(posted);

        list.RealisedViewAt(77).ShouldNotBeNull();
        list.RealisedViewAt(79).ShouldNotBeNull();
        measured.ShouldBe([77]);
    }

    /// <summary>
    /// Feature 0048: rows that come in above the view move what it shows down, and the scroll that follows lands before anything is drawn. Where the view was is by then the new rows' place,
    /// and views were made for them that nobody saw: most of what a page of an older thread cost.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rows_that_come_in_above_the_view_get_no_views_where_it_was(bool followsTail)
    {
        VirtualRows<Tall> rows = new();
        rows.Reset(Enumerable.Range(0, 200).Select(_ => new Tall(60)));
        List<Action> posted = [];
        List<double> asked = [];
        List<int> measured = [];
        VirtualList list = new() { RowTemplate = new TallRows(), RowEstimate = 60, FollowsTail = followsTail, Source = rows, Post = posted.Add };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        ((IView)list).Arrange(new Rect(0, 0, 400, 300));
        ((IScrollViewController)list).SetScrolledPosition(0, followsTail ? list.Extent - 300 : 6000);
        Run(posted);
        int shown = list.RealisedCount;
        list.RowMeasured += measured.Add;

        rows.InsertRange(0, [.. Enumerable.Range(0, 200).Select(_ => new Tall(60))]);
        rows.InsertRange(0, [.. Enumerable.Range(0, 200).Select(_ => new Tall(60))]);

        measured.ShouldBeEmpty();
        list.RealisedCount.ShouldBe(shown);
        Run(posted);
        asked[^1].ShouldBe((followsTail ? 200 * 60 - 300 : 6000) + (400 * 60));
        ((IScrollViewController)list).SetScrolledPosition(0, asked[^1]);
        measured.ShouldBeEmpty();
    }

    /// <summary>AC-14: a screen reader takes the rows as the platform has them, and a view used again was somewhere else.</summary>
    [Fact]
    public void Rows_are_read_in_order_whichever_way_they_came_into_view()
    {
        VirtualRows<Tall> rows = new();
        rows.Reset(Enumerable.Range(0, 200).Select(_ => new Tall(60)));
        List<Action> posted = [];
        VirtualList list = new() { RowTemplate = new TallRows(), RowEstimate = 60, FollowsTail = false, Source = rows, Post = posted.Add };
        LaidOut.Attach(list);
        ((IView)list).Arrange(new Rect(0, 0, 400, 300));

        foreach (double top in new[] { 5000d, 5200, 4500, 0, 150 })
        {
            ((IScrollViewController)list).SetScrolledPosition(0, top);
            Run(posted);

            int[] read = [.. LaidOut.ReadOrder((Layout)list.Content).Where(view => view is { IsVisible: true, BindingContext: Tall }).Select(view => rows.LastIndexOf(row => ReferenceEquals(row, view.BindingContext)))];
            read.Length.ShouldBeGreaterThan(5);
            read.ShouldBe(read.Order());
        }
    }

    /// <summary>A template that can say how high a row will be, without a view of it, is asked before the row is measured.</summary>
    [Fact]
    public void A_row_is_as_high_as_its_template_guesses_until_it_is_measured()
    {
        VirtualRows<Tall> rows = new();
        rows.Reset(Enumerable.Range(0, 80).Select(_ => new Tall(1000)));
        VirtualList list = new() { RowTemplate = new TallRows { Guess = 990 }, RowEstimate = 60, FollowsTail = false, Source = rows };

        ((IView)list).Arrange(new Rect(0, 0, 400, 900));

        list.Extent.ShouldBe((2 * 1000) + (78 * 990));
        rows.Add(new Tall(1000));
        list.Extent.ShouldBe((2 * 1000) + (79 * 990));
    }

    private const double SomeMore = 1000;

    private sealed record Tall(double Height)
    {
        public bool Equals(Tall? other) => ReferenceEquals(this, other);

        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }

    private sealed class TallRows : IVirtualRowTemplate
    {
        public double? Guess { get; init; }

        public object KeyOf(object row) => "tall";

        public double? GuessHeight(object row) => Guess;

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
