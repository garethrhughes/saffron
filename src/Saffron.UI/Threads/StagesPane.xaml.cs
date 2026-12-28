using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>Picks a Stages list entry's template: a section's title or a row.</summary>
public sealed class StageEntryTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Section { get; set; }

    public DataTemplate? Row { get; set; }

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) =>
        (item is StageSectionEntry ? Section : Row) ?? throw new InvalidOperationException("Both Stages templates are set in XAML.");
}

/// <summary>
/// The Stages view (feature 0018, section 3). The list is one Tab stop that takes the arrows, Home, End, Enter and
/// Escape (<see cref="StagesViewModel.Keys"/>); the detail follows the opened row's view model, drawing the Result tab's
/// fields as the returned block does and splitting its two columns as RunView's flex row does.
/// </summary>
public sealed partial class StagesPane : ContentView
{
    private StagesViewModel? _stages;
    private StageDetailViewModel? _detail;
    private bool _drawQueued;

    // What the Result tab and the one of what the step was given say, and the selection of each tab, which it has only while it shows (feature 0048, AC-19).
    private readonly PageArea _result;
    private readonly PageArea _given;
    private readonly (StageTab Tab, ThreadSelector Selector)[] _selectors;

    public StagesPane()
    {
        InitializeComponent();
        foreach (SelectableLabel label in new[] { ResultNote, NextTitle, NextLine, JsonTitle, JsonMatches, GivenNote, GivenNothing })
        {
            label.StyleClass = [ControlClasses.NoStop];
        }

        SaidLabels result = new(() => PageScroll.Width);
        _ = result.Part(StageDetailViewModel.NotePart, ResultNote);
        _ = result.Part(StageDetailViewModel.NextTitlePart, NextTitle);
        _ = result.Part(StageDetailViewModel.NextPart, NextLine);
        _ = result.Part(StageDetailViewModel.JsonTitlePart, JsonTitle);
        _ = result.Part(StageDetailViewModel.JsonMatchesPart, JsonMatches);
        _ = result.Part(StageDetailViewModel.JsonPart, Json);
        SaidLabels given = new(() => GivenPage.Width);
        _ = given.Part(StageDetailViewModel.GivenNotePart, GivenNote);
        _ = given.Part(StageDetailViewModel.GivenNothingPart, GivenNothing);
        (_result, _given) = (new PageArea(ResultPage, result, PageScroll), new PageArea(GivenPage, given));
        _selectors =
        [
            (StageTab.Result, new ThreadSelector(new TextSurface(PageScroll, [_result]))),
            (StageTab.Given, new ThreadSelector(new TextSurface(GivenPage, [_given, new ListArea(GivenList)]))),
            (StageTab.ToolCalls, new ThreadSelector(ToolList)),
            (StageTab.Conversation, new ThreadSelector(MessageList)),
        ];
        PageScroll.SizeChanged += (_, _) => _result.Texts.Say();
        KeyboardStop.SetKeys(ListScroll, chord => _stages?.Keys(chord) ?? false);
        Page.SizeChanged += (_, _) => SplitColumns();
        GivenPage.SizeChanged += (_, _) => FitGiven();
        GivenList.RowMeasured += _ => FitGiven();
        Loaded += (_, _) =>
        {
            KeyboardStop.FocusedChanged += OnFocusMoved;
            OnFocusMoved();
        };
        Unloaded += (_, _) => KeyboardStop.FocusedChanged -= OnFocusMoved;
    }

    /// <summary>What a tab has to read, as it is drawn; for a test and the fidelity hooks.</summary>
    internal TextSurface SurfaceOf(StageTab tab) => _selectors.Single(one => one.Tab == tab).Selector.Surface;

    /// <summary>Moves keyboard focus into the list (Stages opened by its key or ⋯).</summary>
    public void FocusList() => KeyboardStop.Focus(ListScroll);

    // The highlight is drawn only while the list has focus; the rows themselves are not focus stops.
    private void OnFocusMoved()
    {
        if (_stages is not null)
        {
            _stages.IsListFocused = ReferenceEquals(KeyboardStop.Focused, ListScroll);
        }
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_stages is not null)
        {
            _stages.PropertyChanged -= OnStagesChanged;
            _stages.HighlightMoved -= BringIntoView;
            _stages.Announced -= ScreenReader.Announce;
        }

        _stages = BindingContext as StagesViewModel;
        if (_stages is not null)
        {
            _stages.PropertyChanged += OnStagesChanged;
            _stages.HighlightMoved += BringIntoView;
            _stages.Announced += ScreenReader.Announce;
            OnFocusMoved();
        }

