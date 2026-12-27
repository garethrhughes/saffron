namespace Saffron.UI.Controls;

/// <summary>The first and last row to realise, inclusive. Empty when <see cref="Last"/> is below <see cref="First"/>.</summary>
public readonly record struct RowRange(int First, int Last)
{
    public static RowRange Empty { get; } = new(0, -1);

    public bool IsEmpty => Last < First;

    public bool Contains(int index) => index >= First && index <= Last;
}

/// <summary>A row and how far the viewport's top edge is below that row's top: what scrolling holds still.</summary>
public readonly record struct RowAnchor(int Index, double Offset)
{
    /// <summary>The same row after <paramref name="count"/> rows were inserted at <paramref name="insertedAt"/>.</summary>
    public RowAnchor After(int insertedAt, int count) => insertedAt <= Index ? this with { Index = Index + count } : this;

    /// <summary>
    /// The same row after <paramref name="count"/> rows were removed at <paramref name="removedAt"/>; when the row itself
    /// went, the top of where it was (re-check of 476eff0, n2).
    /// </summary>
    public RowAnchor AfterRemoving(int removedAt, int count) =>
        Index < removedAt ? this
        : Index >= removedAt + count ? this with { Index = Index - count }
        : new RowAnchor(removedAt, 0);
}

/// <summary>The keys the list answers when it has focus.</summary>
public enum ListKey
{
    PageUp,
    PageDown,
    Home,
    End,
    LineUp,
    LineDown,
}

/// <summary>
/// The virtual panel's arithmetic, with no view in it (feature brief 0001, section 6.3 rule 6): a height per
/// row with an estimate for rows not yet measured, a running sum kept in a Fenwick tree so a streaming tail
/// costs O(log n) per update, the range to realise, the anchor that holds the view still when heights above
/// it change or a page is prepended, and the stick-to-bottom flag.
/// </summary>
public sealed class VirtualListLayout(double estimate, double overscan)
{
    /// <summary>How close to the bottom still counts as "at the bottom": one pixel of rounding.</summary>
    public const double BottomTolerance = 1;

    private const int InitialCapacity = 256;

    private double[] _heights = new double[InitialCapacity];
    private bool[] _dirty = new bool[InitialCapacity];

    // Fenwick tree over _heights, one-based: _tree[i] holds the sum of a block of rows ending at row i - 1.
    private double[] _tree = new double[InitialCapacity + 1];

    public int Count { get; private set; }

    /// <summary>The height of every row together: the scroll extent.</summary>
    public double Total { get; private set; }

    private bool _stickToBottom = true;

    /// <summary>
    /// Cleared when the user scrolls up, set again at the bottom. The view scrolls to the bottom after a layout pass while
    /// it is set. Never set for a list that does not follow its tail.
    /// </summary>
    public bool StickToBottom
    {
        get => _stickToBottom && FollowsTail;
        set => _stickToBottom = value;
    }

    /// <summary>False for a list read from its top (a diff, a file list): it starts there and rows added below never move it.</summary>
    public bool FollowsTail { get; init; } = true;

    /// <summary>Set for a list whose rows are all one height (the event log): no row is ever measured.</summary>
    public double? FixedRowHeight { get; init; }

    public void Reset(int count)
    {
        Count = 0;
        Insert(0, count);
    }

