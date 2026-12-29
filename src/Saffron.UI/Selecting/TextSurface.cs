using System.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>
/// Where a place's rows are drawn (feature 0048): the view that is told of the pointer, and in it, from top to bottom, lists and what stands around them. Points and bounds are
/// from that view's corner.
/// </summary>
internal sealed class TextSurface
{
    private readonly List<VisualElement> _around = [];

    public TextSurface(VirtualList list)
        : this(list, [new ListArea(list)])
    {
    }

    public TextSurface(View root, IReadOnlyList<TextArea> areas)
    {
        Root = root;
        Show(areas);
        root.PropertyChanged += OnAroundChanged;
        FollowAround();
    }

    /// <summary>The place, or what it is in, was hidden: the user is somewhere else.</summary>
    public event Action? Hidden;

    public View Root { get; }

    /// <summary>Something drawn over the texts is at a point: a file's header that stays at the top of the diff. A press there is its own.</summary>
    public Func<Point, bool>? IsCoveredAt { get; set; }

    /// <summary>In the order they are read.</summary>
    public IReadOnlyList<TextArea> Areas { get; private set; } = [];

    public IEnumerable<VirtualList> Lists => Areas.OfType<ListArea>().Select(static area => area.List);

    /// <summary>How wide a row is.</summary>
    public double Width => Lists.FirstOrDefault()?.Width ?? Root.Width;

    public bool IsShown
    {
        get
        {
            for (Element? at = Root; at is VisualElement element; at = at.Parent)
            {
                if (!element.IsVisible)
                {
                    return false;
                }
            }

            return Root.Height > 0;
        }
    }

    /// <summary>Something else is shown here, as another dialog: other areas, while no place is followed.</summary>
    public void Show(IReadOnlyList<TextArea> areas)
    {
        Areas = areas;
        foreach (TextArea area in areas)
        {
            area.Surface = this;
        }
    }

    private void FollowAround()
    {
        foreach (VisualElement element in _around)
        {
            element.PropertyChanged -= OnAroundChanged;
        }

        _around.Clear();
        for (Element? at = Root.Parent; at is not null; at = at.Parent)
        {
            if (at is VisualElement element)
            {
                element.PropertyChanged += OnAroundChanged;
                _around.Add(element);
            }
        }
    }

    private void OnAroundChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Element.Parent))
        {
            FollowAround();
        }
        else if (args.PropertyName == nameof(VisualElement.IsVisible) && sender is VisualElement { IsVisible: false })
        {
            Hidden?.Invoke();
        }
    }

    /// <summary>Where a view is.</summary>
    public Rect BoundsOf(VisualElement view)
    {
        if (ReferenceEquals(view, Root))
        {
            return new Rect(0, 0, view.Width, view.Height);
        }

        (double x, double y) = (view.X + view.TranslationX, view.Y + view.TranslationY);
        for (Element? at = view.Parent; at is VisualElement parent; at = parent.Parent)
        {
            if (parent is ScrollView scrolled)
            {
                (x, y) = (x - scrolled.ScrollX, y - scrolled.ScrollY);
            }

            if (ReferenceEquals(parent, Root))
            {
                break;
            }

            (x, y) = (x + parent.X + parent.TranslationX, y + parent.Y + parent.TranslationY);
        }

        return new Rect(x, y, view.Width, view.Height);
    }

    /// <summary>The area a point is in, or the nearest above or under it that shows any text.</summary>
    public TextArea? AreaAt(Point point) =>
        Areas.Where(static area => area.Rows.Any()).MinBy(area => TextOnScreen.Outside(point.Y, area.Pane.Top, area.Pane.Bottom));

    public TextArea? AreaOf(TextRow row) => Areas.FirstOrDefault(area => area.Holds(row));
}

/// <summary>A part of a place that shows rows.</summary>
internal abstract class TextArea
{
    public TextSurface Surface { get; set; } = null!;

    /// <summary>The rows that have a view, in their order.</summary>
    public abstract IEnumerable<(TextRow Row, View View)> Rows { get; }

    /// <summary>What its rows show through.</summary>
    public abstract Rect Pane { get; }

    /// <summary>It moves its rows by itself: a drag that begins in it stays in it and moves them (the delta: "a box that scrolls").</summary>
    public abstract bool Scrolls { get; }

