using System.Windows.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Design;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Controls;

/// <summary>
/// A <see cref="RefusalText"/> as CommitMessages draws it (DQ-277, DQ-279): a danger cross or a warn triangle, what happened, the setting in Geist Mono, what to do, a
/// folded Why that opens in place, and at most one raised button, which is never where the keyboard goes by itself. Whatever is in the sentences is text.
/// </summary>
public sealed class RefusalView : ContentView
{
    public static readonly BindableProperty RefusalProperty =
        BindableProperty.Create(nameof(Refusal), typeof(RefusalText), typeof(RefusalView), propertyChanged: (view, _, _) => ((RefusalView)view).Show());

    public static readonly BindableProperty ActionTextProperty =
        BindableProperty.Create(nameof(ActionText), typeof(string), typeof(RefusalView), string.Empty, propertyChanged: (view, _, _) => ((RefusalView)view).ShowAction());

    public static readonly BindableProperty ActionCommandProperty =
        BindableProperty.Create(nameof(ActionCommand), typeof(ICommand), typeof(RefusalView), propertyChanged: (view, _, _) => ((RefusalView)view).ShowAction());

    public static readonly BindableProperty IsActionEnabledProperty =
        BindableProperty.Create(nameof(IsActionEnabled), typeof(bool), typeof(RefusalView), true, propertyChanged: (view, _, _) => ((RefusalView)view).ShowAction());

    private readonly ContentView _mark = new() { VerticalOptions = LayoutOptions.Start, Margin = Metrics.Refusal.MarkMargin };
    private readonly Label _why = Line(TextStyles.CaptionLoose, "Color.TextSecondary");
    private readonly Label _action = new() { TextType = TextType.Text, VerticalOptions = LayoutOptions.Center };
    private readonly Path _chevron = new() { VerticalOptions = LayoutOptions.Center };

    public RefusalView()
    {
        AutomationProperties.SetIsInAccessibleTree(_mark, false);
        AutomationProperties.SetIsInAccessibleTree(_chevron, false);
        Setting.LineBreakMode = LineBreakMode.CharacterWrap;
        Icon.SetSize(_chevron, Metrics.Refusal.ChevronSize);
        Icon.SetStrokeWidth(_chevron, Metrics.Refusal.ChevronStroke);
        _chevron.SetDynamicResource(Shape.StrokeProperty, "Color.TextSecondary");
        Label word = Line(TextStyles.Caption, "Color.TextSecondary");
        word.Text = WhyWord;
        WhyButton = new ContentButton
        {
            Variant = ButtonVariant.Link,
            HorizontalOptions = LayoutOptions.Start,
            Content = new HorizontalStackLayout { Spacing = Metrics.Refusal.ChevronGap, Children = { _chevron, word } },
        };
        WhyButton.Clicked += (_, _) => ShowWhy(!_why.IsVisible);
        _action.SetDynamicResource(StyleProperty, TextStyles.CaptionMedium);
        _action.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Border face = new()
        {
            StrokeThickness = Metrics.TextButton.Border,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.TextButton.Radius },
            Padding = Metrics.TextButton.SmallPadding,
            Content = _action,
        };
        face.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        face.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");

        // Not a stock button: what it does can't be taken back, so its owner says which presses count (infosec of 0047 round B, L-3).
        ActionButton = new ContentButton { Variant = ButtonVariant.Raised, HorizontalOptions = LayoutOptions.Start, Margin = Metrics.Refusal.ActionMargin, Content = face };
        DesignId.SetId(ActionButton, "button:refusal action");

