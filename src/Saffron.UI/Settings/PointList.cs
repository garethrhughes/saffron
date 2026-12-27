using System.Globalization;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

/// <summary>One fact on each line, after a dot, or after its number where the lines are steps (DQ-315, DQ-353, DQ-373, DQ-374). On whole pixels: the tails of its letters were left out beside a field otherwise.</summary>
public sealed class PointList : WholePixelColumn
{
    public static readonly BindableProperty PointsProperty =
        BindableProperty.Create(nameof(Points), typeof(IReadOnlyList<string>), typeof(PointList), Array.Empty<string>(), propertyChanged: (list, _, _) => ((PointList)list).Rebuild());

    public static readonly BindableProperty IsNumberedProperty =
        BindableProperty.Create(nameof(IsNumbered), typeof(bool), typeof(PointList), false, propertyChanged: (list, _, _) => ((PointList)list).Rebuild());

    /// <summary>As the text round it, where the points are what the user has to read before an answer.</summary>
    public static readonly BindableProperty IsLoudProperty =
        BindableProperty.Create(nameof(IsLoud), typeof(bool), typeof(PointList), false, propertyChanged: (list, _, _) => ((PointList)list).Rebuild());

    public PointList() => Spacing = Metrics.Connections.PointGap;

    public IReadOnlyList<string> Points
    {
        get => (IReadOnlyList<string>)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public bool IsNumbered
    {
        get => (bool)GetValue(IsNumberedProperty);
        set => SetValue(IsNumberedProperty, value);
    }

    public bool IsLoud
    {
        get => (bool)GetValue(IsLoudProperty);
        set => SetValue(IsLoudProperty, value);
    }

    private void Rebuild()
    {
        Clear();
        Spacing = IsNumbered ? 0 : IsLoud ? Metrics.Connections.RiskPointGap : Metrics.Connections.PointGap;
        foreach ((int index, string point) in Points.Index())
        {
            Label mark = Line(IsNumbered ? string.Create(CultureInfo.CurrentCulture, $"{index + 1}.") : IsLoud ? "•" : "·");
            if (IsLoud)
            {
                // Its text begins where the heading's does, which has a mark of its own before it.
                mark.WidthRequest = Metrics.Connections.LineMarkSize;
                mark.HorizontalTextAlignment = TextAlignment.Center;
            }

            if (IsNumbered)
            {
                // One is narrower than two: the steps begin under each other.
                mark.WidthRequest = Metrics.Connections.StepNumberWidth;
                mark.HorizontalTextAlignment = TextAlignment.End;
            }
            else
            {
                AutomationProperties.SetIsInAccessibleTree(mark, false);
            }

            Label text = Line(point);
            text.LineBreakMode = LineBreakMode.CharacterWrap;
            text.StyleClass = [ControlClasses.NoHyphens];
            Grid row = new() { ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)], ColumnSpacing = IsNumbered ? Metrics.Connections.StepNumberGap : Metrics.Connections.LineMarkGap };
            row.Add(mark);
            row.Add(text, 1);
            Add(row);
        }
    }

    private Label Line(string words)
    {
        Label line = new() { Text = words, TextType = TextType.Text };
        line.SetDynamicResource(StyleProperty, IsNumbered ? TextStyles.StepWrap : IsLoud ? TextStyles.SaidWrap : TextStyles.CaptionLoose);
        line.SetDynamicResource(Label.TextColorProperty, IsNumbered || IsLoud ? "Color.TextPrimary" : "Color.TextSecondary");
        return line;
    }
}
