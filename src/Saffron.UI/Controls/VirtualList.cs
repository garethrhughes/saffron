using System.Windows.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.Contracts.Windowing;

namespace Saffron.UI.Controls;

/// <summary>How a <see cref="VirtualList"/> draws a row: one pooled view per kind of row, bound by its <c>BindingContext</c>.</summary>
public interface IVirtualRowTemplate
{
    /// <summary>Rows with the same key can share a view.</summary>
    object KeyOf(object row);

    View Create(object key);

    /// <summary>How high a row will be, more or less, when its content says so without a view; null for the list's estimate.</summary>
    double? GuessHeight(object row) => null;

    /// <summary>The row takes no room and gets no view, until it changes.</summary>
    bool DrawsNothing(object row) => false;
}

/// <summary>
/// A row view that may be far taller than the view and draws only the part near it (a reply's long table, feature 0041). Its height is measured as any
/// row's is and never depends on the part.
/// </summary>
public interface IPartlyShown
{
    /// <summary>What is between <paramref name="top"/> and <paramref name="bottom"/>, from the row's own top, is near the view. Either may lie outside the row.</summary>
    void ShowPart(double top, double bottom);
}

/// <summary>A row view that is told what of it is in view: a card whose buttons answer nothing until they have been seen for a while (feature 0044).</summary>
public interface IWatchesTheView
{
    /// <summary>After each scroll and each layout, whether or not it changed something for this row.</summary>
    /// <param name="view">What is shown, from the row's own top; either end may lie outside the row. Empty when nothing of the list can be seen.</param>
    /// <param name="scrolled">The user scrolled the view; false when a layout, the list itself, or what covers it may have changed it.</param>
    /// <param name="settling">The list is to scroll, as a row above that grows while it follows its end has it do: where the row then stands is told after.</param>
    void InView((double Top, double Bottom) view, bool scrolled, bool settling);
}

/// <summary>A row view that is drawn in another way where the list is too low for all of it: a card that then says how long its text is (feature 0049, AC-13).</summary>
public interface IFitsTheView
{
    /// <summary>Before each measure, so that it is so from the first paint.</summary>
    /// <param name="listHeight">How high the list is; 0 while that isn't known.</param>
    void Fit(double width, double listHeight);
}

/// <summary>
/// The Saffron virtual panel (ADR 0003; feature brief 0001, section 6.3): a list that appends and streams,
/// which the backend's <c>CollectionView</c> cannot be. Cross-platform MAUI only. One tall canvas in a
/// scroll view; row views are pooled and placed for the rows in and near the viewport; a row is measured
/// when it is first shown and when its content changed, and never otherwise; the arithmetic is
/// <see cref="VirtualListLayout"/>. A gap recorded, not built: accessibility of rows that are not realised.
/// </summary>
public sealed class VirtualList : ScrollView
{
    private const double ScrollTolerance = 0.5;
    private const int SettlePasses = 3;

    public static readonly BindableProperty SourceProperty = BindableProperty.Create(
        nameof(Source), typeof(IVirtualListSource), typeof(VirtualList), null,
        propertyChanged: (list, old, now) => ((VirtualList)list).OnSourceChanged((IVirtualListSource?)old, (IVirtualListSource?)now));

    public static readonly BindableProperty NearTopCommandProperty = BindableProperty.Create(
        nameof(NearTopCommand), typeof(ICommand), typeof(VirtualList));

    public static readonly BindableProperty ContentWidthProperty = BindableProperty.Create(
        nameof(ContentWidth), typeof(double), typeof(VirtualList), 0d,
        propertyChanged: (list, _, _) => ((VirtualList)list).OnContentWidthChanged());

    private readonly Canvas _canvas;
    private readonly Dictionary<object, View> _realised = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Stack<View>> _pool = [];
    private readonly HashSet<object> _keep = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<View> _unmeasured = [];

    // The rows given a view in this refresh, to be put in their place among the others for a screen reader.
    private readonly HashSet<object> _rented = new(ReferenceEqualityComparer.Instance);
    private VirtualListLayout _layout;
    private RowRange _range = RowRange.Empty;

    // The rows at the offset the platform last reported, while a scroll it has not shown is outstanding (feature 0033): a
    // scroll the platform clamps and never reports must not leave the rows still on screen let go. Empty when no scroll is
    // outstanding or it lies within _range.
    private RowRange _reached = RowRange.Empty;
    private double _measuredWidth = -1;
    private double _lastScrollY;

    // While the list asks for a scroll of its own, which the platform makes at once: also in the turn of the main loop that handles a wheel.
    private bool _scrollsItself;

    // Those the list is in: hidden with one of them it is still visible itself.
    private readonly List<VisualElement> _around = [];

    // The realised row that holds keyboard focus, kept while the view is away from it (feature 0027, round 4), and its index,
    // moved with the rows inserted and removed above it (round 5).
    private object? _pinned;
    private int _pinnedIndex;

    private bool _refreshing;
    private bool _wasHidden;
    private bool _scrollPosted;
    private RowAnchor? _restore;

    // While End goes on: the rows there are measured only once the view is near them, and as they grow the end moves away. Over after so many landings that found no more of it.
    private const int LandingsToEnd = 2;
    private int _landingsToEnd;

    public VirtualList()
    {
        _layout = new VirtualListLayout(RowEstimate, Overscan);
        _canvas = new Canvas(this);
        Orientation = ScrollOrientation.Vertical;
        Content = _canvas;
        Scrolled += OnScrolled;
        SizeChanged += (_, _) =>
        {
            UpdateCut();
            TellTheView(scrolled: false);
            Refresh();
        };
        _canvas.SizeChanged += (_, _) =>
        {
            ApplyScroll();
            SeekEndAfterLayout();
        };
    }

    /// <summary>
    /// Where the list posts its scroll to run after the layout pass: the view's dispatcher, or, for a test, the test's
    /// stand-in for the UI thread (feature 0023's brief: the place kept when rows above are removed).
    /// </summary>
    internal Action<Action>? Post { get; set; }

    /// <summary>The list that answers Page Up, Page Down, Home and End: the last one shown that asked to.</summary>
    public static VirtualList? KeyTarget => Shown.Count > 0 ? Shown[^1] : null;

    // The lists that take the paging keys and are shown, the last one shown at the end: when it is hidden (All threads left for
    // a thread, feature 0037) the one before it answers again. UI thread only.
    private static readonly List<VirtualList> Shown = [];

    /// <summary>How many times a row view was measured, for the test that a closed block is not measured again.</summary>
    public int MeasureCount { get; private set; }

    /// <summary>Raised with the row's index each time a row view is measured, once <see cref="Extent"/> holds its height.</summary>
    public event Action<int>? RowMeasured;

