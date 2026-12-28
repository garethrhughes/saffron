using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// A reply's table with what is round it: it scrolls sideways in itself when it is wider than the thread, and is one keyboard stop, named with
/// its columns and rows. Left and Right scroll a wide one, and Ctrl+C copies its source, so that a keyboard user can take its text out too.
/// </summary>
internal sealed class ReplyTableFrame : Border, IHoldsStops, ISelectionBox
{
    private const int LongestName = 200;

    private readonly ReplyTable _table;
    private readonly Scroller _scroller;
    private AgentBlockRow? _row;

    bool IHoldsStops.HoldsStops => _table.HasLinks;

    /// <param name="inThread">Its cells are part of the thread's selection.</param>
    public ReplyTableFrame(bool inThread = false)
    {
        _table = new ReplyTable(inThread);
        _scroller = new Scroller(this) { Orientation = ScrollOrientation.Horizontal, StyleClass = [ControlClasses.NoStop], Content = _table };
        StrokeThickness = 0;
        Content = _scroller;
        AutomationProperties.SetIsInAccessibleTree(this, true);
        KeyboardStop.SetIsRead(this, true);
        KeyboardStop.SetKeys(this, HandleKey);
    }

    internal ReplyTable Table => _table;

    View ISelectionBox.Pane => _scroller;

    bool ISelectionBox.Scrolls => _row?.TableLayout is { IsWide: true };

    IEnumerable<PartLabel> ISelectionBox.Texts => _table.Texts;

    (int First, int Last) ISelectionBox.Parts => (0, int.MaxValue - 1);

    bool ISelectionBox.ScrollBy(double x, double y) => ScrollBy(x);

    private bool ScrollBy(double step)
    {
        double to = _row?.TableLayout is { } layout ? Math.Clamp(_scroller.ScrollX + step, 0, Math.Max(0, layout.Width - layout.Room)) : 0;
        if (to == _scroller.ScrollX)
        {
            return false;
        }

        _ = _scroller.ScrollToAsync(to, 0, false);
        return true;
    }

    public void Show(AgentBlockRow? row)
    {
        _row = row?.Block?.Table is null ? null : row;
        _table.Show(_row?.Block!.Table, _row?.TableLayout, _row?.OpenLink);
        _scroller.HoldsStops = _table.HasLinks;
        SemanticProperties.SetDescription(this, _row is null ? string.Empty : NameOf(_row.Block!.Table!));
        if (_scroller.ScrollX > 0)
        {
            _ = _scroller.ScrollToAsync(0, 0, false);
        }
    }

    public void ShowPart(double top, double bottom) => _table.ShowPart(top, bottom);

    /// <summary>"Table, 2 columns, 3 rows: State, What it means".</summary>
    internal static string NameOf(TextTable table)
    {
        string names = string.Join(", ", table.Header.Select(cell => ReplyText.Plain(cell.Spans)).Where(name => name.Length > 0));
        string name = $"Table, {Count(table.Columns.Count, "column")}, {Count(table.Rows.Count, "row")}{(names.Length > 0 ? ": " + names : string.Empty)}";
        return Cut(name);

        static string Count(int count, string what) => string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{count} {what}{(count == 1 ? string.Empty : "s")}");
    }

    /// <summary>What a screen reader is told once for a table and once for every cell is never longer than this.</summary>
    internal static string Cut(string name) => name.Length <= LongestName ? name : string.Concat(name.AsSpan(0, LongestName - 1), "…");

    private bool HandleKey(KeyChord chord)
    {
        if (chord == KeyboardStop.Copy && _row is { CopyTable: { } copy, Block: { } block })
        {
            copy(_row, string.Concat(block.Spans.Select(span => span.Text)));
            return true;
        }

        if (chord.Modifiers != KeyModifiers.None || chord.Key is not (KeyboardStop.Left or KeyboardStop.Right) || _row?.TableLayout is not { IsWide: true })
        {
            return false;
        }

        _ = ScrollBy(chord.Key == KeyboardStop.Left ? -Metrics.ReplyTable.SidewaysStep : Metrics.ReplyTable.SidewaysStep);
        return true;
    }

    /// <summary>The backend measures a scroll view without what it holds: this one is as high as its table, and leaves its bar room under a wide one.</summary>
    private sealed class Scroller(ReplyTableFrame frame) : ScrollView, IHoldsStops
    {
        private static readonly BindableProperty HoldsStopsProperty = BindableProperty.Create(nameof(HoldsStops), typeof(bool), typeof(Scroller), false);

        /// <summary>Whether the table has links to stop at.</summary>
        public bool HoldsStops
        {
            get => (bool)GetValue(HoldsStopsProperty);
            set => SetValue(HoldsStopsProperty, value);
        }

        protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
        {
            if (frame._row is not { } row || double.IsInfinity(widthConstraint))
            {
                return base.MeasureOverride(widthConstraint, heightConstraint);
            }

            row.TableLayout = frame._table.Fit(widthConstraint);
            _ = base.MeasureOverride(widthConstraint, heightConstraint);
            return new Size(widthConstraint, row.TableLayout is { } layout ? layout.Height + (layout.IsWide ? Metrics.ReplyTable.BarRoom : 0) : 0);
        }
    }
}
