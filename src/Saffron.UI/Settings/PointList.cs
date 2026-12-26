using System.Globalization;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

/// <summary>One fact on each line, after a dot, or after its number where the lines are steps (DQ-315, DQ-353, DQ-373, DQ-374).</summary>
public sealed class PointList : VerticalStackLayout
{
    public static readonly BindableProperty PointsProperty =
        BindableProperty.Create(nameof(Points), typeof(IReadOnlyList<string>), typeof(PointList), Array.Empty<string>(), propertyChanged: (list, _, _) => ((PointList)list).Rebuild());

    public static readonly BindableProperty IsNumberedProperty =
        BindableProperty.Create(nameof(IsNumbered), typeof(bool), typeof(PointList), false, propertyChanged: (list, _, _) => ((PointList)list).Rebuild());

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

    private void Rebuild()
    {
        Clear();
        Spacing = IsNumbered ? 0 : Metrics.Connections.PointGap;
        foreach ((int index, string point) in Points.Index())
        {
            Label mark = Line(IsNumbered ? string.Create(CultureInfo.CurrentCulture, $"{index + 1}.") : "·");
            if (!IsNumbered)
            {
                AutomationProperties.SetIsInAccessibleTree(mark, false);
            }

            Label text = Line(point);
            text.LineBreakMode = LineBreakMode.CharacterWrap;
            text.StyleClass = [ControlClasses.NoHyphens];
            Grid row = new() { ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)], ColumnSpacing = Metrics.Connections.LineMarkGap };
            row.Add(mark);
            row.Add(text, 1);
            Add(row);
        }
    }

    private Label Line(string words)
    {
        Label line = new() { Text = words, TextType = TextType.Text };
        line.SetDynamicResource(StyleProperty, IsNumbered ? TextStyles.StepWrap : TextStyles.CaptionLoose);
        line.SetDynamicResource(Label.TextColorProperty, IsNumbered ? "Color.TextPrimary" : "Color.TextSecondary");
        return line;
    }
}
