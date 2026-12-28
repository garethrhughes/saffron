using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// A reply's table (feature 0041, AC-10): its cells wrap in columns that share the width, with a thin line under each row and nothing round
/// it. A view for each cell of a long table would hold the window up for half a second, so it is measured a column at a time with labels of its own, and only the
/// rows near what is shown have views (<see cref="ShowPart"/>).
/// </summary>
internal sealed class ReplyTable : Layout, ICellMeasure
{
    private static readonly TextSpan[] EveryStyle = [new("Ag"), new("Ag", SpanStyle.Strong), new("Ag", SpanStyle.Emphasis), new("Ag", SpanStyle.Code)];

    // Labels that only measure: one for a cell of the header, and one for each column's other cells. Those keep their text while the table is
    // laid out, as giving a label a long column costs more than measuring it.
    private readonly SelectableLabel _headerMeasure = CellLabel(isHeader: true);
    private readonly List<SelectableLabel> _columnMeasures = [];
    private readonly Dictionary<int, RowViews> _shown = [];

    // Views let go, for the next rows: the header's are of their own style.
    private readonly Stack<RowViews> _freeHeaders = [];
    private readonly Stack<RowViews> _freeRows = [];

    // The columns whose measuring label has their text now.
    private readonly HashSet<int> _columnsShown = [];

    private TextTable? _table;
    private ReplyTableLayout? _layout;
    private Action<TextLink, string>? _open;

    // The rows with a link that can be pressed, from the first to the last.
    private int[] _linkRows = [];

    private readonly bool _inThread;

    /// <param name="inThread">Its cells are part of the thread's selection.</param>
    public ReplyTable(bool inThread = false)
    {
        _inThread = inThread;
        AddMeasure(_headerMeasure);
    }

    /// <summary>The cells that have views, in the order they are read.</summary>
    public IEnumerable<PartLabel> Texts => _table is not { } table ? [] : _shown.OrderBy(row => row.Key)
        .SelectMany(row => row.Value.Cells.Take(table.Columns.Count).Select((cell, column) => PartLabel.Of(ReplyTexts.CellId(row.Key, column, table.Columns.Count), cell)));

    private IEnumerable<SelectableLabel> Measuring => _columnMeasures.Prepend(_headerMeasure);

    /// <summary>Whether a link in it can be pressed now.</summary>
    public bool HasLinks => _linkRows.Length > 0;

    /// <summary>The rows that have views, for the tests that a long table has few.</summary>
    internal IReadOnlyCollection<int> ShownRows => _shown.Keys;

    /// <summary>The cells of a row that has views.</summary>
    internal IReadOnlyList<SelectableLabel> CellsOf(int row) => _shown[row].Cells;

    /// <summary>Shows <paramref name="table"/>, or nothing. No row has a view until <see cref="ShowPart"/> asks for it.</summary>
    /// <param name="layout">What was worked out for this table before, or null.</param>
    /// <param name="open">What a press on a link does; null where links are text with their address.</param>
    public void Show(TextTable? table, ReplyTableLayout? layout, Action<TextLink, string>? open)
    {
        foreach (int row in _shown.Keys.ToArray())
        {
            LetGo(row);
        }

        _table = table;
        _layout = layout;
        _open = open;
        _linkRows = table is null || open is null ? [] : [.. Enumerable.Range(0, table.Rows.Count + 1).Where(row => (row == 0 ? table.Header : table.Rows[row - 1]).Any(cell => cell.Spans.Any(span => span.Link is not null)))];
    }

    /// <summary>Lays the table out in <paramref name="room"/> and returns what was worked out, to be given back with the table the next time.</summary>
    public ReplyTableLayout? Fit(double room)
    {
        if (_table is not { Columns.Count: > 0 } table)
        {
            return null;
        }

        _layout ??= new ReplyTableLayout(table.Columns.Count, table.Rows.Count + 1, this);
        _layout.Fit(room, this);
        foreach (SelectableLabel measure in Measuring)
        {
            ReplyText.Clear(measure);
        }

        _columnsShown.Clear();

        return _layout;
    }

