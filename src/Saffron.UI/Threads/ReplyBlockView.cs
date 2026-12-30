using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// One block of an agent's reply (feature 0041, AC-9): what its quotes and list items put before it, then the block. While it streams it is
/// plain text, all of it; closed, it is drawn once from its parsed block. The looks are ReplyMarkdown's (DQ-360 to DQ-367).
/// </summary>
/// <remarks>
/// AC-9a: a reply can't pass for Saffron's own words. Nothing here has a border, a card's fill or radius, an icon, or the warn, danger or ok
/// colours; a quote has a bar at its left only, a table lines only, and a rule is short and has no words on it.
/// </remarks>
internal sealed class ReplyBlockView : Layout, IPartlyShown, IDrawsSelection
{
    private const string Done = "Done";
    private const string NotDone = "Not done";

    private readonly TextBlockKind _kind;
    // An address or a path can be longer than the thread is wide: it wraps inside itself, and gains no hyphen.
    private readonly SelectableLabel _text;
    private readonly SelectableLabel? _marker;
    private readonly Label? _info;
    private readonly BoxView? _ground;
    private readonly BoxView? _rule;
    private readonly ReplyTableFrame? _table;
    private CopiedMark? _copied;
    private LinkStops? _links;
    private readonly List<BoxView> _bars = [];
    private IReadOnlyList<TextContainer> _within = [];
    private AgentBlockRow? _row;

    /// <param name="headingStyle">
    /// The text style of a heading, for good: GTK takes a font given to a label in use only after the row was measured, at its new line height and its old size.
    /// </param>
    public ReplyBlockView(TextBlockKind kind, string headingStyle = TextStyles.ThreadHeading)
    {
        _kind = kind;
        _text = new SelectableLabel { LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens] };
        switch (kind)
        {
            case TextBlockKind.Code:
                _ground = new BoxView { InputTransparent = true };
                _ground.SetDynamicResource(BoxView.ColorProperty, "Color.TermBg");
                AutomationProperties.SetIsInAccessibleTree(_ground, false);
                _info = Styled(new Label(), TextStyles.Mono11, "Color.TextSecondary");
                Add(_ground);
                Add(_info);
                break;
            case TextBlockKind.ListItem:
                _marker = Styled(new SelectableLabel { StyleClass = [ControlClasses.NoStop] }, TextStyles.ThreadText, "Color.TextPrimary");
                Add(_marker);
                break;
            case TextBlockKind.Rule:
                _rule = new BoxView { InputTransparent = true };
                _rule.SetDynamicResource(BoxView.ColorProperty, "Color.ReplyLine");
                AutomationProperties.SetIsInAccessibleTree(_rule, false);
                Add(_rule);
                break;
            case TextBlockKind.Table:
                _table = new ReplyTableFrame();
                Add(_table);
                break;
            default:
                break;
        }

