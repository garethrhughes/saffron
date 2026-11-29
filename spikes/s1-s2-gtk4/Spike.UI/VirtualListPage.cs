using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;

namespace Spike.UI;

/// <summary>
/// S2 fallback, bounded prototype: a virtualising panel over a stock ScrollView. Cross-platform MAUI only, no GTK calls.
/// One tall AbsoluteLayout; row views are pooled and placed for the visible range; unmeasured rows use an estimate.
/// </summary>
public sealed class VirtualListPage : ContentPage
{
    const double Estimate = 60;
    const double Overscan = 300;

    readonly AbsoluteLayout _canvas = new();
    readonly Dictionary<int, RowView> _realized = [];
    readonly Stack<RowView> _free = new();
    double[] _heights;
    double[] _tops;
    bool _topsDirty = true;
    bool _inLayout;

    // The GTK4 layout panel reports its scroll extent from the bounds of its arranged children, not from the
    // layout's own HeightRequest, so a 1px child is kept at the very bottom to give the ScrollView its full extent.
    readonly BoxView _sentinel = new() { Color = Colors.Transparent };

    public List<Row> Rows { get; } = [];
    public ScrollView Scroll { get; }
    public bool StickToBottom { get; set; }
    public double Total { get; private set; }
    public int RealizedCount => _realized.Count;
    public int PoolSize => _realized.Count + _free.Count;

    public VirtualListPage()
    {
        BackgroundColor = Palette.Get("surface");
        var random = new Random(20261130);
        for (int i = 0; i < S2Page.RowCount; i++)
        {
            int length = random.Next(4) == 0 ? random.Next(300, 900) : random.Next(20, 260);
            Rows.Add(new Row(i, $"#{i} " + S2Page.Fill(length, i)));
        }
        _heights = Enumerable.Repeat(double.NaN, Rows.Count).ToArray();
        _tops = new double[Rows.Count + 1];
        _canvas.Add(_sentinel);
        Scroll = new ScrollView { Content = _canvas, Orientation = ScrollOrientation.Vertical };
        Scroll.Scrolled += (_, _) => Relayout();
        Scroll.SizeChanged += (_, _) => Relayout();
        var grid = new Grid { ColumnDefinitions = [new ColumnDefinition(304), new ColumnDefinition(GridLength.Star), new ColumnDefinition(420)] };
        grid.Add(Scroll, 1, 0);
        Content = grid;
    }

    void RebuildTops()
    {
        double y = 0;
        for (int i = 0; i < Rows.Count; i++)
        {
            _tops[i] = y;
            y += double.IsNaN(_heights[i]) ? Estimate : _heights[i];
        }
        _tops[Rows.Count] = y;
        Total = y;
        _topsDirty = false;
    }

    public void Relayout()
    {
        double width = Scroll.Width, viewport = Scroll.Height;
        if (width <= 0 || viewport <= 0 || _inLayout)
            return;
        _inLayout = true;
        try
        {
            if (_topsDirty)
                RebuildTops();
            double y0 = Math.Max(0, Scroll.ScrollY - Overscan), y1 = Scroll.ScrollY + viewport + Overscan;
            int first = Array.BinarySearch(_tops, 0, Rows.Count, y0);
            if (first < 0)
                first = Math.Max(0, ~first - 1);
            var keep = new HashSet<int>();
            double top = _tops[first];
            for (int i = first; i < Rows.Count && top < y1; i++)
            {
                keep.Add(i);
                if (!_realized.TryGetValue(i, out var view))
                {
                    view = _free.Count > 0 ? _free.Pop() : NewView();
                    view.BindingContext = Rows[i];
                    view.IsVisible = true;
                    _realized[i] = view;
                    _heights[i] = double.NaN;
                }
                if (double.IsNaN(_heights[i]))
                {
                    _heights[i] = Math.Ceiling(((IView)view).Measure(width, double.PositiveInfinity).Height);
                    _topsDirty = true;
                }
                AbsoluteLayout.SetLayoutBounds(view, new Rect(0, top, width, _heights[i]));
                top += _heights[i];
            }
            foreach (int index in _realized.Keys.Where(k => !keep.Contains(k)).ToArray())
            {
                var view = _realized[index];
                _realized.Remove(index);
                view.IsVisible = false;
                _free.Push(view);
            }
            if (_topsDirty)
                RebuildTops();
            if (_canvas.HeightRequest != Total)
            {
                _canvas.HeightRequest = Total;
                AbsoluteLayout.SetLayoutBounds(_sentinel, new Rect(0, Total - 1, 1, 1));
            }
        }
        finally
        {
            _inLayout = false;
        }
        if (StickToBottom && Math.Abs(Scroll.ScrollY - (Total - viewport)) > 0.5)
            _ = Scroll.ScrollToAsync(0, Math.Max(0, Total - viewport), false);
    }

    RowView NewView()
    {
        var view = new RowView();
        AbsoluteLayout.SetLayoutFlags(view, AbsoluteLayoutFlags.None);
        _canvas.Add(view);
        return view;
    }

    /// <summary>Row content changed: re-measure that row only.</summary>
    public void Invalidate(int index)
    {
        _heights[index] = double.NaN;
        if (_realized.TryGetValue(index, out var view))
            view.InvalidateMeasure();
        _topsDirty = true;
        Relayout();
    }

    public void Append(Row row)
    {
        Rows.Add(row);
        Array.Resize(ref _heights, Rows.Count);
        _heights[^1] = double.NaN;
        Array.Resize(ref _tops, Rows.Count + 1);
        _topsDirty = true;
        Relayout();
    }

    public void JumpTo(int index, bool end = false)
    {
        if (_topsDirty)
            RebuildTops();
        double target = end ? _tops[index + 1] - Scroll.Height : _tops[index];
        _ = Scroll.ScrollToAsync(0, Math.Clamp(target, 0, Math.Max(0, Total - Scroll.Height)), false);
        Relayout();
    }

    public (int First, int Last) VisibleRange()
    {
        var visible = _realized.Keys.Where(i => _tops[i + 1] > Scroll.ScrollY && _tops[i] < Scroll.ScrollY + Scroll.Height).ToArray();
        return visible.Length == 0 ? (-1, -1) : (visible.Min(), visible.Max());
    }

    public double TopOf(int index) => _tops[index];
    public double HeightOf(int index) => double.IsNaN(_heights[index]) ? -1 : _heights[index];
}
