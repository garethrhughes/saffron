using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// A sentence with a status mark before it (CommitPanel: the warnings, the reviewers, what was done, the checks): the mark in a slot 12 wide and one line high, the
/// sentence 8 after it at 12.5 in text-primary, wrapped and never cut. It is there only while it has something to say. Whatever is in the sentence is text.
/// </summary>
public sealed class StatusLine : ContentView
{
    public static readonly BindableProperty MarkProperty =
        BindableProperty.Create(nameof(Mark), typeof(StatusMarkKind), typeof(StatusLine), StatusMarkKind.None, propertyChanged: (line, _, _) => ((StatusLine)line).ShowMark());

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(StatusLine), string.Empty, propertyChanged: (line, _, _) => ((StatusLine)line).Show());

    public static readonly BindableProperty RunsProperty =
        BindableProperty.Create(nameof(Runs), typeof(IReadOnlyList<DialogRun>), typeof(StatusLine), propertyChanged: (line, _, _) => ((StatusLine)line).Show());

    public StatusLine()
    {
        AutomationProperties.SetIsInAccessibleTree(Drawn, false);
        Words.SetDynamicResource(StyleProperty, TextStyles.RefusalWrap);
        Words.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        Grid row = new()
        {
            ColumnSpacing = Metrics.StatusLine.Gap,
            ColumnDefinitions = [new ColumnDefinition(Metrics.StatusLine.MarkWidth), new ColumnDefinition(GridLength.Star)],
        };
        row.Add(new Grid { HeightRequest = Metrics.StatusLine.MarkHeight, VerticalOptions = LayoutOptions.Start, Children = { Drawn } });
        row.Add(Words, 1);
        Content = row;
        ShowMark();
        Show();
    }

    public StatusMark Drawn { get; } = new() { GlyphSize = Metrics.StatusLine.GlyphSize, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };

    public Label Words { get; } = new() { TextType = TextType.Text, StyleClass = [ControlClasses.NoHyphens] };

    public StatusMarkKind Mark
    {
        get => (StatusMarkKind)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    /// <summary>The sentence; or <see cref="Runs"/>, when a part of it is a literal.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IReadOnlyList<DialogRun>? Runs
    {
        get => (IReadOnlyList<DialogRun>?)GetValue(RunsProperty);
        set => SetValue(RunsProperty, value);
    }

    private void ShowMark() => Drawn.Kind = Mark;

    private void Show()
    {
        IReadOnlyList<DialogRun> runs = Runs is { Count: > 0 } given ? given : Text is { Length: > 0 } text ? [new DialogRun(text)] : [];
        IsVisible = runs.Count > 0;
        RunsText.Show(Words, runs, Metrics.StatusLine.LiteralSize, "Color.TitleInk");
    }
}

/// <summary>A sentence at 12.5 with names in it that stand out (CommitMessages, what a repository suggests; DQ-201).</summary>
public sealed class RunsSentence : ContentView
{
    public static readonly BindableProperty RunsProperty =
        BindableProperty.Create(nameof(Runs), typeof(IReadOnlyList<DialogRun>), typeof(RunsSentence), propertyChanged: (sentence, _, _) => ((RunsSentence)sentence).Show());

    public RunsSentence()
    {
        Words.SetDynamicResource(StyleProperty, TextStyles.SaidWrap);
        Words.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        Content = Words;
    }

    public Label Words { get; } = new() { TextType = TextType.Text, StyleClass = [ControlClasses.NoHyphens] };

    public IReadOnlyList<DialogRun>? Runs
    {
        get => (IReadOnlyList<DialogRun>?)GetValue(RunsProperty);
        set => SetValue(RunsProperty, value);
    }

    private void Show() => RunsText.Show(Words, Runs ?? [], Metrics.StatusLine.LiteralSize, "Color.TitleInk");
}

/// <summary>A caption that can hold a command (CommitPanel, the push switch's reason): the caption's ink, the literal at 11.5 in text-primary.</summary>
public sealed class RunsCaption : ContentView
{
    public static readonly BindableProperty RunsProperty =
        BindableProperty.Create(nameof(Runs), typeof(IReadOnlyList<DialogRun>), typeof(RunsCaption), propertyChanged: (caption, _, _) => ((RunsCaption)caption).Show());

    public RunsCaption()
    {
        Words.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
        Words.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        Content = Words;
    }

    public Label Words { get; } = new() { TextType = TextType.Text, StyleClass = [ControlClasses.NoHyphens] };

    public IReadOnlyList<DialogRun>? Runs
    {
        get => (IReadOnlyList<DialogRun>?)GetValue(RunsProperty);
        set => SetValue(RunsProperty, value);
    }

    private void Show() => RunsText.Show(Words, Runs ?? [], Metrics.CommitPanel.CaptionLiteralSize, "Color.TextPrimary");
}