        Grid row = new() { ColumnSpacing = Metrics.Refusal.MarkGap, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)] };
        row.Add(_mark);
        row.Add(new VerticalStackLayout { Spacing = Metrics.Refusal.Gap, Children = { What, Setting, Do, WhyButton, _why, ActionButton } }, 1);
        row.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
        Grid.SetColumnSpan(Points, 2);
        row.Add(Points, 0, 1);
        Content = row;
        Show();
        ShowAction();
    }

    public const string WhyWord = "Why";

    /// <summary>What happened.</summary>
    public Label What { get; } = Line(TextStyles.BodyMediumWrap, "Color.TitleInk");

    /// <summary>The points under it, from the mark's edge as RunAnswers draws them (DQ-440).</summary>
    public VerticalStackLayout Points { get; } = new() { Margin = Metrics.Refusal.PointsMargin };

    /// <summary>The git setting at fault.</summary>
    public Label Setting { get; } = Line(TextStyles.RefusalSetting, "Color.TextSecondary");

    /// <summary>What to do.</summary>
    public Label Do { get; } = Line(TextStyles.SaidWrap, "Color.TextPrimary");

    /// <summary>The rest, folded.</summary>
    public Label Why => _why;

    public ContentButton WhyButton { get; }

    public ContentButton ActionButton { get; }

    public RefusalText? Refusal
    {
        get => (RefusalText?)GetValue(RefusalProperty);
        set => SetValue(RefusalProperty, value);
    }

    /// <summary>The one button's words; empty: there is none.</summary>
    public string ActionText
    {
        get => (string)GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => (ICommand?)GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    public bool IsActionEnabled
    {
        get => (bool)GetValue(IsActionEnabledProperty);
        set => SetValue(IsActionEnabledProperty, value);
    }

    private void Show()
    {
        RefusalText? refusal = Refusal;
        IsVisible = refusal is not null;
        ShowWhat(refusal);
        ShowPoints(refusal?.Points ?? []);
        Setting.Text = refusal?.Setting ?? string.Empty;
        Setting.IsVisible = Setting.Text.Length > 0;
        ShowDo(refusal?.Do ?? []);
        _why.Text = refusal?.Why ?? string.Empty;
        WhyButton.IsVisible = _why.Text.Length > 0;
        ShowWhy(open: false);
        _mark.Content = Mark(refusal?.IsWarning == true);
    }

    private void ShowWhat(RefusalText? refusal)
    {
        IReadOnlyList<DialogRun> runs = refusal is null ? []
            : refusal.Strong.Length == 0 ? [new DialogRun(refusal.What)]
            : [new DialogRun(refusal.What), new DialogRun($" {refusal.Strong}", DialogRunStyle.Strong)];
        RunsText.Show(What, runs, Metrics.Refusal.LiteralSize, "Color.TitleInk");
    }

    private void ShowPoints(IReadOnlyList<string> points)
    {
        Points.IsVisible = points.Count > 0;
        Points.Children.Clear();
        foreach (string point in points)
        {
            Label mark = Line(TextStyles.DialogPoint, "Color.TextPrimary"), words = Line(TextStyles.DialogPoint, "Color.TextPrimary");
            mark.Text = "\u2022";
            mark.HorizontalOptions = LayoutOptions.End;
            mark.Margin = Metrics.Dialog.PointMarkMargin;
            AutomationProperties.SetIsInAccessibleTree(mark, false);
            words.Text = point;
            Grid row = new() { ColumnSpacing = 0, ColumnDefinitions = [new ColumnDefinition(Metrics.Dialog.PointIndent), new ColumnDefinition(GridLength.Star)] };
            row.Add(mark);
            row.Add(words, 1);
            Points.Children.Add(row);
        }
    }

    private void ShowDo(IReadOnlyList<DialogRun> runs)
    {
        Do.IsVisible = runs.Count > 0;
        RunsText.Show(Do, runs, Metrics.Refusal.LiteralSize, "Color.TitleInk");
    }

    private void ShowWhy(bool open)
    {
        _why.IsVisible = open && _why.Text.Length > 0;
        Icon.SetData(_chevron, open ? IconPaths.Chevron : IconPaths.ChevronRight);
        SemanticProperties.SetDescription(WhyButton, open ? $"{WhyWord}, open" : $"{WhyWord}, closed");
    }

    private void ShowAction()
    {
        _action.Text = ActionText;
        SemanticProperties.SetDescription(ActionButton, ActionText);
        ActionButton.IsVisible = ActionText.Length > 0;
        ActionButton.Command = ActionCommand;
        ActionButton.IsEnabled = IsActionEnabled;
    }

    private static Path Mark(bool isWarning)
    {
        Path mark = new();
        Icon.SetData(mark, isWarning ? IconPaths.Warn : IconPaths.Cross);
        Icon.SetSize(mark, isWarning ? Metrics.Refusal.WarnSize : Metrics.Refusal.CrossSize);
        Icon.SetStrokeWidth(mark, isWarning ? Metrics.Refusal.WarnStroke : Metrics.Refusal.CrossStroke);
        mark.SetDynamicResource(Shape.StrokeProperty, isWarning ? "Color.Warn" : "Color.Danger");
        return mark;
    }

    private static Label Line(string style, string ink)
    {
        Label line = new() { TextType = TextType.Text, StyleClass = [ControlClasses.NoHyphens] };
        line.SetDynamicResource(StyleProperty, style);
        line.SetDynamicResource(Label.TextColorProperty, ink);
        return line;
    }
}
