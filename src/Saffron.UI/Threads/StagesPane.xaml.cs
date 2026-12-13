using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;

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

    public StagesPane()
    {
        InitializeComponent();
        KeyboardStop.SetKeys(ListScroll, chord => _stages?.Keys(chord) ?? false);
        Page.SizeChanged += (_, _) => SplitColumns();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_stages is not null)
        {
            _stages.PropertyChanged -= OnStagesChanged;
            _stages.HighlightMoved -= BringIntoView;
        }

        _stages = BindingContext as StagesViewModel;
        if (_stages is not null)
        {
            _stages.PropertyChanged += OnStagesChanged;
            _stages.HighlightMoved += BringIntoView;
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
            _detail.PropertyChanged -= OnDetailChanged;
        }

        _detail = detail;
        ToolList.Source = detail?.ToolRows;
        MessageList.Source = detail?.ConversationRows;
        if (detail is not null)
        {
            detail.PropertyChanged += OnDetailChanged;
        }

        Draw();
    }

    private void OnDetailChanged(object? sender, PropertyChangedEventArgs args)
    {
        Draw();
        if (args.PropertyName is nameof(StageDetailViewModel.HasToolCalls) or nameof(StageDetailViewModel.HasConversation))
        {
            ShowTab();
        }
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
        foreach (ReturnedFieldRow field in detail.Fields)
        {
            Fields.Children.Add(TranscriptRowTemplate.ReturnedFieldView(field));
        }

        Fields.IsVisible = detail.HasFields;
        ResultNote.Text = detail.ResultNote;
        ResultNote.IsVisible = detail.HasResultNote;
        NextCard.IsVisible = detail.HasNext;
        NextTitle.Text = detail.NextTitle;
        NextLine.FormattedText = NextText(detail);
        SemanticProperties.SetDescription(NextCard, detail.NextName);
        JsonBox.IsVisible = detail.HasJson;
        JsonTitle.Text = detail.JsonTitle;
        JsonMatches.Text = detail.JsonMatches;
        Json.Text = detail.Json;
        GivenNote.Text = detail.GivenNote;
        GivenNote.IsVisible = detail.HasGiven;
        GivenBox.IsVisible = detail.HasGiven;
        Given.FormattedText = GivenText(detail);
        GivenNothing.Text = detail.GivenNothing;
        GivenNothing.IsVisible = detail.HasNoGiven;
        SplitColumns();
    }

    private void ShowTab()
    {
        StageTab tab = _stages?.Tab ?? StageTab.Result;
        bool shown = _detail is not null;
        PageScroll.IsVisible = shown && tab is StageTab.Result or StageTab.Given;
        ResultPage.IsVisible = tab == StageTab.Result;
        GivenPage.IsVisible = tab == StageTab.Given;
        ToolList.IsVisible = shown && tab == StageTab.ToolCalls && _detail!.HasToolCalls;
        MessageList.IsVisible = shown && tab == StageTab.Conversation && _detail!.HasConversation;
        string? empty = tab switch
        {
            StageTab.ToolCalls when shown && !_detail!.HasToolCalls => _detail.NoToolCalls,
            StageTab.Conversation when shown && !_detail!.HasConversation => _detail.NoMessages,
            _ => null,
        };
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

    // DQ-195: what the step was given, its diff's line in the secondary ink.
    private static FormattedString GivenText(StageDetailViewModel detail)
    {
        FormattedString text = new();
        for (int index = 0; index < detail.GivenLines.Count; index++)
        {
            GivenLine line = detail.GivenLines[index];
            string ending = index < detail.GivenLines.Count - 1 ? "\n" : string.Empty;
            text.Spans.Add(Span(line.Text + ending, line.IsDiffLine ? "Color.TextSecondary" : "Color.TextPrimary", mono: false));
        }

        return text;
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

    // The highlighted row, moved by a key, is brought into view and takes the ring.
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