    public IVirtualListSource? Source
    {
        get => (IVirtualListSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Run when the view is within a viewport of the top: the owner pages older rows in.</summary>
    public ICommand? NearTopCommand
    {
        get => (ICommand?)GetValue(NearTopCommandProperty);
        set => SetValue(NearTopCommandProperty, value);
    }

    /// <summary>
    /// How wide the rows are, when they may be wider than the list: every row is this wide and the list scrolls
    /// sideways, all its rows together (the diff, DQ-70). 0: the rows are the list's width and it scrolls only down.
    /// </summary>
    public double ContentWidth
    {
        get => (double)GetValue(ContentWidthProperty);
        set => SetValue(ContentWidthProperty, value);
    }

    /// <summary>Set to scroll sideways through <see cref="ContentWidth"/>.</summary>
    public bool ScrollsSideways
    {
        get => Orientation == ScrollOrientation.Both;
        set => Orientation = value ? ScrollOrientation.Both : ScrollOrientation.Vertical;
    }

    /// <summary>True while rows reach past the list's right edge: the diff's fade shows (DQ-70).</summary>
    public bool IsCutAtRight { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="IsCutAtRight"/> changed.</summary>
    public event Action? CutAtRightChanged;

    /// <summary>The widest a row gets: a wider list has them in its middle, and still scrolls over all of itself. 0: as wide as the list.</summary>
    public double MostRowWidth { get; set; }

    private double RowWidth => MostRowWidth > 0 ? Math.Min(CanvasWidth, MostRowWidth) : CanvasWidth;

    /// <summary>How wide the canvas is: the rows' width or the list's, whichever is wider.</summary>
    private double CanvasWidth => ScrollsSideways ? Math.Max(Width, ContentWidth) : Width;

    public IVirtualRowTemplate? RowTemplate { get; set; }

    /// <summary>The height assumed for a row not yet measured.</summary>
    public double RowEstimate { get; set; } = Design.Metrics.Transcript.RowEstimate;

    public double Overscan { get; set; } = Design.Metrics.Transcript.Overscan;

    /// <summary>How much of a page stays in view as a page key moves: what lies over the rows at the top would hide as much of the next one.</summary>
    public double PageKeeps { get; set; }

    /// <summary>Set for rows of one height: none is ever measured.</summary>
    public double FixedRowHeight { get; set; } = -1;

    /// <summary>
    /// Set for a list that knows each row's height without a measure (All threads' headings and rows, feature 0037, AC-12): the
    /// heights are exact, fractions included, so every row's place is right before its view exists. No row is measured for its height.
    /// </summary>
    public Func<object, double>? RowHeight { get; set; }

    /// <summary>True when each row's height is given, one for all or one per row, so none is measured to learn it.</summary>
    private bool KnowsHeights => FixedRowHeight > 0 || RowHeight is not null;

    /// <summary>Empty space above the first row.</summary>
    public double TopInset { get; set; }

    /// <summary>Empty space under the last row.</summary>
    public double BottomInset { get; set; }

    /// <summary>False for a list read from its top (a diff, a file list): it starts there and rows added below never move it.</summary>
    public bool FollowsTail { get; set; } = true;

    /// <summary>
    /// Opts this list in to the Linux head's correction that finishes a programmatic scroll GTK clamped short (feature 0027,
    /// infosec L-2): set on the transcript, on the terminal's lines (feature 0044) and on the diff (feature 0050, AC-13), which is moved to a file as its rows come.
    /// </summary>
    public bool FinishesClampedScrolls { get; set; }

    /// <summary>True for a scroll view whose clamped scrolls the Linux head finishes: a marked list, and a page of fields.</summary>
    public static bool FinishesShortScrolls(BindableObject view) => view is VirtualList { FinishesClampedScrolls: true } or FormScroll;

    /// <summary>True for the list that Page Up, Page Down, Home and End move while it is shown.</summary>
    public bool TakesPagingKeys { get; set; }

    public bool StickToBottom => _layout.StickToBottom;

    /// <summary>Raised when <see cref="StickToBottom"/> changed: the terminal's "Jump to the end" (feature 0044, AC-11).</summary>
    public event Action? FollowingChanged;

    private bool _wasFollowing = true;

    /// <summary>Leaves the view where it is, though rows are added below: the user is choosing lines in it.</summary>
    public void StopFollowing()
    {
        if (_layout.StickToBottom)
        {
            RowAnchor here = AnchorAtScroll(ScrollY);
            _layout.StickToBottom = false;
            _landingsToEnd = 0;
            _restore = here;
            TellFollowing();
        }
    }

    /// <summary>The row drawn at <paramref name="y"/> from the list's own top, the nearest one when no row is there; -1 without rows.</summary>
    public int IndexAt(double y)
    {
        int last = _layout.Count - 1;
        return last < 0 ? -1 : Math.Clamp(_layout.AnchorAt(Math.Max(0, ScrollY + y - TopInset)).Index, 0, last);
    }

    private void TellFollowing()
    {
        if (_wasFollowing != StickToBottom)
        {
            _wasFollowing = StickToBottom;
            FollowingChanged?.Invoke();
        }
    }

    public int RealisedCount => _realised.Count;

    /// <summary>True while the row at <paramref name="index"/> has a view, shown: for the tests that a row in view is never let go.</summary>
    internal bool IsRealised(int index) => RealisedViewAt(index) is not null;

    /// <summary>The view of the row at <paramref name="index"/> while it has one: for the tests that a row in view is placed.</summary>
    internal View? RealisedViewAt(int index) =>
        Source is { } source && index >= 0 && index < source.Count && _realised.TryGetValue(source.RowAt(index), out View? view) ? view : null;

    /// <summary>Whether a wheel, a scroll bar or a touch of the user's is moving a view at this moment. Set once by the head; without it no move is taken for the user's.</summary>
    public static Func<bool>? IsScrolledByUser { get; set; }

    /// <summary>The user moved the view: a wheel, the scroll bar, a touch, or a key the list moves for.</summary>
    internal event Action? UserScrolled;

    /// <summary>The last row's view and height, once it is measured; null before.</summary>
    internal (View View, double Height)? LastRow =>
        Source is { Count: > 0 } source && source.Count == _layout.Count && !_layout.IsDirty(source.Count - 1) && RealisedViewAt(source.Count - 1) is { } view
            ? (view, _layout.HeightOf(source.Count - 1)) : null;

    /// <summary>True when the platform shows the list at its end with the last row whole in view: laid out, measured and scrolled to, not only asked for.</summary>
    internal bool ShowsLastRowWhole =>
        IsVisible && Height > 0 && StickToBottom && LastRow is { } last && last.Height + BottomInset <= Height
        && _canvas.Height >= Extent - ScrollTolerance && Math.Abs(ScrollY - Math.Max(0, Extent - Height)) <= ScrollTolerance;

    /// <summary>True when the platform shows the last row from its top: for one higher than the view.</summary>
    internal bool ShowsLastRowsTop =>
        IsVisible && Height > 0 && LastRow is { } last && _canvas.Height >= Extent - ScrollTolerance
        && Math.Abs(ScrollY - (Extent - BottomInset - last.Height)) <= VirtualListLayout.BottomTolerance;

    public int PooledViews => _pool.Values.Sum(stack => stack.Count) + _realised.Count;

    /// <summary>The scroll extent the panel asks for.</summary>
    public double Extent => _layout.Total + TopInset + BottomInset;

    /// <summary>The height rows are seen through: the view's, less the empty space above the first and under the last.</summary>
    private double Viewport => Height - TopInset - BottomInset;

    /// <summary>True once the row at <paramref name="index"/> has a measured height that is still good.</summary>
    public bool HasMeasuredHeight(int index) => index >= 0 && index < _layout.Count && !_layout.IsDirty(index);

    /// <summary>Raised with each key the list is asked to move for, shown or not: for the test that a host passes keys on.</summary>
    public event Action<ListKey>? KeyAsked;

    /// <summary>Moves the view as <paramref name="key"/> asks. Returns false when the list is not shown.</summary>
    public bool HandleKey(ListKey key)
    {
        KeyAsked?.Invoke(key);
        if (!IsVisible || Height <= 0)
        {
            return false;
        }

        UserScrolled?.Invoke();

        if (Extent - Height <= VirtualListLayout.BottomTolerance)
        {
            // Its rows fit, to within the pixel of rounding: there is nowhere to go, and a scroll of a fraction of a pixel is not asked for.
            return true;
        }

        // The scroll offset and the extent's end are both in the scroll view's space, insets included; a page is the height
        // the rows are seen through (feature 0033).
        double page = Math.Max(1, Viewport - PageKeeps);
        double target = key switch
        {
            ListKey.PageUp => _layout.OffsetAfter(ListKey.LineUp, ScrollY, Viewport, page),
            ListKey.PageDown => _layout.OffsetAfter(ListKey.LineDown, ScrollY, Viewport, page),
            _ => _layout.OffsetAfter(key, ScrollY, Viewport, FixedRowHeight > 0 ? FixedRowHeight : RowEstimate),
        };
        _layout.UserScrolledTo(target, Viewport);
        _landingsToEnd = key == ListKey.End && !_layout.StickToBottom && !IsAtEnd ? LandingsToEnd : 0;
        _restore = _layout.StickToBottom ? null : _landingsToEnd > 0 ? EndAnchor() : AnchorAtScroll(target);
        TellFollowing();
        PostScroll();
        return true;
    }

    // There no scroll is asked for, so none lands: what waits for one would take the view along with the next rows (review of feature 0050, Major 1).
    private bool IsAtEnd => Extent - Height - ScrollY <= ScrollTolerance;

    // The place whose view ends with the last row and the space under it.
    private RowAnchor? EndAnchor() => _layout.Count == 0 ? null : new RowAnchor(_layout.Count - 1, _layout.HeightOf(_layout.Count - 1) + BottomInset - Height);

    /// <summary>
    /// The row at scroll offset <paramref name="scrollY"/>; above the first row, inside the top inset, the first row less how far
    /// above it, so a return to the very top keeps the inset in view.
    /// </summary>
    private RowAnchor AnchorAtScroll(double scrollY) =>
        scrollY < TopInset ? new RowAnchor(0, scrollY - TopInset) : _layout.AnchorAt(scrollY - TopInset);

    /// <summary>Where the view is, or is on its way to: the scroll offset, before the platform shows it.</summary>
    internal double GoingTo => ScrollTarget() ?? ScrollY;

    /// <summary>The row at a scroll offset, the nearest one when there is none; -1 without rows.</summary>
    internal int IndexAtOffset(double offset) => _layout.Count == 0 ? -1 : Math.Clamp(_layout.AnchorAt(Math.Max(0, offset - TopInset)).Index, 0, _layout.Count - 1);

    /// <summary>The scroll offset a row begins at.</summary>
    internal double OffsetOfRow(int index) => TopInset + _layout.TopOf(index);

    /// <summary>
    /// Goes to a place that the list's owner chose, not the user: <paramref name="over"/> px of the row above the view's edge, or under it when that is less than nothing, or as
    /// near as there is to go. False while the list has no size: its owner asks again once it has.
    /// </summary>
    internal bool Aim(int index, double over)
    {
        if (Height <= 0 || index < 0 || index >= _layout.Count)
        {
            return false;
        }

        _layout.StickToBottom = false;
        _landingsToEnd = 0;
        _restore = AnchorAtScroll(Math.Clamp(OffsetOfRow(index) + over, 0, Math.Max(0, Extent - Height)));
        TellFollowing();
        Refresh();
        return true;
    }

    /// <summary>Goes to the end again: rows came there after End was pressed.</summary>
    internal void SeekEnd()
    {
        if (Height > 0 && _layout.Count > 0 && !IsAtEnd)
        {
            _landingsToEnd = LandingsToEnd;
            _restore = EndAnchor();
            Refresh();
        }
    }

    /// <summary>The same rows are drawn in another way, with other heights that are known. The view stays at its row.</summary>
    /// <param name="line">What an arrow key moves by.</param>
    internal void Restyle(IVirtualRowTemplate template, Func<object, double> heights, double line)
    {
        RowAnchor? here = _layout.Count > 0 ? Place() : null;
        if (RowTemplate is not null)
        {
            ReleaseAll();
            ForgetPool();
        }

        (RowTemplate, RowHeight, RowEstimate) = (template, heights, line);
        TakeKnownHeights(0, _layout.Count);
        if (here is { } place)
        {
            Hold(place);
        }

        Refresh();
    }

    /// <summary>Moves the rows sideways by <paramref name="step"/>, within their width. Returns false when it cannot move that way.</summary>
    public bool ScrollSideways(double step)
    {
        if (!IsVisible || Width <= 0 || !ScrollsSideways)
        {
            return false;
        }

        double target = Math.Clamp(ScrollX + step, 0, Math.Max(0, CanvasWidth - Width));
        if (Math.Abs(target - ScrollX) <= ScrollTolerance)
        {
            return false;
        }

        _ = ScrollToAsync(target, ScrollY, false);
        return true;
    }

    /// <summary>Scrolls no further than it must to bring the row at <paramref name="index"/> wholly into view (a selection moved by a key).</summary>
    public void BringIntoView(int index)
    {
        if (index < 0 || index >= _layout.Count || Height <= 0)
        {
            return;
        }

        double offset = Math.Max(0, ScrollY - TopInset);
        double target = _layout.OffsetShowing(index, offset, Height - TopInset);
        if (Math.Abs(target - offset) <= ScrollTolerance)
        {
            return;
        }

        _layout.UserScrolledTo(target + TopInset, Viewport);
        _landingsToEnd = 0;
        _restore = _layout.StickToBottom ? null : _layout.AnchorAt(target);
        TellFollowing();
        PostScroll();
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsVisible) || propertyName == nameof(Window))
        {
            Shown.Remove(this);
            if (TakesPagingKeys && IsVisible && Window is not null)
            {
                Shown.Add(this);
            }
        }

        if (propertyName is nameof(Window) or nameof(Parent))
        {
            FollowAround();
        }

        if (propertyName == nameof(IsVisible))
        {
            OnShownOrHidden();
        }
    }

    /// <summary>
    /// What came while the list was hidden, itself or with what it is in, gets its views and its heights with the first layout after it is shown. Not as
    /// <c>IsVisible</c> changes: MAUI tells the platform after that, and what is measured before is measured in a hidden view.
    /// </summary>
    protected override Size ArrangeOverride(Rect bounds)
    {
        Size size = base.ArrangeOverride(bounds);
        if (_wasHidden && IsInAShownPlace())
        {
            _wasHidden = false;
            Refresh();
        }

        return size;
    }

    private void OnSourceChanged(IVirtualListSource? old, IVirtualListSource? now)
    {
        if (old is not null)
        {
            old.WasReset -= OnReset;
            old.Inserted -= OnInserted;
            old.Removed -= OnRemoved;
            old.Invalidated -= OnInvalidated;
            old.Replaced -= OnReplaced;
            old.EndRevealed -= OnEndRevealed;
        }

        if (now is not null)
        {
            now.WasReset += OnReset;
            now.Inserted += OnInserted;
            now.Removed += OnRemoved;
            now.Invalidated += OnInvalidated;
            now.Replaced += OnReplaced;
            now.EndRevealed += OnEndRevealed;
        }

        OnReset();
    }

    private void OnReset()
    {
        _layout = new VirtualListLayout(RowEstimate, Overscan) { FixedRowHeight = FixedRowHeight > 0 ? FixedRowHeight : null, FollowsTail = FollowsTail };
        _layout.Reset(Source?.Count ?? 0);
        TakeKnownHeights(0, _layout.Count);
        TakeGuesses(0, _layout.Count);
        ReleaseAll();
        _landingsToEnd = 0;
        _restore = null;
        TellFollowing();
        if (!FollowsTail && (ScrollY > 0 || ScrollX > 0))
        {
            // Other rows altogether (another file's lines): they are read from their top and their start.
            _lastScrollY = 0;
            _ = ScrollToAsync(0, 0, false);
        }

        Refresh();
    }

    private void OnInserted(int index, int count)
    {
        if (_pinned is not null && index <= _pinnedIndex)
        {
            _pinnedIndex += count;
        }

        // A page prepended above the view must not move what the view shows. A list read from its top and still there stays
        // there instead: a row that comes in first (All threads' newest waiting thread, feature 0037) is seen.
        RowAnchor before = Place();
        bool isAbove = index <= AnchorAtScroll(ScrollY).Index;
        _layout.Insert(index, count);
        TakeKnownHeights(index, count);
        TakeGuesses(index, count);
        Hold(IsTop(before) ? before : before.After(index, count));
        Refresh(isPushedDown: isAbove);
    }

    private void OnRemoved(int index, int count)
    {
        if (_pinned is { } pinned && _pinnedIndex >= index)
        {
            if (_pinnedIndex < index + count)
            {
                // The kept row has left the rows (a card answered or rebuilt): its view goes now, and GTK moves the focus on.
                _pinned = null;
                Release(pinned);
            }
            else
            {
                _pinnedIndex -= count;
            }
        }

        // Rows removed above the view (a live output's window sliding) must not move what it shows either (re-check of
        // 476eff0, n2).
        RowAnchor after = Place().AfterRemoving(index, count);
        _layout.Remove(index, count);
        Hold(after);
        Refresh();
    }

    /// <summary>
    /// True for the top of a list read from its top. The place may be one still waiting to be scrolled to: a removal leaves one,
    /// and the insert that comes with it (a thread that changes group) must find the list at its top too.
    /// </summary>
    private bool IsTop(RowAnchor place) => !FollowsTail && place is { Index: 0, Offset: <= ScrollTolerance };

    /// <summary>
    /// The place to keep after rows came or went. The top of a list read from its top is its very top, the space above the first
    /// row included: nothing to scroll while the view is there, and else a scroll to it. A list that sticks to its end keeps that.
    /// </summary>
    private void Hold(RowAnchor place)
    {
        if (!_layout.StickToBottom)
        {
            _restore = !IsTop(place) ? place : ScrollY <= TopInset ? null : new RowAnchor(0, -TopInset);
        }
    }

    /// <summary>
    /// Where the view is: the place still waiting to be scrolled to, when changes come together (a removal then an insert
    /// before the scroll lands), else the row at the scroll offset.
    /// </summary>
    private RowAnchor Place() => _restore ?? AnchorAtScroll(ScrollY);

    private void OnInvalidated(int index)
    {
        _layout.Invalidate(index);
        TakeKnownHeights(index, 1);
        Refresh();
    }

    /// <summary>
    /// The row keeps its place and its height until the new one is measured, so the view's place is found as if the row itself had
    /// changed. The old row's view goes when the rows out of range do.
    /// </summary>
    private void OnReplaced(int index)
    {
        if (_pinned is not null && _pinnedIndex == index)
        {
            _pinned = null;
        }

        OnInvalidated(index);
    }

    /// <summary>Gives the layout the heights <see cref="RowHeight"/> knows for <paramref name="count"/> rows from <paramref name="first"/>.</summary>
    private void TakeKnownHeights(int first, int count)
    {
        if (RowHeight is not { } heightOf || Source is not { } source)
        {
            return;
        }

        for (int index = first; index < first + count; index++)
        {
            _layout.SetHeight(index, heightOf(source.RowAt(index)));
        }
    }

    private void TakeGuesses(int first, int count)
    {
        if (KnowsHeights || RowTemplate is not { } template || Source is not { } source)
        {
            return;
        }

        for (int index = first; index < first + count; index++)
        {
            if (template.GuessHeight(source.RowAt(index)) is { } height)
            {
                _layout.Guess(index, height);
            }
        }
    }

    /// <summary>
    /// The last row waits for the user (feature 0027): the view goes to the end, where that row is whole and at the bottom,
    /// and follows it again. Only this once: a user who then scrolls up is left where they go. A row holding keyboard focus
    /// is kept while the view moves away from it (round 4: see <see cref="TrackFocus"/>), so the focus is not lost.
    /// </summary>
    internal void ShowEnd() => OnEndRevealed();

    /// <summary>The last row, higher than the view, is scrolled to from its top.</summary>
    internal void ShowLastRowsTop()
    {
        _layout.StickToBottom = false;
        _landingsToEnd = 0;
        _restore = new RowAnchor(_layout.Count - 1, 0);
        TellFollowing();
        Refresh();
    }

    /// <summary>
    /// The row is scrolled to <paramref name="top"/> from its own top, or as near as there is to go: asked for by the user, as a key is.
    /// </summary>
    internal void ShowFrom(object row, double top)
    {
        if (Source is not { } source || Height <= 0 || IndexOf(source, row) is not { } index)
        {
            return;
        }

        UserScrolled?.Invoke();
        double target = Math.Clamp(TopInset + _layout.TopOf(index) + top, 0, Math.Max(0, Extent - Height));
        _layout.UserScrolledTo(target, Viewport);
        _landingsToEnd = 0;
        _restore = _layout.StickToBottom ? null : AnchorAtScroll(target);
        TellFollowing();
        PostScroll();
    }

    /// <summary>The list a view is a row of, or in one; null when it is in none.</summary>
    internal static VirtualList? Around(View view)
    {
        Element? at = view.Parent;
        while (at is not null and not VirtualList)
        {
            at = at.Parent;
        }

        return (VirtualList?)at;
    }

    /// <summary>Something lies over the list, so that nobody sees its rows: a dialog, a panel. Its owner says so.</summary>
    internal bool IsCovered
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                TellTheView(scrolled: false);
            }
        }
    }

    /// <summary>The menu of its own text is open: the list counts as covered (feature 0048, AC-6b). Whoever opens the menu says so, not whoever draws it.</summary>
    internal bool HasMenu
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                TellTheView(scrolled: false);
            }
        }
    }

    /// <summary>Saffron is bringing a row into view, over some frames and by ways round: what goes by until it is there is not what the user is shown.</summary>
    internal bool IsBringing
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                TellTheView(scrolled: false);
            }
        }
    }

    /// <summary>
    /// The user holds a selection in the rows and may move the view with it (feature 0048, AC-6): what comes by isn't read, so no row counts as seen until they let go, and
    /// then from the beginning. The list doesn't follow its end meanwhile; it does again after, unless they moved it, or when a row came that waits for them.
    /// </summary>
    internal bool IsSelecting
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            if (value)
            {
                (_followsAfter, _revealsAfter) = (StickToBottom, false);
                StopFollowing();
            }

            TellTheView(scrolled: false);
            if (!value && (_followsAfter || _revealsAfter))
            {
                OnEndRevealed();
            }
        }
    }

    private bool _followsAfter;
    private bool _revealsAfter;

    /// <summary>Moves the view by a step of a selection's (<see cref="IsSelecting"/>), as far as there is to go. False when it was there.</summary>
    internal bool ScrollBySelection(double step)
    {
        double from = _restore is null ? ScrollY : ScrollTarget() ?? ScrollY;
        double target = Math.Clamp(from + step, 0, Math.Max(0, Extent - Height));
        if (Math.Abs(target - from) <= ScrollTolerance)
        {
            return false;
        }

        UserScrolled?.Invoke();
        _followsAfter = false;
        _layout.UserScrolledTo(target, Viewport);
        _layout.StickToBottom = false;
        _landingsToEnd = 0;
        _restore = AnchorAtScroll(target);
        TellFollowing();
        PostScroll();
        return true;
    }

    /// <summary>The rows that have a view, by their place.</summary>
    internal IEnumerable<(int Index, View View)> RealisedRows =>
        new[] { _range, _reached }.SelectMany(range => Enumerable.Range(range.First, Math.Max(0, range.Last - range.First + 1))).Distinct().Order()
            .Select(index => (index, RealisedViewAt(index))).Where(row => row.Item2 is not null).Select(row => (row.index, row.Item2!));

    /// <summary>Rows got views, or lost them.</summary>
    internal event Action? RowsPlaced;

    /// <summary>The list is on the screen, whether or not something lies over it.</summary>
    internal bool IsShown => Height > 0 && IsInAShownPlace();

    /// <summary>Where a row begins, from the list's top edge, also one without a view.</summary>
    internal double ShownTopOf(int index) => TopInset + _layout.TopOf(index) - ScrollY;

    private bool CanBeSeen() => IsInAShownPlace() && Height > 0 && !IsCovered && !HasMenu && !IsBringing && !IsSelecting;

    /// <summary>Neither the list nor what it is in is hidden: a page left for Settings hides the workspace, and its lists stay visible themselves.</summary>
    private bool IsInAShownPlace()
    {
        for (Element? at = this; at is VisualElement element; at = at.Parent)
        {
            if (!element.IsVisible)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Tells the rows that watch what of them is shown: the view moved, or they did.</summary>
    private void TellTheView(bool scrolled)
    {
        if (Source is not { } source)
        {
            return;
        }

        // Copied, when there are any: a row told of the view may have itself measured again.
        KeyValuePair<object, View>[] watching = _realised.Any(static row => row.Value is IWatchesTheView) ? [.. _realised.Where(static row => row.Value is IWatchesTheView)] : [];
        bool canBeSeen = watching.Length > 0 && CanBeSeen();
        bool settling = canBeSeen && !scrolled && !_scrollsItself && IsScrollOutstanding();
        foreach ((object row, View view) in watching)
        {
            if (IndexOf(source, row) is { } index)
            {
                double top = TopInset + _layout.TopOf(index);
                ((IWatchesTheView)view).InView(canBeSeen ? (ScrollY - top, ScrollY + Height - top) : default, scrolled, settling);
            }
        }
    }

    private void FollowAround()
    {
        foreach (VisualElement element in _around)
        {
            element.PropertyChanged -= OnAroundChanged;
        }

        _around.Clear();
        for (Element? at = Parent; at is not null; at = at.Parent)
        {
            if (at is VisualElement element)
            {
                element.PropertyChanged += OnAroundChanged;
                _around.Add(element);
            }
        }
    }

    private void OnAroundChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Parent))
        {
            FollowAround();
        }
        else if (args.PropertyName == nameof(IsVisible))
        {
            OnShownOrHidden();
        }
    }

    private void OnShownOrHidden()
    {
        _wasHidden = true;
        TellTheView(scrolled: false);

        // Shown again with what it is in, at the place and the size it had: without this no layout need come.
        ((IView)this).InvalidateMeasure();
    }

    // Rows that watch are few and near the end.
    private static int? IndexOf(IVirtualListSource source, object row)
    {
        for (int index = source.Count - 1; index >= 0; index--)
        {
            if (ReferenceEquals(source.RowAt(index), row))
            {
                return index;
            }
        }

        return null;
    }

    private void OnEndRevealed()
    {
        if (IsSelecting)
        {
            // Not from under the pointer that holds a selection.
            _revealsAfter = true;
            return;
        }

        _layout.StickToBottom = true;
        _restore = null;
        TellFollowing();
        Refresh();
    }

    private void OnScrolled(object? sender, ScrolledEventArgs args)
    {
        // A move down that stops short of the bottom is a programmatic scroll the platform clamped (spike S2),
        // not the user leaving the bottom; only a move up clears the flag.
        _layout.Moved(_lastScrollY, args.ScrollY, Viewport);
        _lastScrollY = args.ScrollY;
        TellFollowing();
        TellTheView(scrolled: !_scrollsItself);
        if (!_scrollsItself && IsScrolledByUser?.Invoke() == true)
        {
            UserScrolled?.Invoke();
        }

        // Whether this was the restore landing or the user moving on, the anchor has done its work, unless it is the end that is sought.
        bool seeksEnd = _landingsToEnd > 0 && !_layout.StickToBottom && (_scrollsItself || IsScrolledByUser?.Invoke() != true);
        double extent = Extent;
        _restore = seeksEnd ? EndAnchor() : null;
        UpdateCut();
        Refresh();
        if (seeksEnd)
        {
            bool isThere = IsAtEnd;
            _landingsToEnd = isThere ? 0 : Math.Abs(Extent - extent) > ScrollTolerance ? LandingsToEnd : _landingsToEnd - 1;
            _restore = _landingsToEnd > 0 ? EndAnchor() : null;
        }
        else
        {
            _landingsToEnd = 0;
        }

        if (!_layout.StickToBottom && VirtualListLayout.IsNearTop(args.ScrollY, Height) && NearTopCommand?.CanExecute(null) == true)
        {
            NearTopCommand.Execute(null);
        }
    }

    /// <summary>
    /// Realises the rows in range, measures the ones that need it, and asks for one layout pass. Not while the list is hidden, itself or with what it is in:
    /// GTK does not measure what is in a hidden view reliably, and a height is measured once (an approval that came under the maximised terminal was drawn 1 px high).
    /// </summary>
    /// <param name="isPushedDown">
    /// Rows came in above the view: what it shows went down with its rows, and is where the view is going. Where the view was is now the new rows' place, which is never drawn: the scroll
    /// lands in the layout that places them. Views for those were most of what a page of an older thread cost (feature 0048). The next refresh looks there again, should the scroll not land.
    /// </param>
    private void Refresh(bool isPushedDown = false)
    {
        if (_refreshing || !IsInAShownPlace() || Source is not { } source || RowTemplate is null || Width <= 0 || Height <= 0)
        {
            return;
        }

        _refreshing = true;
        try
        {
            TrackFocus();
            if (_measuredWidth != CanvasWidth)
            {
                // Wrapping depends on the width: every height is stale, but for heights that are given.
                _measuredWidth = CanvasWidth;
                if (KnowsHeights)
                {
                    foreach ((object row, View view) in _realised)
                    {
                        ((IView)view).Measure(RowWidth, FixedRowHeight > 0 ? FixedRowHeight : RowHeight!(row));
                    }
                }
                else
                {
                    for (int index = 0; index < _layout.Count; index++)
                    {
                        _layout.Invalidate(index);
                    }
                }
            }

            double offset = Math.Max(0, ScrollY - TopInset);
            RowAnchor anchor = _restore ?? _layout.AnchorAt(offset);
            for (int pass = 0; pass < SettlePasses; pass++)
            {
                // In the rows' space, as offset is: the scroll view's end less the space above the first row. A range reckoned
                // anywhere else lets go a row that _reached then brings back, to be measured again (issue #90).
                double At() => _layout.StickToBottom ? Math.Max(0, Extent - Height - TopInset) : _layout.OffsetOf(anchor);
                RowRange Going() => _layout.Range(At(), Height);
                RowRange Leaving() => _layout.Range(offset, Height, withNeighbours: false);
                bool measured = RealiseFrom(source, _layout.StickToBottom ? _layout.Count - 1 : anchor.Index, Going);
                RowRange reached = RowRange.Empty;
                if (!isPushedDown && IsScrollOutstanding() && !IsWithin(Leaving(), Going()))
                {
                    measured |= RealiseFrom(source, Leaving().First, Leaving);
                    reached = Leaving();
                }

                RowRange range = Going();
                reached = IsWithin(reached, range) ? RowRange.Empty : reached;
                _range = range;
                _reached = reached;
                if (!measured)
                {
                    break;
                }
            }

            // Rows are let go only once the range has settled. A new row comes in at the estimate and is then
            // measured, which moves the range one way and back: letting a row go in between would bring it
            // back as a new view, and a row that is already measured would be measured again.
            ReleaseOutside(source);
            PutInOrder(source);
            ShowParts(source, offset, _layout.StickToBottom ? Math.Max(0, Extent - Height - TopInset) : _layout.OffsetOf(anchor));
            RowsPlaced?.Invoke();

            if (!_layout.StickToBottom && Math.Abs(_layout.OffsetOf(anchor) - offset) > ScrollTolerance)
            {
                // Estimates above the view were replaced by measured heights: hold the view on its row.
                _restore = anchor;
            }

            ((IView)_canvas).InvalidateMeasure();
            if (_layout.StickToBottom || _restore is not null)
            {
                PostScroll();
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private static bool IsWithin(RowRange inner, RowRange outer) => outer.First <= inner.First && inner.Last <= outer.Last;

    /// <summary>
    /// Realises the rows of <paramref name="near"/>, those in and near the view, outwards from the row that holds it still: down from it, then up.
    /// What is in range is looked up again after each row that turned out higher or lower than thought, so that of a list of tall rows no more
    /// are measured than are near the view. Returns true when a height changed.
    /// </summary>
    private bool RealiseFrom(IVirtualListSource source, int first, Func<RowRange> near)
    {
        bool changed = false;
        RowRange range = near();
        first = Math.Clamp(first, range.First, Math.Max(range.First, range.Last));
        for (int index = first; index <= range.Last; index++)
        {
            Step(index);
        }

        for (int index = first - 1; index >= range.First; index--)
        {
            Step(index);
        }

        return changed;

        void Step(int index)
        {
            if (Realise(source, index))
            {
                changed = true;
                range = near();
            }
        }
    }

    /// <summary>Gives the row a view and, when it needs it, its height. Returns true when that changed.</summary>
    private bool Realise(IVirtualListSource source, int index)
    {
        object row = source.RowAt(index);
        if (RowTemplate!.DrawsNothing(row))
        {
            return TakeNoRoom(row, index);
        }

        bool isNew = !_realised.TryGetValue(row, out View? view);
        if (isNew)
        {
            view = Rent(row);
            _realised.Add(row, view);
            _rented.Add(row);
        }

        if (KnowsHeights || (!isNew && !_layout.IsDirty(index)))
        {
            return false;
        }

        (view as IFitsTheView)?.Fit(RowWidth, Math.Max(0, Height));
        double before = _layout.HeightOf(index);
        double height = Math.Ceiling(((IView)view!).Measure(RowWidth, double.PositiveInfinity).Height);
        MeasureCount++;

        // The height goes in first: a listener sizing the list from its extent reads this row's height, not its estimate.
        _layout.SetHeight(index, height);
        RowMeasured?.Invoke(index);
        return height != before;
    }

    private bool TakeNoRoom(object row, int index)
    {
        if (_realised.ContainsKey(row))
        {
            _pinned = ReferenceEquals(_pinned, row) ? null : _pinned;
            Release(row);
        }

        if (!_layout.IsDirty(index))
        {
            return false;
        }

        bool changed = _layout.HeightOf(index) != 0;
        _layout.SetHeight(index, 0);
        return changed;
    }

    /// <summary>A view is where the row it had was: each row that has just got one goes before the next row's. A row kept only for its focus stays where it is.</summary>
    private void PutInOrder(IVirtualListSource source)
    {
        if (_rented.Count == 0)
        {
            return;
        }

        View? next = null;
        foreach (RowRange range in _reached.First > _range.First ? [_reached, _range] : new[] { _range, _reached })
        {
            for (int index = Math.Min(range.Last, source.Count - 1); index >= range.First; index--)
            {
                object row = source.RowAt(index);
                if (_realised.TryGetValue(row, out View? view))
                {
                    if (_rented.Remove(row))
                    {
                        view.Handler?.Invoke(SiblingOrder.Command, new SiblingOrder(next));
                    }

                    next = view;
                }
            }
        }

        _rented.Clear();
    }

    /// <summary>Tells a row that draws only a part of itself which part: from the higher of where the view is and where it is going, to the lower.</summary>
    private void ShowParts(IVirtualListSource source, double offset, double at)
    {
        double from = Math.Min(offset, at) - Overscan;
        double to = Math.Max(offset, at) + Height + Overscan;
        foreach (RowRange range in new[] { _range, _reached })
        {
            for (int index = range.First; index <= range.Last && index < source.Count; index++)
            {
                if (_realised.TryGetValue(source.RowAt(index), out View? view) && view is IPartlyShown partly)
                {
                    double top = _layout.TopOf(index);
                    partly.ShowPart(from - top, to - top);
                }
            }
        }
    }

    private void ReleaseOutside(IVirtualListSource source)
    {
        _keep.Clear();
        foreach (RowRange range in new[] { _range, _reached })
        {
            for (int index = range.First; index <= range.Last && index < source.Count; index++)
            {
                _keep.Add(source.RowAt(index));
            }
        }

        if (_pinned is not null)
        {
            _keep.Add(_pinned);
        }

        foreach (object row in _realised.Keys.Where(row => !_keep.Contains(row)).ToArray())
        {
            Release(row);
        }
    }

    /// <summary>
    /// Keeps <see cref="_pinned"/> on the realised row whose view holds keyboard focus (a button, or a keyboard stop, in it).
    /// GTK drops the focus of a widget that is hidden, so a row the view moves away from (a card brought into view, feature
    /// 0027) is kept, shown and placed where its row is, until the focus leaves it or the row leaves the rows. Called at the
    /// start of each refresh. Every realised row but the kept one lies in <see cref="_range"/> or <see cref="_reached"/>; each is read through the rows
    /// as they are now, so a row an insert or removal moved is found at its new index, or not found and kept in range by the
    /// view's anchor.
    /// </summary>
    private void TrackFocus()
    {
        if (_pinned is { } kept && _realised.TryGetValue(kept, out View? keptView) && HoldsFocus(keptView))
        {
            return;
        }

        _pinned = null;
        if (Source is not { } source)
        {
            return;
        }

        foreach (RowRange range in new[] { _range, _reached })
        {
            for (int index = range.First; index <= range.Last && index < source.Count; index++)
            {
                object row = source.RowAt(index);
                if (_realised.TryGetValue(row, out View? view) && HoldsFocus(view))
                {
                    _pinned = row;
                    _pinnedIndex = index;
                    return;
                }
            }
        }
    }

    // A text that a press gave the keyboard is neither: only the platform knows of it. Let go of, GTK would give the keyboard to what comes next, a card's button (feature 0048, AC-6).
    private static bool HoldsFocus(View view) => Holds(view, ContentButton.KeyboardFocused) || Holds(view, KeyboardStop.Focused)
        || (view is Selecting.IDrawsSelection && KeyboardFocus.IsInPlatform?.Invoke(view) == true);

    private static bool Holds(View view, Element? focus)
    {
        for (Element? at = focus; at is not null; at = at.Parent)
        {
            if (ReferenceEquals(at, view))
            {
                return true;
            }
        }

        return false;
    }

    private View Rent(object row)
    {
        object key = RowTemplate!.KeyOf(row);
        View view;
        if (_pool.TryGetValue(key, out Stack<View>? free) && free.Count > 0)
        {
            view = free.Pop();
        }
        else
        {
            view = RowTemplate.Create(key);
            _canvas.Add(view);
            if (KnowsHeights)
            {
                // No row of a list that knows its heights is measured, but a view that was never measured has no desired size
                // and its centred content is arranged at nothing: each pooled view is measured once, in the layout
                // pass that first places it. Not now: a view just added may have no size to give yet.
                _unmeasured.Add(view);
            }
        }

        view.BindingContext = row;
        view.IsVisible = true;
        return view;
    }

    private void Release(object row)
    {
        View view = _realised[row];
        _realised.Remove(row);
        object key = RowTemplate!.KeyOf(row);
        view.IsVisible = false;
        view.BindingContext = null;
        if (!_pool.TryGetValue(key, out Stack<View>? free))
        {
            free = new Stack<View>();
            _pool.Add(key, free);
        }

        free.Push(view);
    }

    /// <summary>The views at rest were made by a template that is no longer used: they draw a row as that one did.</summary>
    private void ForgetPool()
    {
        foreach (View view in _pool.Values.SelectMany(static free => free))
        {
            _unmeasured.Remove(view);
            _canvas.Remove(view);
        }

        _pool.Clear();
    }

    private void ReleaseAll()
    {
        _pinned = null;
        foreach (object row in _realised.Keys.ToArray())
        {
            Release(row);
        }

        _range = RowRange.Empty;
        _reached = RowRange.Empty;
    }

    /// <summary>
    /// The scroll is applied after the layout pass that follows a batch, never per token: once from the
    /// dispatcher and again when the canvas has its new size (a scroll asked for before the platform has the
    /// new extent lands one update short, spike S2).
    /// </summary>
    private void PostScroll()
    {
        if (_scrollPosted)
        {
            return;
        }

        _scrollPosted = true;
        Action apply = () =>
        {
            _scrollPosted = false;
            ApplyScroll();
        };
        if (Post is { } post)
        {
            post(apply);
        }
        else
        {
            Dispatcher.Dispatch(apply);
        }
    }

    /// <summary>Where the view is to be scrolled to, in the scroll view's space: its end while it sticks there, else its anchor's place; null when it stays.</summary>
    private double? ScrollTarget() =>
        _layout.StickToBottom ? Math.Max(0, Extent - Height)
        : _restore is { } anchor ? Math.Min(_layout.OffsetOf(anchor) + TopInset, Math.Max(0, Extent - Height))
        : null;

    /// <summary>True while the platform has not yet shown the view where it is to be scrolled to.</summary>
    private bool IsScrollOutstanding() => ScrollTarget() is { } y && Math.Abs(ScrollY - y) > ScrollTolerance;

    // GTK's scroll view still has its old height while the canvas is told its new one, and goes no further than that: once more when this layout is over.
    private void SeekEndAfterLayout()
    {
        if (_landingsToEnd == 0)
        {
            return;
        }

        if (Post is { } post)
        {
            post(Seek);
        }
        else
        {
            Dispatcher.DispatchDelayed(TimeSpan.Zero, Seek);
        }

        void Seek()
        {
            if (_landingsToEnd > 0)
            {
                _restore = EndAnchor();
                ApplyScroll();
            }
        }
    }

    private void ApplyScroll()
    {
        if (Height <= 0)
        {
            return;
        }

        if (ScrollTarget() is not { } y)
        {
            return;
        }

        if (!_layout.StickToBottom && _canvas.Height >= Extent - ScrollTolerance)
        {
            _restore = null;
        }

        if (Math.Abs(ScrollY - y) > ScrollTolerance)
        {
            _lastScrollY = Math.Min(_lastScrollY, y);
            _scrollsItself = true;
            _ = ScrollToAsync(ScrollX, y, false);
            _scrollsItself = false;
        }
    }

    private void OnContentWidthChanged()
    {
        ((IView)_canvas).InvalidateMeasure();
        UpdateCut();
        Refresh();
    }

    private void UpdateCut()
    {
        bool cut = ScrollsSideways && Width > 0 && ScrollX + Width < CanvasWidth - ScrollTolerance;
        if (cut != IsCutAtRight)
        {
            IsCutAtRight = cut;
            CutAtRightChanged?.Invoke();
        }
    }

    /// <summary>The tall canvas: its height is the scroll extent, and it places only the realised rows.</summary>
    private sealed class Canvas : Layout
    {
        private readonly VirtualList _list;

        // The backend's layout panel takes its scroll extent from its arranged children, not from its own
        // size (backend gap 17), so a 1px child is kept at the very bottom.
        private readonly BoxView _sentinel = new() { WidthRequest = 1, HeightRequest = 1, InputTransparent = true, Opacity = 0 };

        public Canvas(VirtualList list)
        {
            _list = list;
            Add(_sentinel);
        }

        protected override ILayoutManager CreateLayoutManager() => new Manager(this);

        private sealed class Manager(Canvas canvas) : ILayoutManager
        {
            public Size Measure(double widthConstraint, double heightConstraint)
            {
                ((IView)canvas._sentinel).Measure(1, 1);
                VirtualList list = canvas._list;
                double width = list.ScrollsSideways ? list.CanvasWidth : double.IsInfinity(widthConstraint) ? list.Width : widthConstraint;
                return new Size(width, list.Extent);
            }

            public Size ArrangeChildren(Rect bounds)
            {
                VirtualList list = canvas._list;
                if (list.Source is { } source)
                {
                    RowRange range = list._range;
                    double rowWidth = list.ScrollsSideways ? Math.Max(bounds.Width, list.CanvasWidth) : bounds.Width;
                    for (int index = range.First; index <= range.Last && index < source.Count; index++)
                    {
                        Place(list, source.RowAt(index), index, rowWidth);
                    }

                    // The rows where the platform still shows the view, until its scroll lands (feature 0033).
                    RowRange reached = list._reached;
                    for (int index = reached.First; index <= reached.Last && index < source.Count; index++)
                    {
                        if (!range.Contains(index))
                        {
                            Place(list, source.RowAt(index), index, rowWidth);
                        }
                    }

                    // The row kept for its focus, when the view is away from it, is placed where its row is.
                    if (list._pinned is { } pinned && (list._pinnedIndex < range.First || list._pinnedIndex > range.Last))
                    {
                        Place(list, pinned, list._pinnedIndex, rowWidth);
                    }
                }

                // With rows wider than the list, the sentinel also holds the extent sideways.
                double right = list.ScrollsSideways ? Math.Max(0, Math.Max(bounds.Width, list.CanvasWidth) - 1) : 0;
                ((IView)canvas._sentinel).Arrange(new Rect(right, Math.Max(0, list.Extent - 1), 1, 1));
                list.TellTheView(scrolled: false);
                return new Size(bounds.Width, list.Extent);
            }

            private static void Place(VirtualList list, object row, int index, double rowWidth)
            {
                if (!list._realised.TryGetValue(row, out View? view))
                {
                    return;
                }

                double top = list.TopInset + list._layout.TopOf(index);
                double bottom = top + list._layout.HeightOf(index);
                if (list.KnowsHeights)
                {
                    // Rows of a fractional height (a 20.4px diff line) are placed edge to edge on whole pixels:
                    // the backend cuts an arranged size down to whole pixels (gap 3), which would leave a
                    // line of the background between two filled rows. No edge moves by more than half a pixel.
                    top = Math.Round(top, MidpointRounding.AwayFromZero);
                    bottom = Math.Round(bottom, MidpointRounding.AwayFromZero);
                }

                double left = 0;
                if (list.MostRowWidth > 0 && rowWidth > list.MostRowWidth)
                {
                    // On a whole pixel, as the backend cuts one down (gap 3).
                    left = Math.Floor((rowWidth - list.MostRowWidth) / 2);
                    rowWidth = list.MostRowWidth;
                }

                if (list._unmeasured.Remove(view))
                {
                    ((IView)view).Measure(rowWidth, list._layout.HeightOf(index));
                }

                ((IView)view).Arrange(new Rect(left, top, rowWidth, bottom - top));
            }
        }
    }
}
