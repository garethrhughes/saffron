using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// A reply's table (feature 0041, AC-10): its cells wrap in columns that share the width, with a thin line under each row and nothing round
/// it. A view for each cell of a long table would hold the window up for half a second, so it is measured with labels of its own, and only the
/// rows near what is shown have views (<see cref="ShowPart"/>).
/// </summary>
internal sealed class ReplyTable : Layout, ICellMeasure
{
    private static readonly TextSpan[] EveryStyle = [new("Ag"), new("Ag", SpanStyle.Strong), new("Ag", SpanStyle.Emphasis), new("Ag", SpanStyle.Code)];

    // Labels that only measure, a whole column or a cell at a time.
    private readonly SelectableLabel _headerMeasure = CellLabel(isHeader: true);
    private readonly SelectableLabel _bodyMeasure = CellLabel(isHeader: false);
    private readonly Dictionary<int, RowViews> _shown = [];

    // Views let go, for the next rows: the header's are of their own style.
    private readonly Stack<RowViews> _freeHeaders = [];
    private readonly Stack<RowViews> _freeRows = [];

    private TextTable? _table;
    private ReplyTableLayout? _layout;

    public ReplyTable()
    {
        foreach (SelectableLabel measure in Measuring)
        {
            AutomationProperties.SetIsInAccessibleTree(measure, false);
            measure.Opacity = 0;
            measure.InputTransparent = true;
            Add(measure);
        }
    }

    private SelectableLabel[] Measuring => [_headerMeasure, _bodyMeasure];

    /// <summary>The rows that have views, for the tests that a long table has few.</summary>
    internal IReadOnlyCollection<int> ShownRows => _shown.Keys;

    /// <summary>The cells of a row that has views.</summary>
    internal IReadOnlyList<SelectableLabel> CellsOf(int row) => _shown[row].Cells;

    /// <summary>Shows <paramref name="table"/>, or nothing. No row has a view until <see cref="ShowPart"/> asks for it.</summary>
    /// <param name="layout">What was worked out for this table before, or null.</param>
    public void Show(TextTable? table, ReplyTableLayout? layout)
    {
        foreach (int row in _shown.Keys.ToArray())
        {
            LetGo(row);
        }

        _table = table;
        _layout = layout;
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
            measure.FormattedText = null;
            measure.Text = string.Empty;
        }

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
        foreach (int row in _shown.Keys.Where(row => row < first || row > last).ToArray())
        {
            LetGo(row);
        }

        bool added = false;
        for (int row = first; row <= last; row++)
        {
            if (!_shown.ContainsKey(row))
            {
                _shown.Add(row, Take(table, row));
                added = true;
            }
        }

        if (added)
        {
            ((IView)this).InvalidateMeasure();
        }
    }

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    private static SelectableLabel CellLabel(bool isHeader)
    {
        SelectableLabel label = new() { StyleClass = [ControlClasses.NoStop, ControlClasses.NoHyphens], LineBreakMode = LineBreakMode.CharacterWrap };
        label.SetDynamicResource(StyleProperty, isHeader ? TextStyles.ThreadHeading : TextStyles.ThreadText);
        label.SetDynamicResource(Label.TextColorProperty, isHeader ? "Color.TitleInk" : "Color.TextPrimary");
        return label;
    }

    double ICellMeasure.Line() => Math.Max(Measure(_headerMeasure, EveryStyle).Height, Measure(_bodyMeasure, EveryStyle).Height);

    Size ICellMeasure.Column(int column)
    {
        List<TextSpan> spans = [];
        for (int row = 1; row <= _table!.Rows.Count; row++)
        {
            // A new line goes with the text after it: every span costs time of its own.
            IReadOnlyList<TextSpan> cell = CellAt(row, column);
            string line = row == 1 ? string.Empty : "\n";
            spans.AddRange(cell.Count == 0 ? [new TextSpan(line)] : [cell[0] with { Text = line + cell[0].Text }, .. cell.Skip(1)]);
        }

        Size header = Measure(_headerMeasure, CellAt(0, column));
        Size body = spans.Count > 0 ? Measure(_bodyMeasure, spans) : Size.Zero;
        return new Size(Math.Max(header.Width, body.Width), header.Height + body.Height);
    }

    double ICellMeasure.Cell(int row, int column, double width) => Measure(row == 0 ? _headerMeasure : _bodyMeasure, CellAt(row, column), width).Height;

    private static Size Measure(SelectableLabel label, IReadOnlyList<TextSpan> spans, double width = double.PositiveInfinity)
    {
        ReplyText.Show(label, spans);
        return ((IView)label).Measure(width, double.PositiveInfinity);
    }

    private IReadOnlyList<TextSpan> CellAt(int row, int column) => (row == 0 ? _table!.Header : _table!.Rows[row - 1])[column].Spans;

    private RowViews Take(TextTable table, int row)
    {
        bool isHeader = row == 0;
        int columns = table.Columns.Count;
        RowViews views = (isHeader ? _freeHeaders : _freeRows).TryPop(out RowViews? free) ? free : new RowViews();
        if (views.Line.Parent is null)
        {
            Add(views.Line);
        }

        views.Line.IsVisible = true;
        while (views.Cells.Count < columns)
        {
            SelectableLabel cell = CellLabel(isHeader);
            views.Cells.Add(cell);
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
            ReplyText.Show(cell, CellAt(row, column));

            // AC-14: a cell is read with its column's name.
            SemanticProperties.SetDescription(cell, isHeader ? null : ReplyText.Plain(table.Header[column].Spans));
        }

        return views;
    }

    private void LetGo(int row)
    {
        _shown.Remove(row, out RowViews? views);
        views!.Line.IsVisible = false;
        foreach (SelectableLabel cell in views.Cells)
        {
            cell.IsVisible = false;
        }

        (row == 0 ? _freeHeaders : _freeRows).Push(views);
    }

    private sealed class RowViews
    {
        public RowViews()
        {
            Line.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
            AutomationProperties.SetIsInAccessibleTree(Line, false);
        }

        public List<SelectableLabel> Cells { get; } = [];

        public BoxView Line { get; } = new() { InputTransparent = true };
    }

    private sealed class Manager(ReplyTable view) : ILayoutManager
    {
        public Size Measure(double widthConstraint, double heightConstraint) =>
            view._layout is { } layout ? new Size(layout.Width, layout.Height) : Size.Zero;

        public Size ArrangeChildren(Rect bounds)
        {
            // The labels that measure are kept out of sight, above the table.
            foreach (SelectableLabel measure in view.Measuring)
            {
                ((IView)measure).Arrange(new Rect(0, -1, 1, 1));
            }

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
                    x += layout.Widths[column];
                }

                ((IView)views.Line).Measure(layout.Width, Metrics.ReplyTable.Line);
                ((IView)views.Line).Arrange(new Rect(bounds.X, top + layout.HeightOf(row) - Metrics.ReplyTable.Line, layout.Width, Metrics.ReplyTable.Line));
            }

            return bounds.Size;
        }
    }
}