        Follow(_stages?.Detail);
        ShowTab();
    }

    private void OnStagesChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(StagesViewModel.Detail))
        {
            Follow(_stages?.Detail);
            ShowTab();
        }
        else if (args.PropertyName == nameof(StagesViewModel.Tab))
        {
            ShowTab();
        }
    }

    private void Follow(StageDetailViewModel? detail)
    {
        if (_detail is not null)
        {
            _detail.Updated -= QueueDraw;
        }

        _detail = detail;
        ToolList.Source = detail?.ToolRows;
        MessageList.Source = detail?.ConversationRows;
        GivenList.Source = detail?.GivenRows;
        if (detail is not null)
        {
            detail.Updated += QueueDraw;
        }

        Draw();
    }

    // One draw for each value the detail takes, however many of its properties changed.
    private void QueueDraw()
    {
        if (_drawQueued)
        {
            return;
        }

        _drawQueued = true;
        Dispatcher.Dispatch(() =>
        {
            _drawQueued = false;
            Draw();
            ShowTab();
        });
    }

    // The opened row's parts, each time it changes. Its fields are rebuilt whole: a row returns a handful.
    private void Draw()
    {
        if (_detail is not { } detail)
        {
            return;
        }

        StepLabel.Text = detail.StepText;
        TitleLabel.Text = detail.Name;
        Fields.Children.Clear();
        List<SelectableLabel> texts = [];
        foreach (ReturnedFieldRow field in detail.Fields)
        {
            Fields.Children.Add(TranscriptRowTemplate.ReturnedFieldView(field, texts));
        }

        Fields.IsVisible = detail.HasFields;
        NextCard.IsVisible = detail.HasNext;
        NextLine.FormattedText = NextText(detail);
        SemanticProperties.SetDescription(NextCard, detail.NextName);
        JsonBox.IsVisible = detail.HasJson;
        _result.Texts.DrawnFrom(0, StageDetailViewModel.NotePart, texts);
        _result.Show(detail.ResultWords);
        _given.Show(detail.GivenWords);
        GivenBox.IsVisible = detail.HasGiven;
        SplitColumns();
        FitGiven();
    }

    private void ShowTab()
    {
        StageTab tab = _stages?.Tab ?? StageTab.Result;
        bool shown = _detail is not null;
        PageScroll.IsVisible = shown && tab == StageTab.Result;
        ResultPage.IsVisible = tab == StageTab.Result;
        GivenPage.IsVisible = shown && tab == StageTab.Given;
        ToolList.IsVisible = shown && tab == StageTab.ToolCalls && _detail!.HasToolCalls;
        MessageList.IsVisible = shown && tab == StageTab.Conversation && _detail!.HasConversation;
        string? empty = tab switch
        {
            StageTab.ToolCalls when shown && !_detail!.HasToolCalls => _detail.NoToolCalls,
            StageTab.Conversation when shown && !_detail!.HasConversation => _detail.NoMessages,
            _ => null,
        };
        foreach ((StageTab one, ThreadSelector selector) in _selectors)
        {
            selector.Follow(shown && one == tab ? _detail!.PlaceOf(tab) : null);
        }

        Notice.Selection = _detail?.PlaceOf(tab)?.Selection;
        EmptyTab.Text = empty;
        EmptyTab.IsVisible = empty is not null;
    }

    // RunView: flex 3 1 360 and 2 1 280 with a 24 gap. Without the JSON the fields take the row.
    private void SplitColumns()
    {
        double width = Page.Width - Page.Padding.HorizontalThickness;
        if (width <= 0)
        {
            return;
        }

        if (_detail is not { HasJson: true })
        {
            ResultLeft.Width = GridLength.Star;
            ResultRight.Width = new GridLength(0);
            ResultPage.ColumnSpacing = 0;
            return;
        }

        (double left, double right) = Metrics.Stages.ResultColumns(width);
        ResultPage.ColumnSpacing = Metrics.Stages.BodyGap;
        ResultLeft.Width = new GridLength(left);
        ResultRight.Width = new GridLength(right);
    }

    // DQ-192: the condition in Geist Mono 12 secondary, its result in Geist Mono 12 title ink, then " · " and the sentence.
    private static FormattedString NextText(StageDetailViewModel detail)
    {
        FormattedString text = new();
        if (!detail.HasNext)
        {
            return text;
        }

        text.Spans.Add(Span(detail.NextCondition + " ", "Color.TextSecondary", mono: true));
        text.Spans.Add(Span(detail.NextResult, "Color.TitleInk", mono: true));
        text.Spans.Add(Span(StageSentences.ResultSeparator + detail.NextSentence, "Color.TextPrimary", mono: false));
        return text;
    }

    // What it was given is as high as its rows, and at most the room the tab leaves under its note (M-3); the list scrolls inside.
    private void FitGiven()
    {
        double room = GivenPage.Height - GivenPage.Padding.VerticalThickness - GivenNote.Height - GivenPage.RowSpacing - GivenBox.Padding.VerticalThickness;
        if (GivenPage.Height > 0 && room > 0)
        {
            GivenList.HeightRequest = Math.Min(GivenList.Extent, room);
        }
    }

    // A run in its label's style; a literal in Geist Mono 12 (the label's own face otherwise).
    private static Span Span(string text, string colour, bool mono)
    {
        Span span = new() { Text = text };
        span.SetDynamicResource(Microsoft.Maui.Controls.Span.TextColorProperty, colour);
        if (mono)
        {
            span.FontFamily = Fonts.GeistMono400;
            span.FontSize = Metrics.Stages.MonoSize;
        }

        return span;
    }

    // The highlighted row, moved by a key, is scrolled into view. The ring is the row's own (ShowsHighlight, in XAML);
    // focus stays on the list, which is the one stop.
    private void BringIntoView(string key)
    {
        foreach (IView child in List.Children)
        {
            if (child is ContentButton { BindingContext: StageRowEntry row } button && row.Key == key)
            {
                _ = ListScroll.ScrollToAsync(button, ScrollToPosition.MakeVisible, animated: false);
                return;
            }
        }
    }
}