    /// <summary>Adds <paramref name="count"/> unmeasured rows at <paramref name="index"/>.</summary>
    public void Insert(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Count);
        EnsureCapacity(Count + count);
        Array.Copy(_heights, index, _heights, index + count, Count - index);
        Array.Copy(_dirty, index, _dirty, index + count, Count - index);
        Array.Fill(_heights, FixedRowHeight ?? estimate, index, count);
        Array.Fill(_dirty, FixedRowHeight is null, index, count);
        Count += count;
        Rebuild();
    }

    public void Remove(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index + count, Count);
        Array.Copy(_heights, index + count, _heights, index, Count - index - count);
        Array.Copy(_dirty, index + count, _dirty, index, Count - index - count);
        Count -= count;
        Rebuild();
    }

    /// <summary>The row's content changed: it must be measured again. Until then it keeps the height it had.</summary>
    public void Invalidate(int index)
    {
        if (FixedRowHeight is null)
        {
            _dirty[index] = true;
        }
    }

    /// <summary>A better height than the estimate for a row not measured yet, which stays so.</summary>
    public void Guess(int index, double height)
    {
        if (_dirty[index])
        {
            SetHeight(index, height);
            _dirty[index] = true;
        }
    }

    public bool IsDirty(int index) => _dirty[index];

    public void SetHeight(int index, double height)
    {
        _dirty[index] = false;
        double change = height - _heights[index];
        if (change == 0)
        {
            return;
        }

        _heights[index] = height;
        Total += change;
        for (int node = index + 1; node <= Count; node += node & -node)
        {
            _tree[node] += change;
        }
    }

    public double TopOf(int index)
    {
        double sum = 0;
        for (int node = index; node > 0; node -= node & -node)
        {
            sum += _tree[node];
        }

        return sum;
    }

    public double HeightOf(int index) => _heights[index];

    /// <summary>The rows to realise for a viewport at <paramref name="offset"/>: those in view and within the overscan above and below. Beyond a row in view that is
    /// higher than the view, they are those near its end instead, at least one: the keyboard goes only to what has a view, and couldn't leave that row for the next (feature 0041).</summary>
    /// <param name="withNeighbours">False where the view is only leaving: nothing is reached from there, and a neighbour can be costly.</param>
    public RowRange Range(double offset, double viewport, bool withNeighbours = true)
    {
        if (Count == 0)
        {
            return RowRange.Empty;
        }

        int first = FirstToMeasure(RowAt(Math.Max(0, offset - overscan)));
        double bottom = offset + viewport + overscan;
        int last = first;
        double top = TopOf(first) + _heights[first];
        while (last + 1 < Count && top < bottom)
        {
            last++;
            top += _heights[last];
        }

        double limit = withNeighbours && TopOf(last) < offset + viewport && _heights[last] > viewport ? top + overscan : 0;
        while (last + 1 < Count && top < limit)
        {
            last++;
            top += _heights[last];
        }

        double start = TopOf(first);
        limit = withNeighbours && start + _heights[first] > offset && _heights[first] > viewport ? start - overscan : start;
        while (first > 0 && start > limit)
        {
            first--;
            start -= _heights[first];
        }

        return new RowRange(first, last);
    }

    /// <summary>The row at the viewport's top edge, to restore with <see cref="OffsetOf"/> after heights above it change.</summary>
    public RowAnchor AnchorAt(double offset)
    {
        if (Count == 0)
        {
            return new RowAnchor(0, 0);
        }

        int index = RowAt(offset);
        return new RowAnchor(index, offset - TopOf(index));
    }

    /// <summary>Where the anchor is now: in a row that became shorter than its offset, that row's end.</summary>
    public double OffsetOf(RowAnchor anchor)
    {
        if (Count == 0)
        {
            return 0;
        }

        int index = Math.Min(anchor.Index, Count - 1);
        return TopOf(index) + Math.Min(anchor.Offset, _heights[index]);
    }

    public double BottomOffset(double viewport) => Math.Max(0, Total - viewport);

    /// <summary>The user moved the view (a wheel, a drag, a key): the flag follows whether that left it at the bottom.</summary>
    public void UserScrolledTo(double offset, double viewport) =>
        StickToBottom = offset >= BottomOffset(viewport) - BottomTolerance;

    /// <summary>
    /// The view moved, by the user or by the platform. Reaching the bottom sets the flag; only a move up
    /// clears it, because a programmatic scroll the platform clamped short also arrives as a move.
    /// </summary>
    public void Moved(double from, double to, double viewport)
    {
        if (to >= BottomOffset(viewport) - BottomTolerance)
        {
            StickToBottom = true;
        }
        else if (to < from)
        {
            StickToBottom = false;
        }
    }

    /// <param name="line">How far an arrow key moves: one row of a list whose rows are one height.</param>
    public double OffsetAfter(ListKey key, double offset, double viewport, double line = 0) => key switch
    {
        ListKey.PageUp => Math.Max(0, offset - viewport),
        ListKey.PageDown => Math.Min(BottomOffset(viewport), offset + viewport),
        ListKey.LineUp => Math.Max(0, offset - line),
        ListKey.LineDown => Math.Min(BottomOffset(viewport), offset + line),
        ListKey.Home => 0,
        _ => BottomOffset(viewport),
    };

    /// <summary>The offset nearest <paramref name="offset"/> at which the row at <paramref name="index"/> is wholly in view.</summary>
    public double OffsetShowing(int index, double offset, double viewport)
    {
        double top = TopOf(index);
        double bottom = top + _heights[index];
        return top < offset ? top
            : bottom > offset + viewport ? bottom - viewport
            : offset;
    }

    /// <summary>True within one viewport of the top: time to page older rows in.</summary>
    public static bool IsNearTop(double offset, double viewport) => offset <= viewport;

    /// <summary>
    /// <paramref name="first"/>, or the first row to be measured among those of no height right above it: its top is the same, so <see cref="RowAt"/> passes over it, and at
    /// the top of the list no scrolling would ever reach it.
    /// </summary>
    private int FirstToMeasure(int first)
    {
        for (int index = first - 1; index >= 0 && _heights[index] == 0; index--)
        {
            first = _dirty[index] ? index : first;
        }

        return first;
    }

    /// <summary>The last row whose top is at or above <paramref name="offset"/>.</summary>
    private int RowAt(double offset)
    {
        int index = 0;
        double remaining = offset;
        for (int step = HighestPowerOfTwo(Count); step > 0; step >>= 1)
        {
            int next = index + step;
            if (next <= Count && _tree[next] <= remaining)
            {
                index = next;
                remaining -= _tree[next];
            }
        }

        return Math.Min(index, Count - 1);
    }

    private static int HighestPowerOfTwo(int value)
    {
        int power = 1;
        while (power * 2 <= value)
        {
            power *= 2;
        }

        return power;
    }

    private void EnsureCapacity(int count)
    {
        if (count <= _heights.Length)
        {
            return;
        }

        int capacity = Math.Max(count, _heights.Length * 2);
        Array.Resize(ref _heights, capacity);
        Array.Resize(ref _dirty, capacity);
        _tree = new double[capacity + 1];
    }

    private void Rebuild()
    {
        Array.Clear(_tree, 0, Count + 1);
        double total = 0;
        for (int index = 0; index < Count; index++)
        {
            total += _heights[index];
            int node = index + 1;
            _tree[node] += _heights[index];
            int parent = node + (node & -node);
            if (parent <= Count)
            {
                _tree[parent] += _tree[node];
            }
        }

        Total = total;
    }
}