    /// <summary>Gives views to the rows between <paramref name="top"/> and <paramref name="bottom"/>, in the table's own space, and takes them from the others.</summary>
    public void ShowPart(double top, double bottom)
    {
        if (_layout is not { } layout || _table is not { } table)
        {
            return;
        }

        (int first, int last) = layout.RowsBetween(top, bottom);

        // Tab must find the next link and the one before, wherever they are in the table: their rows have views too, and so has the row the keyboard is in.
        int[] wanted = [.. Enumerable.Range(first, Math.Max(0, last - first + 1)).Concat(_linkRows.Where(row => row < first).TakeLast(1)).Concat(_linkRows.Where(row => row > last).Take(1))];
        foreach (int row in _shown.Keys.Except(wanted).Where(row => !_shown[row].HasFocus).ToArray())
        {
            LetGo(row);
        }

        bool added = false;
        foreach (int row in wanted)
        {
            if (!_shown.ContainsKey(row))
            {
                _shown.Add(row, Take(table, row));
                PutInOrder(row);
                added = true;
            }
        }

        if (added)
        {
            ((IView)this).InvalidateMeasure();
        }
    }

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    private static SelectableLabel CellLabel(bool isHeader, bool inThread = false)
    {
        SelectableLabel label = new() { IsPartOfSelection = inThread, StyleClass = [ControlClasses.NoStop, ControlClasses.NoHyphens], LineBreakMode = LineBreakMode.CharacterWrap };
        label.SetDynamicResource(StyleProperty, isHeader ? TextStyles.ThreadHeading : TextStyles.ThreadText);
        label.SetDynamicResource(Label.TextColorProperty, isHeader ? "Color.TitleInk" : "Color.TextPrimary");
        return label;
    }

    double ICellMeasure.Line() => Math.Max(Measure(_headerMeasure, EveryStyle).Height, Measure(ColumnMeasure(0), EveryStyle).Height);

    double ICellMeasure.WidthOf(int column)
    {
        double header = Measure(_headerMeasure, CellAt(0, column)).Width;
        if (_table!.Rows.Count == 0)
        {
            return header;
        }

        ShowColumn(column);
        return Math.Max(header, MeasureNow(ColumnMeasure(column), double.PositiveInfinity).Width);
    }

    IReadOnlyList<double> ICellMeasure.Heights(int column, double width)
    {
        double header = Measure(_headerMeasure, CellAt(0, column), width).Height;
        int rows = _table!.Rows.Count;
        if (rows == 0)
        {
            return [header];
        }

        SelectableLabel label = ColumnMeasure(column);
        ShowColumn(column);
        LineHeightsRequest request = new(width);
        label.Handler?.Invoke(LineHeightsRequest.Command, request);

        // Where the platform can't say, or the text has a break of its own, cell by cell.
        return request.Heights is { } heights && heights.Count == rows
            ? [header, .. heights]
            : [header, .. Enumerable.Range(1, rows).Select(row => Measure(label, CellAt(row, column), width).Height)];
    }

    private void ShowColumn(int column)
    {
        SelectableLabel label = ColumnMeasure(column);
        if (_columnsShown.Add(column))
        {
            List<TextSpan> spans = [];
            for (int row = 1; row <= _table!.Rows.Count; row++)
            {
                // A new line goes with the text after it: every span costs time of its own.
                IReadOnlyList<TextSpan> cell = CellAt(row, column);
                string line = row == 1 ? string.Empty : "\n";
                spans.AddRange(cell.Count == 0 ? [new TextSpan(line)] : [cell[0] with { Text = line + cell[0].Text }, .. cell.Skip(1)]);
            }

            ReplyText.Show(label, spans, _open is not null);
        }
    }

    private SelectableLabel ColumnMeasure(int column)
    {
        while (_columnMeasures.Count <= column)
        {
            SelectableLabel label = CellLabel(isHeader: false);
            _columnMeasures.Add(label);
            AddMeasure(label);
        }

        return _columnMeasures[column];
    }

    private void AddMeasure(SelectableLabel measure)
    {
        // Not shown, it is in no screen reader's way, takes no press and is never drawn.
        measure.IsVisible = false;
        Add(measure);
    }

    private Size Measure(SelectableLabel label, IReadOnlyList<TextSpan> spans, double width = double.PositiveInfinity)
    {
        ReplyText.Show(label, spans, _open is not null);
        return MeasureNow(label, width);
    }

    // By its handler: MAUI says that what isn't shown has no size.
    private static Size MeasureNow(SelectableLabel label, double width) =>
        label.Handler is IViewHandler handler ? handler.GetDesiredSize(width, double.PositiveInfinity) : Size.Zero;

    private IReadOnlyList<TextSpan> CellAt(int row, int column) => (row == 0 ? _table!.Header : _table!.Rows[row - 1])[column].Spans;

