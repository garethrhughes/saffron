using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

/// <summary>What an answer risks, in a box with a warn border: a heading that says it, a point for each thing, and what Saffron can't know (ConnectionsTrust, DQ-331, DQ-376).</summary>
public sealed class RiskBox : ContentView
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(nameof(Title), typeof(string), typeof(RiskBox), string.Empty, propertyChanged: (box, _, now) => ((RiskBox)box)._title.Text = (string)now);
    public static readonly BindableProperty EndProperty = BindableProperty.Create(nameof(End), typeof(string), typeof(RiskBox), string.Empty, propertyChanged: (box, _, now) => ((RiskBox)box)._end.Text = (string)now);
    public static readonly BindableProperty PointsProperty =
        BindableProperty.Create(nameof(Points), typeof(IReadOnlyList<string>), typeof(RiskBox), Array.Empty<string>(), propertyChanged: (box, _, now) => ((RiskBox)box)._points.Points = (IReadOnlyList<string>)now);

    private readonly Label _title = Line(TextStyles.BodySemiboldWrap, "Color.TitleInk");
    private readonly Label _end = Line(TextStyles.BodyLoose, "Color.TextPrimary");
    private readonly PointList _points = new() { IsLoud = true };

    public RiskBox()
    {
        StatusMark mark = new() { Kind = StatusMarkKind.Caution, VerticalOptions = LayoutOptions.Start, Margin = Metrics.Connections.LineMarkMargin };
        AutomationProperties.SetIsInAccessibleTree(mark, false);
        SemanticProperties.SetHeadingLevel(_title, SemanticHeadingLevel.Level3);
        Grid heading = new() { ColumnSpacing = Metrics.Connections.LineMarkGap, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)] };
        heading.Add(mark);
        heading.Add(_title, 1);
        Border box = new()
        {
            StrokeThickness = Metrics.Connections.FieldBorder,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Connections.PartRadius },
            Padding = Metrics.Connections.PartPadding,
            Content = new WholePixelColumn { Spacing = Metrics.Connections.PartGap, Children = { heading, _points, _end } },
        };
        box.SetDynamicResource(Border.StrokeProperty, "Color.WarnBorder");
        box.SetDynamicResource(BackgroundColorProperty, "Color.Surface");
        Content = box;
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public IReadOnlyList<string> Points
    {
        get => (IReadOnlyList<string>)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public string End
    {
        get => (string)GetValue(EndProperty);
        set => SetValue(EndProperty, value);
    }

    private static Label Line(string style, string ink)
    {
        Label line = new() { LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens], TextType = TextType.Text };
        line.SetDynamicResource(StyleProperty, style);
        line.SetDynamicResource(Label.TextColorProperty, ink);
        return line;
    }
}
