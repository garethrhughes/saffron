using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// The transcript's row views, built in code and bound by hand: a row view is pooled and re-bound as the
/// list scrolls, and the tail block's label is the only thing a streamed token touches.
/// </summary>
public sealed partial class TranscriptRowTemplate : IVirtualRowTemplate
{
    /// <summary>The design id of the three dots under a block still arriving (ThreadSingle, DQ-17).</summary>
    public const string WritingDotsId = "div:writing";

    private readonly bool _inThread;

    private TranscriptRowTemplate(bool inThread) => _inThread = inThread;

    /// <summary>A thread's rows: their text is one, and the thread's selection goes through it (feature 0048).</summary>
    public static TranscriptRowTemplate Instance { get; } = new(inThread: true);

    /// <summary>The rows of a stage's detail: each text selects by itself, until part 3 of feature 0048.</summary>
    public static TranscriptRowTemplate Details { get; } = new(inThread: false);

    /// <summary>The pool key of the tool row of a command (feature 0022) and of a connection's call (feature 0039): its view is a button, a file call's is not; off while it cannot open.</summary>
    private static readonly object CommandToolKey = new();

    private static readonly object Heading1Key = new();
    private static readonly object Heading2Key = new();

    public object KeyOf(object row) => row switch
    {
        // Drawn larger than the thread's text: a view keeps the size it is made in (feature 0041, D-31).
        AgentBlockRow { Kind: TextBlockKind.Heading, Block.Level: 1 } => Heading1Key,
        AgentBlockRow { Kind: TextBlockKind.Heading, Block.Level: 2 } => Heading2Key,
        AgentBlockRow block => block.Kind,
        ToolCallRow { Kind: ToolKind.Command or ToolKind.Connection } => CommandToolKey,
        _ => row.GetType(),
    };

    public View Create(object key) => key switch
    {
        TextBlockKind kind => new ReplyBlockView(kind, inThread: _inThread),
        _ when ReferenceEquals(key, Heading1Key) => new ReplyBlockView(TextBlockKind.Heading, TextStyles.ReplyHeading1, _inThread),
        _ when ReferenceEquals(key, Heading2Key) => new ReplyBlockView(TextBlockKind.Heading, TextStyles.ReplyHeading2, _inThread),
        _ when ReferenceEquals(key, CommandToolKey) => new ToolRowView(opens: true, _inThread),
        Type type when type == typeof(UserMessageRow) => new UserRowView(_inThread),
        Type type when type == typeof(RunErrorRow) => new ErrorRowView(),
        Type type when type == typeof(ToolCallRow) => new ToolRowView(opens: false, _inThread),
        Type type when type == typeof(RetriedRow) => new RetriedRowView(),
        Type type when type == typeof(FailureCardRow) => new FailureCardView(),
        Type type when type == typeof(ApprovalCardRow) => new ApprovalCardView(),
        Type type when type == typeof(RoundsCardRow) || type == typeof(GateCardRow) => new QuestionCardView(),
        Type type when type == typeof(RoundsFoldRow) => new RoundsFoldView(),
        Type type when type == typeof(ModelLineRow) => new ModelLineRowView(),
        Type type when type == typeof(WritingRow) => new WritingRowView(),
        Type type when type == typeof(ReturnedRow) => new ReturnedRowView(),
        Type type when type == typeof(AskedAgainRow) => new AskedAgainRowView(),
        Type type when type == typeof(ConnectionLeftOutRow) => new ConnectionLeftOutRowView(),
        Type type when type == typeof(ChangesNotRecordedRow) => new ChangesNotRecordedRowView(),
        Type type when type == typeof(CommitRow) => new CommitRowView(),
        Type type when type == typeof(PushRow) => new PushRowView(),
        Type type when type == typeof(PullRequestRow) => new PullRequestRowView(),
        Type type when type == typeof(MergeOutcomeRow) => new MergeOutcomeRowView(),
        Type type when type == typeof(StepHeaderRow) => new StepHeaderRowView(),
        _ => new InterruptedRowView(),
    };

