using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// The transcript's row views, built in code and bound by hand: a row view is pooled and re-bound as the
/// list scrolls, and the tail block's label is the only thing a streamed token touches.
/// </summary>
public sealed partial class TranscriptRowTemplate : IVirtualRowTemplate
{
    public static TranscriptRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => row switch
    {
        AgentBlockRow block => block.Kind,
        _ => row.GetType(),
    };

    public View Create(object key) => key switch
    {
        TextBlockKind kind => new BlockRowView(kind),
        Type type when type == typeof(UserMessageRow) => new UserRowView(),
        Type type when type == typeof(RunErrorRow) => new ErrorRowView(),
        Type type when type == typeof(ToolCallRow) => new ToolRowView(),
        Type type when type == typeof(RetriedRow) => new RetriedRowView(),
        Type type when type == typeof(FailureCardRow) => new FailureCardView(),
        Type type when type == typeof(ApprovalCardRow) => new ApprovalCardView(),
        _ => new InterruptedRowView(),
    };

    private static SelectableLabel Text(string style, string colourRole)
    {
        SelectableLabel label = new();
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, colourRole);
        return label;
    }

    /// <summary>The user's message: a bubble at the right, at most 78% of the column (Main frame).</summary>
    private sealed class UserRowView : ContentView
    {
        private const double RestFraction = 1 - Metrics.Transcript.BubbleMaxWidthFraction;

        private readonly SelectableLabel _text = Text(TextStyles.Bubble, "Color.TitleInk");

        public UserRowView()
        {
            Border bubble = new()
            {
                StrokeThickness = Metrics.Transcript.BubbleBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.Transcript.BubbleRadius },
                Padding = Metrics.Transcript.BubblePadding,
                HorizontalOptions = LayoutOptions.End,
                Content = _text,
            };
            bubble.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            bubble.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceAlt");
            Grid grid = new()
            {
                Padding = Metrics.Transcript.RowPadding,
                ColumnDefinitions =
                [
                    new ColumnDefinition(new GridLength(RestFraction, GridUnitType.Star)),
                    new ColumnDefinition(new GridLength(Metrics.Transcript.BubbleMaxWidthFraction, GridUnitType.Star)),
                ],
            };
            grid.Add(bubble, 1, 0);
            Content = grid;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            _text.Text = (BindingContext as UserMessageRow)?.Text ?? string.Empty;
        }
    }

    /// <summary>
    /// One block of agent text. PLACEHOLDER for everything but a paragraph (design question DQ-22): a heading
    /// is the paragraph's size in the title ink and semibold; a list item hangs its marker in the frame's 22px
    /// indent; a code block is the frame's bordered mono box.
    /// </summary>
    private sealed class BlockRowView : ContentView
    {
        private readonly SelectableLabel _text;
        private readonly Label? _marker;
        private AgentBlockRow? _row;

        public BlockRowView(TextBlockKind kind)
        {
            switch (kind)
            {
                case TextBlockKind.Heading:
                    _text = Text(TextStyles.ThreadHeading, "Color.TitleInk");
                    Content = _text;
                    Padding = Metrics.Transcript.RowPadding;
                    break;
                case TextBlockKind.ListItem:
                    _text = Text(TextStyles.ThreadText, "Color.TextPrimary");
                    _marker = Text(TextStyles.ThreadText, "Color.TextPrimary");
                    Grid item = new() { ColumnDefinitions = [new ColumnDefinition(Metrics.Transcript.ListIndent), new ColumnDefinition(GridLength.Star)] };
                    item.Add(_marker, 0, 0);
                    item.Add(_text, 1, 0);
                    Content = item;
                    Padding = Metrics.Transcript.ListItemPadding;
                    break;
                case TextBlockKind.Code:
                    _text = Text(TextStyles.Code, "Color.TextPrimary");
                    Border box = new()
                    {
                        StrokeThickness = Metrics.Transcript.BubbleBorder,
                        StrokeShape = new RoundRectangle { CornerRadius = Metrics.Transcript.BubbleRadius },
                        Padding = Metrics.Transcript.BubblePadding,
                        Content = _text,
                    };
                    box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
                    box.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
                    Content = box;
                    Padding = Metrics.Transcript.RowPadding;
                    break;
                default:
                    _text = Text(TextStyles.ThreadText, "Color.TextPrimary");
                    Content = _text;
                    Padding = Metrics.Transcript.RowPadding;
                    break;
            }
        }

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
                return;
            }

            _row.PropertyChanged += OnRowChanged;
            if (_row.Block is { } block)
            {
                ShowClosed(block);
            }
            else
            {
                _text.FormattedText = null;
                _text.Text = _row.TailText;
                if (_marker is not null)
                {
                    _marker.Text = string.Empty;
                }
            }
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_row is null)
            {
                return;
            }

            if (args.PropertyName == nameof(AgentBlockRow.TailText) && !_row.IsClosed)
            {
                // The one thing a streamed batch does to the view: set the tail label's text.
                _text.Text = _row.TailText;
            }
            else if (args.PropertyName == nameof(AgentBlockRow.Block) && _row.Block is { } block)
            {
                ShowClosed(block);
            }
        }

        /// <summary>Replaces the plain text with the parsed spans, once.</summary>
        private void ShowClosed(TextBlock block)
        {
            if (_marker is not null)
            {
                _marker.Text = block.Marker ?? string.Empty;
            }

            if (block.Spans.All(span => span.Style == SpanStyle.None))
            {
                _text.FormattedText = null;
                _text.Text = string.Concat(block.Spans.Select(span => span.Text));
                return;
            }

            FormattedString formatted = new();
            foreach (TextSpan span in block.Spans)
            {
                Span run = new() { Text = span.Text };
                if (span.Style.HasFlag(SpanStyle.Code))
                {
                    run.FontFamily = Fonts.GeistMono400;
                    run.FontSize = Metrics.Transcript.InlineCodeSize;
                    run.SetDynamicResource(Span.TextColorProperty, "Color.Accent");
                }
                else if (span.Style.HasFlag(SpanStyle.Strong))
                {
                    run.FontFamily = Fonts.Geist600;
                }

                if (span.Style.HasFlag(SpanStyle.Emphasis))
                {
                    run.FontAttributes = FontAttributes.Italic;
                }

                formatted.Spans.Add(run);
            }

            _text.FormattedText = formatted;
        }
    }

    private sealed class InterruptedRowView : ContentView
    {
        private readonly Label _text = new();

        public InterruptedRowView()
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _text.HorizontalOptions = LayoutOptions.Start;
            Content = _text;
            Padding = Metrics.Transcript.RowPadding;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            _text.Text = (BindingContext as InterruptedRow)?.Text ?? string.Empty;
        }
    }

    private sealed class ErrorRowView : ContentView
    {
        private RunErrorRow? _row;
        private readonly Label _sentence = new();
        private readonly Button _providers = new() { Text = "Open Providers", VerticalOptions = LayoutOptions.Center };

        public ErrorRowView()
        {
            StatusMark mark = new() { Kind = StatusMarkKind.Stopped, VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(mark, "Stopped");
            _sentence.SetDynamicResource(StyleProperty, TextStyles.BodyWrap);
            _sentence.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _sentence.VerticalOptions = LayoutOptions.Center;
            _providers.SetDynamicResource(StyleProperty, TextStyles.TextButton);
            ControlClasses.SetClass(_providers, ControlClasses.TextRaised);
            Grid grid = new()
            {
                Padding = Metrics.Transcript.RowPadding,
                ColumnSpacing = Metrics.Transcript.ErrorGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            };
            grid.Add(mark, 0, 0);
            grid.Add(_sentence, 1, 0);
            grid.Add(_providers, 2, 0);
            Content = grid;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            RunErrorRow? row = _row = BindingContext as RunErrorRow;
            if (row is not null)
            {
                row.PropertyChanged += OnRowChanged;
            }

            _sentence.Text = row?.Sentence ?? string.Empty;
            _providers.IsVisible = row?.OffersProviders == true;
            _providers.Command = row?.OpenProvidersCommand;
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(RunErrorRow.Sentence) && _row is not null)
            {
                _sentence.Text = _row.Sentence;
            }
        }
    }
}