        // A table whose cells can't be had is its source, as code is.
        _ = Styled(_text, kind is TextBlockKind.Code or TextBlockKind.Table ? TextStyles.Code : kind == TextBlockKind.Heading ? headingStyle : TextStyles.ThreadText, kind == TextBlockKind.Heading ? "Color.TitleInk" : "Color.TextPrimary");
        Add(_text);
    }

    internal ReplyTable? Table => _table?.Table;

    /// <summary>A long table gives views only to the rows near what is shown.</summary>
    public void ShowPart(double top, double bottom)
    {
        if (_table is not null)
        {
            _table.ShowPart(top - Above, bottom - Above);
            DrawSelection();
        }
    }

    public IEnumerable<PartLabel> Texts => _table is { IsVisible: true } table ? table.Table.Texts : _text.IsVisible ? [PartLabel.Of(0, _text)] : [];

    public IEnumerable<ISelectionBox> Boxes => _table is { IsVisible: true } table ? [table] : [];

    // An item's mark is in the selection when that comes from above, as it is in what is copied.
    private void DrawSelection()
    {
        RowSelection? selection = _row?.Selected;
        this.Draw(selection);
        _marker?.SelectedPart = selection is { ComesFromAbove: true } && _marker is { IsVisible: true, Text.Length: > 0 } ? new Contracts.Windowing.TextPart(0, _marker.Text.Length) : null;
    }

    /// <summary>The space over the block, when a list ends before it.</summary>
    private double Above => _row is { EndsList: true } ? Metrics.Transcript.RowGap - Metrics.Transcript.ListItemGap : 0;

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_row is not null)
        {
            _row.PropertyChanged -= OnRowChanged;
        }

        _row = BindingContext as AgentBlockRow;
        if (_row is null)
        {
            // Let go: the text, a table's layout and what a screen reader is told belong to the row.
            _table?.Show(null);
            foreach (Label label in new[] { _text, _marker, _info }.OfType<Label>())
            {
                ReplyText.Clear(label);
                (label as SelectableLabel)?.SelectedPart = null;
            }

            _links?.Show([], null);
            ShowCopied();
            return;
        }

        _row.PropertyChanged += OnRowChanged;
        ShowCopied();
        if (_row.Block is { } block)
        {
            ShowClosed(block);
        }
        else
        {
            ShowOpen();
        }

        DrawSelection();
    }

    private static T Styled<T>(T label, string style, string colourRole)
        where T : Label
    {
        label.SetDynamicResource(StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, colourRole);
        return label;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(AgentBlockRow.TailText) when _row is { IsClosed: false }:
                // The one thing a streamed batch does to the view: set the tail label's text.
                _text.Text = _row.TailText;
                DrawSelection();
                break;
            case nameof(AgentBlockRow.Block) when _row?.Block is { } block:
                ShowClosed(block);
                DrawSelection();
                break;
            case nameof(AgentBlockRow.IsCopied):
                ShowCopied();
                break;
            case nameof(TranscriptRow.Selected):
                DrawSelection();
                break;
            case nameof(AgentBlockRow.JoinsNext):
                // The bars go on through the space under the row; its height is the same.
                ((IView)this).InvalidateArrange();
                break;
            case nameof(AgentBlockRow.EndsList) or nameof(AgentBlockRow.JoinsPrevious):
                ((IView)this).InvalidateMeasure();
                break;
            default:
                break;
        }
    }

    /// <summary>"Copied" stands beside the table, or over one with no room beside it (DQ-367, DQ-518): it is made for the first table that is copied, and takes no room.</summary>
    private void ShowCopied()
    {
        if (_row is { IsCopied: true } && _copied is null)
        {
            _copied = new CopiedMark();
            Add(_copied);
        }

        if (_copied is not null)
        {
            _copied.IsVisible = _row is { IsCopied: true };

            // The row is as high as it was, so nothing else has it placed. InvalidateArrange tells the platform nothing.
            ((IView)this).InvalidateMeasure();
        }
    }

    private void ShowOpen()
    {
        _links?.Show([], null);
        if (_kind == TextBlockKind.Heading)
        {
            // Its level is known only as it closes: until then, a heading of no level.
            SemanticProperties.SetHeadingLevel(_text, SemanticHeadingLevel.None);
        }

        PutWithin([]);
        _marker?.Text = string.Empty;
        _marker?.IsVisible = false;
        _info?.IsVisible = false;
        _rule?.IsVisible = false;
        _table?.IsVisible = false;
        _table?.Show(null);
        _text.IsVisible = true;
        _text.FormattedText = null;
        _text.Text = _row!.TailText;
    }

    /// <summary>The block's words, and its links where they can be pressed.</summary>
    private void ShowText(IReadOnlyList<TextSpan> spans, double codeSize = Metrics.Transcript.InlineCodeSize)
    {
        Action<TextLink, string>? open = _row!.OpenLink;
        ReplyText.Show(_text, spans, open is not null, codeSize);
        if (open is not null && ReplyText.LinksIn(spans) is { Count: > 0 } links)
        {
            if (_links is null)
            {
                _links = new LinkStops(_text);
                Add(_links);
            }

            _links.Show(links, open);
        }
    }

    /// <summary>Replaces the plain text with the parsed block, once.</summary>
    private void ShowClosed(TextBlock block)
    {
        _links?.Show([], null);
        PutWithin(block.Within);
        if (_marker is not null)
        {
            // A task's box takes the place of its bullet; a number stays, with the box before the words. A mark in the text: nothing to press.
            _marker.Text = block.IsDone is { } done && !ReplyTexts.IsCounted(block) ? ReplyText.Box(done) : block.Marker ?? string.Empty;
            _marker.IsVisible = true;
            SemanticProperties.SetDescription(_marker, block.IsDone is { } isDone ? isDone ? Done : NotDone : null);
            ShowText(ReplyTexts.Words(block));
            return;
        }

        switch (_kind)
        {
            case TextBlockKind.Heading:
                SemanticProperties.SetHeadingLevel(_text, (SemanticHeadingLevel)block.Level);
                ShowText(block.Spans, Metrics.Reply.CodeSizeInHeading(block.Level));
                break;
            case TextBlockKind.Code:
                _info!.Text = block.Marker ?? string.Empty;
                _info.IsVisible = _info.Text.Length > 0;
                ShowText(block.Spans);
                break;
            case TextBlockKind.Rule:
                _rule!.IsVisible = true;
                _text.IsVisible = false;
                break;
            case TextBlockKind.Table when block.Table is not null:
                _text.IsVisible = false;
                _table!.IsVisible = true;
                _table.Show(_row);
                break;
            case TextBlockKind.Table:
                _table!.IsVisible = false;
                _table.Show(null);
                _text.IsVisible = true;
                ShowText(block.Spans);
                break;
            default:
                ShowText(block.Spans);
                break;
        }
    }

    private void PutWithin(IReadOnlyList<TextContainer> within)
    {
        _within = within;
        int quotes = within.Count(container => container == TextContainer.Quote);
        while (_bars.Count < quotes)
        {
            BoxView bar = new() { InputTransparent = true };
            bar.SetDynamicResource(BoxView.ColorProperty, "Color.ReplyLine");
            AutomationProperties.SetIsInAccessibleTree(bar, false);
            _bars.Add(bar);
            Add(bar);
        }

        for (int index = 0; index < _bars.Count; index++)
        {
            _bars[index].IsVisible = index < quotes;
        }
    }

    private sealed class Manager(ReplyBlockView view) : ILayoutManager
    {
        // How wide the marker is when it needs more than the indent ("100."); 0 for any block but a list item.
        private double _markerWidth;

        private Thickness Box => view._kind == TextBlockKind.Code ? Metrics.Reply.CodePadding : Thickness.Zero;

        private double Gap => TranscriptRowTemplate.GapUnder(view._kind);

        private double InfoHeight => view._info is { IsVisible: true } info ? info.DesiredSize.Height + Metrics.Reply.InfoGap : 0;

        /// <summary>Where the block starts: the row's edge, and what each thing it sits in takes. A list item's last step is its marker's.</summary>
        private double Left
        {
            get
            {
                double left = Metrics.Transcript.PaddingHorizontal;
                for (int index = 0; index < view._within.Count; index++)
                {
                    left += view._within[index] == TextContainer.Quote ? Metrics.Reply.QuoteStep : Metrics.Transcript.ListIndent;
                }

                // An item that says no item of its own still has room for its marker.
                bool hasStep = view._within is [.., TextContainer.ListItem];
                return view._marker is not { IsVisible: true } ? left : left + (hasStep ? 0 : Metrics.Transcript.ListIndent) + Math.Max(0, _markerWidth - Metrics.Transcript.ListIndent);
            }
        }

        public Size Measure(double widthConstraint, double heightConstraint)
        {
            double markerHeight = 0;
            _markerWidth = 0;
            if (view._marker is { IsVisible: true } marker)
            {
                Size size = ((IView)marker).Measure(double.PositiveInfinity, double.PositiveInfinity);
                _markerWidth = marker.Text.Length > 0 ? Math.Ceiling(size.Width) + Metrics.Reply.MarkerGap : 0;
                markerHeight = marker.Text.Length > 0 ? size.Height : 0;
            }

            double left = Left;
            double room = Math.Max(1, widthConstraint - left - Metrics.Transcript.PaddingHorizontal - Box.HorizontalThickness);
            double height = view._rule is { IsVisible: true } ? Metrics.Reply.RuleHeight : 0;
            foreach (View? part in new View?[] { view._text, view._table, view._info })
            {
                if (part is { IsVisible: true })
                {
                    double own = ((IView)part).Measure(room, double.PositiveInfinity).Height;
                    height = ReferenceEquals(part, view._info) ? height + own + Metrics.Reply.InfoGap : Math.Max(height, own);
                }
            }

            foreach (BoxView bar in view._bars.Where(bar => bar.IsVisible))
            {
                _ = ((IView)bar).Measure(Metrics.Reply.QuoteBar, double.PositiveInfinity);
            }

            return new Size(widthConstraint, Math.Max(height, markerHeight) + Box.VerticalThickness + Gap + view.Above);
        }

        public Size ArrangeChildren(Rect row)
        {
            Rect bounds = new(row.X, row.Y + view.Above, row.Width, Math.Max(0, row.Height - view.Above));
            double left = bounds.X + Left;
            double height = Math.Max(0, bounds.Height - Gap);
            double right = bounds.Right - Metrics.Transcript.PaddingHorizontal;
            Rect whole = new(left, bounds.Y, Math.Max(1, right - left), height);
            Rect inner = new(whole.X + Box.Left, whole.Y + Box.Top, Math.Max(1, whole.Width - Box.HorizontalThickness), Math.Max(0, height - Box.VerticalThickness));
            if (view._ground is { } ground)
            {
                _ = ((IView)ground).Measure(whole.Width, whole.Height);
                ((IView)ground).Arrange(whole);
            }

            if (view._info is { IsVisible: true } info)
            {
                ((IView)info).Arrange(new Rect(inner.X, inner.Y, inner.Width, info.DesiredSize.Height));
            }

            if (view._text.IsVisible)
            {
                Rect words = new(inner.X, inner.Y + InfoHeight, inner.Width, inner.Height - InfoHeight);
                ((IView)view._text).Arrange(words);
                if (view._links is { IsVisible: true } links)
                {
                    _ = ((IView)links).Measure(words.Width, words.Height);
                    ((IView)links).Arrange(words);
                }
            }

            if (view._table is { IsVisible: true } table)
            {
                ((IView)table).Arrange(inner);
                if (view._copied is { IsVisible: true } copied)
                {
                    Size size = ((IView)copied).Measure(inner.Width, double.PositiveInfinity);
                    double beside = inner.X + (view._row?.TableLayout?.Width ?? inner.Width) + Metrics.ReplyTable.CopiedGap;

                    // Outside the table where the table leaves it room (DQ-518), else at the right end of the row.
                    double x = beside + size.Width <= inner.Right ? beside : inner.Right - Metrics.ReplyTable.CopiedRight - size.Width;
                    ((IView)copied).Arrange(new Rect(x, inner.Y + Metrics.ReplyTable.CopiedTop, size.Width, size.Height));
                }
            }

            if (view._rule is { IsVisible: true } rule)
            {
                Rect line = new(left, bounds.Y + Math.Floor((height - Metrics.Reply.RuleLine) / 2), Math.Min(Metrics.Reply.RuleWidth, whole.Width), Metrics.Reply.RuleLine);
                _ = ((IView)rule).Measure(line.Width, line.Height);
                ((IView)rule).Arrange(line);
            }

            if (view._marker is { IsVisible: true } marker)
            {
                double width = Math.Max(Metrics.Transcript.ListIndent, _markerWidth);
                ((IView)marker).Arrange(new Rect(left - width, bounds.Y, width, marker.DesiredSize.Height));
            }

            ArrangeBars(bounds, height);
            return row.Size;
        }

        /// <summary>A quote's bar goes on through the space under the row when the next row is in the same quote, and over it when the one before is, so that they are one.</summary>
        private void ArrangeBars(Rect bounds, double height)
        {
            double x = bounds.X + Metrics.Transcript.PaddingHorizontal;
            int bar = 0;
            for (int index = 0; index < view._within.Count; index++)
            {
                if (view._within[index] == TextContainer.ListItem)
                {
                    x += Metrics.Transcript.ListIndent;
                    continue;
                }

                bool joins = index < (view._row?.JoinsNext ?? 0);
                double over = index < (view._row?.JoinsPrevious ?? 0) ? view.Above : 0;
                ((IView)view._bars[bar]).Arrange(new Rect(x, bounds.Y - over, Metrics.Reply.QuoteBar, over + (joins ? bounds.Height : height)));
                bar++;
                x += Metrics.Reply.QuoteStep;
            }
        }
    }
}