    private RowViews Take(TextTable table, int row)
    {
        bool isHeader = row == 0;
        int columns = table.Columns.Count;
        RowViews views = (isHeader ? _freeHeaders : _freeRows).TryPop(out RowViews? free) ? free : new RowViews(isHeader);
        if (views.Line.Parent is null)
        {
            Add(views.Line);
        }

        views.Line.IsVisible = true;
        while (views.Cells.Count < columns)
        {
            SelectableLabel cell = CellLabel(isHeader, _inThread);
            views.Cells.Add(cell);
            views.Links.Add(null);
            Add(cell);
        }

        for (int column = 0; column < views.Cells.Count; column++)
        {
            SelectableLabel cell = views.Cells[column];
            cell.IsVisible = column < columns;
            if (!cell.IsVisible)
            {
                continue;
            }

            cell.HorizontalTextAlignment = table.Columns[column] switch
            {
                ColumnAlignment.Center => TextAlignment.Center,
                ColumnAlignment.Right => TextAlignment.End,
                _ => TextAlignment.Start,
            };
            IReadOnlyList<TextSpan> spans = CellAt(row, column);
            ReplyText.Show(cell, spans, _open is not null);
            if (_open is not null && ReplyText.LinksIn(spans) is { Count: > 0 } links)
            {
                if (views.Links[column] is not { } stops)
                {
                    views.Links[column] = stops = new LinkStops(cell);
                    Add(stops);
                }

                stops.Show(links, _open);
            }

            // AC-14: a cell is read with its column's name.
            SemanticProperties.SetDescription(cell, isHeader ? null : ReplyTableFrame.Cut(ReplyText.Plain(table.Header[column].Spans)));
        }

        return views;
    }

    /// <summary>
    /// A view used again is still where its last row was among the others, and a screen reader takes them as they come: the row's cells go before those of the
    /// next row that has views, or to the end.
    /// </summary>
    private void PutInOrder(int row)
    {
        int next = _shown.Keys.Where(other => other > row).DefaultIfEmpty(-1).Min();
        SelectableLabel? before = next < 0 ? null : _shown[next].Cells[0];
        RowViews views = _shown[row];
        for (int column = 0; column < views.Cells.Count; column++)
        {
            // A cell's links are read after it.
            views.Cells[column].Handler?.Invoke(SiblingOrder.Command, new SiblingOrder(before));
            views.Links[column]?.Handler?.Invoke(SiblingOrder.Command, new SiblingOrder(before));
        }
    }

    private void LetGo(int row)
    {
        _shown.Remove(row, out RowViews? views);
        views!.Line.IsVisible = false;
        foreach (SelectableLabel cell in views.Cells)
        {
            cell.IsVisible = false;
            cell.SelectedPart = null;
            ReplyText.Clear(cell);
        }

        foreach (LinkStops? links in views.Links)
        {
            links?.Show([], null);
        }

        (row == 0 ? _freeHeaders : _freeRows).Push(views);
    }

    private sealed class RowViews
    {
        /// <param name="isHeader">The line under the header is stronger than those between the rows (DQ-366).</param>
        public RowViews(bool isHeader)
        {
            Line.SetDynamicResource(BoxView.ColorProperty, isHeader ? "Color.ReplyLine" : "Color.BorderColor");
            AutomationProperties.SetIsInAccessibleTree(Line, false);
        }

        public List<SelectableLabel> Cells { get; } = [];

        /// <summary>For each cell, the stops of its links, once it had one.</summary>
        public List<LinkStops?> Links { get; } = [];

        public bool HasFocus => Links.Any(links => links is { HasFocus: true });

        public BoxView Line { get; } = new() { InputTransparent = true };
    }

    private sealed class Manager(ReplyTable view) : ILayoutManager
    {
        public Size Measure(double widthConstraint, double heightConstraint) =>
            view._layout is { } layout ? new Size(layout.Width, layout.Height) : Size.Zero;

        public Size ArrangeChildren(Rect bounds)
        {
            if (view._layout is not { } layout)
            {
                return bounds.Size;
            }

            foreach ((int row, RowViews views) in view._shown)
            {
                double top = bounds.Y + layout.TopOf(row);
                double x = bounds.X;
                for (int column = 0; column < layout.Widths.Count; column++)
                {
                    Rect cell = new(
                        x + Metrics.ReplyTable.CellPaddingHorizontal,
                        top + Metrics.ReplyTable.CellPaddingVertical,
                        layout.Widths[column] - (2 * Metrics.ReplyTable.CellPaddingHorizontal),
                        layout.HeightOf(row) - (2 * Metrics.ReplyTable.CellPaddingVertical) - Metrics.ReplyTable.Line);
                    ((IView)views.Cells[column]).Measure(cell.Width, cell.Height);
                    ((IView)views.Cells[column]).Arrange(cell);
                    if (views.Links[column] is { IsVisible: true } links)
                    {
                        _ = ((IView)links).Measure(cell.Width, cell.Height);
                        ((IView)links).Arrange(cell);
                    }

                    x += layout.Widths[column];
                }

                ((IView)views.Line).Measure(layout.Width, Metrics.ReplyTable.Line);
                ((IView)views.Line).Arrange(new Rect(bounds.X, top + layout.HeightOf(row) - Metrics.ReplyTable.Line, layout.Width, Metrics.ReplyTable.Line));
            }

            return bounds.Size;
        }
    }
}