/// <summary>
/// One event per 30px row of the Events view (DQ-16, docs/design/ThreadSingle.dc.html): the seq and the time in
/// text-secondary, the kind in the title ink, the fields in text-primary, all Geist Mono 12, a border-light rule under each.
/// </summary>
public sealed class EventLogRowTemplate : IVirtualRowTemplate
{
    private static readonly object Key = new();

    public static EventLogRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => Key;

    public View Create(object key) => new RowView();

    private sealed class RowView : ContentView
    {
        private readonly Label _seq = Cell(TextStyles.Mono12, "Color.TextSecondary");
        private readonly Label _time = Cell(TextStyles.Mono12, "Color.TextSecondary");
        private readonly Label _kind = Cell(TextStyles.Mono12, "Color.TitleInk");
        private readonly Label _fields = Cell(TextStyles.Mono12, "Color.TextPrimary");

        public RowView()
        {
            BoxView rule = new() { HeightRequest = Metrics.EventLog.BorderWidth, VerticalOptions = LayoutOptions.End };
            rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderLight");
            Grid grid = new()
            {
                HeightRequest = Metrics.EventLog.RowHeight,
                Padding = Metrics.EventLog.RowPadding,
                ColumnSpacing = Metrics.EventLog.ColumnGap,
                ColumnDefinitions =
                [
                    new ColumnDefinition(Metrics.EventLog.SeqColumn),
                    new ColumnDefinition(Metrics.EventLog.TimeColumn),
                    new ColumnDefinition(Metrics.EventLog.KindColumn),
                    new ColumnDefinition(GridLength.Star),
                ],
            };
            Grid.SetColumnSpan(rule, 4);
            grid.Add(rule, 0, 0);
            grid.Add(_seq, 0, 0);
            grid.Add(_time, 1, 0);
            grid.Add(_kind, 2, 0);
            grid.Add(_fields, 3, 0);
            Content = grid;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            EventLogRowViewModel? row = BindingContext as EventLogRowViewModel;
            _seq.Text = row?.SeqText ?? string.Empty;
            _time.Text = row?.TimeText ?? string.Empty;
            _kind.Text = row?.Kind ?? string.Empty;
            _fields.Text = row?.FieldsText ?? string.Empty;
        }

        private static Label Cell(string style, string colourRole)
        {
            Label label = new() { VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
            label.SetDynamicResource(StyleProperty, style);
            label.SetDynamicResource(Label.TextColorProperty, colourRole);
            return label;
        }
    }
}