    /// <summary>A table says how many rows it has; what was worked out for it before is as good as a measure.</summary>
    public double? GuessHeight(object row) => row is TranscriptRow { DrawsNothing: true } ? 0 : row is AgentBlockRow { Block.Table: { } table } block
        ? (block.TableLayout?.Height ?? ((table.Rows.Count + 1) * Metrics.ReplyTable.RowGuess)) + GapUnder(TextBlockKind.Table)
        : null;

    public bool DrawsNothing(object row) => row is TranscriptRow { DrawsNothing: true };

    private static SelectableLabel Text(string style, string colourRole, bool inThread = false)
    {
        SelectableLabel label = new() { IsPartOfSelection = inThread };
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, colourRole);
        return label;
    }

    /// <summary>The user's message: a bubble at the right, at most 78% of the column (Main frame).</summary>
    private sealed class UserRowView : ContentView, IDrawsSelection
    {
        private const double RestFraction = 1 - Metrics.Transcript.BubbleMaxWidthFraction;

        private readonly SelectableLabel _text;
        private UserMessageRow? _row;
        private readonly Terminal.SentAttachmentsView _attached = new();

        public UserRowView(bool inThread)
        {
            _text = Text(TextStyles.Bubble, "Color.TitleInk", inThread);
            Border bubble = new()
            {
                StrokeThickness = Metrics.Transcript.BubbleBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.Transcript.BubbleRadius },
                Padding = Metrics.Transcript.BubblePadding,
                HorizontalOptions = LayoutOptions.End,
                Content = new VerticalStackLayout { Spacing = Metrics.Terminal.ChipGap, Children = { _text, _attached } },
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
            _row?.PropertyChanged -= OnRowChanged;
            _row = BindingContext as UserMessageRow;
            _row?.PropertyChanged += OnRowChanged;
            UserMessageRow? row = _row;
            _text.Text = row?.Text ?? string.Empty;
            _text.IsVisible = row?.HasText != false;
            _attached.Show(row?.Attachments);
            this.Draw(row?.Selected);
        }

        public IEnumerable<PartLabel> Texts => _text.IsVisible ? [PartLabel.Of(0, _text)] : [];

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args) => this.Draw(_row?.Selected);
    }

    /// <summary>Interrupted (ThreadSingle, DQ-17): an 11px square at stroke 2.2, 6 before the word, 12px, secondary ink.</summary>
    private sealed class InterruptedRowView : ContentView
    {
        private readonly Label _text = new() { VerticalOptions = LayoutOptions.Center };

        public InterruptedRowView()
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Content = new HorizontalStackLayout
            {
                Spacing = Metrics.Streaming.InterruptedGap,
                HorizontalOptions = LayoutOptions.Start,
                Children =
                {
                    TranscriptIcon(IconPaths.StopSquare, Metrics.Streaming.InterruptedIconSize, Metrics.Streaming.InterruptedIconStroke, "Color.TextSecondary"),
                    _text,
                },
            };
            Padding = Metrics.Transcript.RowPadding;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            _text.Text = (BindingContext as InterruptedRow)?.Text ?? string.Empty;
        }
    }

    /// <summary>The space a block row leaves under its text: a list item its item gap, any other block the row gap.</summary>
    public static double GapUnder(TextBlockKind kind) =>
        kind == TextBlockKind.ListItem ? Metrics.Transcript.ListItemGap : Metrics.Transcript.RowGap;

    /// <summary>
    /// The dots' row (DQ-17): the dots at the transcript's left edge, <c>DotsTop</c> under the text of the block above. It
    /// is drawn up into that block's gap rather than laid out there, so a new block above changes no height.
    /// </summary>
    private sealed class WritingRowView : ContentView
    {
        private readonly WritingDots _dots = new();
        private WritingRow? _row;

        public WritingRowView()
        {
            Content = _dots;
            Padding = Metrics.Transcript.RowPadding;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            _row = BindingContext as WritingRow;
            if (_row is not null)
            {
                _row.PropertyChanged += OnRowChanged;
            }

            _dots.Show(_row is not null);
            Place();
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args) => Place();

        private void Place() => TranslationY = Metrics.Streaming.DotsTop - (_row?.GapAbove ?? Metrics.Transcript.RowGap);
    }

    /// <summary>The model line above a reply's first block (ThreadSingle, DQ-17): "Claude" 12px, then "· sonnet" in Geist Mono 11.</summary>
    private sealed class ModelLineRowView : ContentView
    {
        private readonly Label _family = new() { VerticalOptions = LayoutOptions.Center };
        private readonly Label _model = new() { VerticalOptions = LayoutOptions.Center };
        private ModelLineRow? _row;

        public ModelLineRowView()
        {
            _family.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _family.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _model.SetDynamicResource(StyleProperty, TextStyles.Mono11);
            _model.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Content = new HorizontalStackLayout { Spacing = Metrics.Streaming.ModelWordGap, Children = { _family, _model } };
            Padding = new Thickness(Metrics.Transcript.PaddingHorizontal, 0, Metrics.Transcript.PaddingHorizontal, Metrics.Streaming.ModelLineGap);
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            _row = BindingContext as ModelLineRow;
            if (_row is not null)
            {
                _row.PropertyChanged += OnRowChanged;
            }

            Show();
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args) => Show();

        private void Show()
        {
            _family.Text = _row?.Family ?? string.Empty;
            _model.Text = _row?.Model ?? string.Empty;
            SemanticProperties.SetDescription(this, _row?.AccessibleName);
        }
    }

    /// <summary>
    /// Three 6px dots in secondary ink, 5 apart, pulsing from a quarter to full opacity over 1.2 s, each 0.2 s after the
    /// last (ThreadSingle's dr-pulse, DQ-17). The pulse runs only while the dots are shown on a live view: it is drawing,
    /// not work, and nothing else runs for it.
    /// </summary>
    private sealed class WritingDots : HorizontalStackLayout
    {
        private const string PulseName = "saffron-writing-pulse";
        private readonly BoxView[] _dots = new BoxView[3];

        public WritingDots()
        {
            Spacing = Metrics.Streaming.DotGap;
            HorizontalOptions = LayoutOptions.Start;
            IsVisible = false;
            DesignId.SetId(this, WritingDotsId);
            AutomationProperties.SetIsInAccessibleTree(this, true);
            SemanticProperties.SetDescription(this, RunSentences.Writing);
            for (int index = 0; index < _dots.Length; index++)
            {
                BoxView dot = new()
                {
                    WidthRequest = Metrics.Streaming.Dot,
                    HeightRequest = Metrics.Streaming.Dot,
                    CornerRadius = Metrics.Streaming.Dot / 2,
                    InputTransparent = true,
                };
                dot.SetDynamicResource(BoxView.ColorProperty, "Color.TextSecondary");
                _dots[index] = dot;
                Children.Add(dot);
            }

            HandlerChanged += (_, _) => Pulse();
        }

        public void Show(bool shown)
        {
            if (IsVisible == shown)
            {
                return;
            }

            IsVisible = shown;
            Pulse();
        }

        private void Pulse()
        {
            this.AbortAnimation(PulseName);
            if (!IsVisible || Handler is null)
            {
                return;
            }

            Animation pulse = new();
            double period = Metrics.Streaming.PulseMilliseconds;
            for (int index = 0; index < _dots.Length; index++)
            {
                BoxView dot = _dots[index];
                double offset = index * Metrics.Streaming.PulseStaggerMilliseconds / period;
                pulse.Add(0, 1, new Animation(progress => dot.Opacity = PulseOpacity((progress + 1 - offset) % 1)));
            }

            pulse.Commit(this, PulseName, length: Metrics.Streaming.PulseMilliseconds, repeat: () => IsVisible && Handler is not null);
        }

        /// <summary>dr-pulse: a quarter at 0%, 80% and 100%, full at 40%, linear between.</summary>
        private static double PulseOpacity(double at) => at switch
        {
            < 0.4 => Metrics.Streaming.PulseLow + ((1 - Metrics.Streaming.PulseLow) * (at / 0.4)),
            < 0.8 => 1 - ((1 - Metrics.Streaming.PulseLow) * ((at - 0.4) / 0.4)),
            _ => Metrics.Streaming.PulseLow,
        };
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
            grid.Add(rule, 0, 0);
            Grid.SetColumnSpan(rule, 4);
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
