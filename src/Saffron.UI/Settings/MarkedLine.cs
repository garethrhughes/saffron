using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Settings;

/// <summary>
/// A sentence with a mark before it, as the connections' frames draw what the user should read before a press: the warn triangle, or a quiet i. A literal in it (a
/// path, a host, a sign) is monospaced. Whatever is in it is text: nothing in it is a link or markup.
/// </summary>
public sealed class MarkedLine : ContentView
{
    public static readonly BindableProperty TextProperty = Part(nameof(Text));
    public static readonly BindableProperty LiteralProperty = Part(nameof(Literal));
    public static readonly BindableProperty ThenProperty = Part(nameof(Then));
    public static readonly BindableProperty SecondProperty = Part(nameof(Second));
    public static readonly BindableProperty AfterProperty = Part(nameof(After));
    public static readonly BindableProperty IsWarningProperty =
        BindableProperty.Create(nameof(IsWarning), typeof(bool), typeof(MarkedLine), true, propertyChanged: (line, _, _) => ((MarkedLine)line).ShowMark());

    /// <summary>Without one it is a sentence of the page's own size, with its literal.</summary>
    public static readonly BindableProperty HasMarkProperty =
        BindableProperty.Create(nameof(HasMark), typeof(bool), typeof(MarkedLine), true, propertyChanged: (line, _, _) => ((MarkedLine)line).ShowMark());

    private readonly Label _words;
    private readonly Grid _row = new() { ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)] };
    private readonly ContentView _mark = new() { VerticalOptions = LayoutOptions.Start, Margin = Metrics.Connections.LineMarkMargin };

    public MarkedLine()
        : this(new Label { StyleClass = [ControlClasses.NoHyphens] })
    {
    }

    /// <param name="words">What its words are drawn in: a text that can be selected with what is around it (feature 0048).</param>
    internal MarkedLine(Label words)
    {
        _words = words;
        _words.LineBreakMode = LineBreakMode.CharacterWrap;
        _words.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        AutomationProperties.SetIsInAccessibleTree(_mark, false);
        _row.Add(_mark);
        _row.Add(_words, 1);
        Content = _row;
        ShowMark();
    }

    /// <summary>The sentence, or what stands before the literal.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Literal
    {
        get => (string)GetValue(LiteralProperty);
        set => SetValue(LiteralProperty, value);
    }

    /// <summary>Between the literal and a second one.</summary>
    public string Then
    {
        get => (string)GetValue(ThenProperty);
        set => SetValue(ThenProperty, value);
    }

    public string Second
    {
        get => (string)GetValue(SecondProperty);
        set => SetValue(SecondProperty, value);
    }

    public string After
    {
        get => (string)GetValue(AfterProperty);
        set => SetValue(AfterProperty, value);
    }

    public bool IsWarning
    {
        get => (bool)GetValue(IsWarningProperty);
        set => SetValue(IsWarningProperty, value);
    }

    public bool HasMark
    {
        get => (bool)GetValue(HasMarkProperty);
        set => SetValue(HasMarkProperty, value);
    }

    private static BindableProperty Part(string name) =>
        BindableProperty.Create(name, typeof(string), typeof(MarkedLine), string.Empty, propertyChanged: (line, _, _) => ((MarkedLine)line).ShowWords());

    private void ShowWords()
    {
        // Whole for a reader and for a test, whatever it is drawn as.
        SemanticProperties.SetDescription(_words, Text + Literal + Then + Second + After);
        if (string.IsNullOrEmpty(Literal))
        {
            _words.FormattedText = null;
            _words.Text = Text + After;
            return;
        }

        FormattedString words = new();
        foreach ((string part, bool isLiteral) in new[] { (Text, false), (Literal, true), (Then, false), (Second, true), (After, false) })
        {
            if (string.IsNullOrEmpty(part))
            {
                continue;
            }

            Span span = new() { Text = part };
            if (isLiteral)
            {
                span.FontFamily = Fonts.GeistMono400;
                span.FontSize = Metrics.Connections.LiteralSize;
                span.SetDynamicResource(Span.TextColorProperty, "Color.TitleInk");
            }

            words.Spans.Add(span);
        }

        _words.FormattedText = words;
    }

    private void ShowMark()
    {
        _words.SetDynamicResource(StyleProperty, HasMark ? TextStyles.SaidWrap : TextStyles.BodyLoose);
        _row.ColumnSpacing = HasMark ? Metrics.Connections.LineMarkGap : 0;
        _mark.IsVisible = HasMark;
        if (IsWarning)
        {
            _mark.Content = new StatusMark { Kind = StatusMarkKind.Caution };
            return;
        }

        Path info = new();
        Icon.SetData(info, IconPaths.Info);
        Icon.SetSize(info, Metrics.Connections.LineMarkSize);
        Icon.SetStrokeWidth(info, Metrics.Connections.LineMarkStroke);
        info.SetDynamicResource(Shape.StrokeProperty, "Color.TextSecondary");
        _mark.Content = info;
    }
}