    /// <summary>Its rows can be wider than it, and are moved sideways.</summary>
    public virtual bool IsWide => false;

    public abstract bool Holds(TextRow row);

    /// <summary>Moves its rows, as far as there is to go; false when it was there.</summary>
    public abstract bool ScrollBy(double x, double y);

    /// <summary>Where a row begins, also one without a view.</summary>
    public abstract double TopOf(TextRow row);
}

/// <summary>A list of rows.</summary>
internal sealed class ListArea(VirtualList list) : TextArea
{
    public VirtualList List { get; } = list;

    public override IEnumerable<(TextRow Row, View View)> Rows =>
        !IsShown ? [] : List.RealisedRows.Where(static one => one.View.BindingContext is TextRow).Select(static one => ((TextRow)one.View.BindingContext, one.View));

    public override Rect Pane => Surface.BoundsOf(List);

    public override bool Scrolls => true;

    public override bool IsWide => List.ScrollsSideways;

    // Its rows keep their views while a page that says something else is shown in its place.
    private bool IsShown => List.IsShown;

    public override bool Holds(TextRow row) => IndexOf(row) >= 0;

    public override bool ScrollBy(double x, double y)
    {
        bool sideways = x != 0 && IsWide && List.ScrollSideways(x);
        return (y != 0 && List.ScrollBySelection(y)) || sideways;
    }

    public override double TopOf(TextRow row) => Pane.Top + List.ShownTopOf(IndexOf(row));

    private int IndexOf(TextRow row)
    {
        for (int index = (List.Source?.Count ?? 0) - 1; index >= 0; index--)
        {
            if (ReferenceEquals(List.Source!.RowAt(index), row))
            {
                return index;
            }
        }

        return -1;
    }
}

/// <summary>What stands around the lists, or is a page of its own: one row at a time, whose view is made once.</summary>
/// <param name="view">What draws it.</param>
/// <param name="scroller">What it scrolls in, when the page itself does.</param>
internal sealed class PageArea(View view, SaidLabels texts, ScrollView? scroller = null) : TextArea
{
    public TextRow? Row { get; private set; }

    /// <summary>Its labels: they are not all in one view that is theirs alone.</summary>
    public SaidLabels Texts { get; } = texts;

    public override IEnumerable<(TextRow Row, View View)> Rows => Row is { HasText: true } row && Texts.Texts.Any() && view.IsVisible ? [(row, view)] : [];

    /// <summary>What it says is this row's from now on.</summary>
    public void Show(TextRow? row)
    {
        Row = row;
        Texts.Say(row);
    }

    public override Rect Pane
    {
        get
        {
            if (scroller is not null)
            {
                return Surface.BoundsOf(scroller);
            }

            Rect all = Rect.Zero;
            foreach (PartLabel text in Texts.Texts)
            {
                Rect one = Surface.BoundsOf(text.Label);
                all = all == Rect.Zero ? one : all.Union(one);
            }

            return all;
        }
    }

    public override bool Scrolls => scroller is not null;

    public override bool Holds(TextRow row) => ReferenceEquals(Row, row);

    public override bool ScrollBy(double x, double y) => scroller is not null && ScrollWords.By(scroller, y);

    public override double TopOf(TextRow row) => Pane.Top;
}

/// <summary>Texts of a page that stand in a scroller of their own: a long address, what a sign-in has to tell.</summary>
internal sealed class ScrolledWords(ScrollView scroller, int first, int last, Func<IEnumerable<PartLabel>> texts) : ISelectionBox
{
    public View Pane => scroller;

    public bool Scrolls => scroller.ContentSize.Height > scroller.Height + 1;

    public IEnumerable<PartLabel> Texts => texts().Where(text => text.Part >= first && text.Part <= last);

    public (int First, int Last) Parts => (first, last);

    public bool ScrollBy(double x, double y) => ScrollWords.By(scroller, y);
}

internal static class ScrollWords
{
    /// <summary>Moves what is in a scroller up or down, as far as there is to go; false when it was there.</summary>
    public static bool By(ScrollView scroller, double step)
    {
        double to = Math.Clamp(scroller.ScrollY + step, 0, Math.Max(0, scroller.ContentSize.Height - scroller.Height));
        if (Math.Abs(to - scroller.ScrollY) < 0.5)
        {
            return false;
        }

        _ = scroller.ScrollToAsync(0, to, false);
        return true;
    }
}
