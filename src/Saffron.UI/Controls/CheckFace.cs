using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// A checkbox as a dialog draws it (AgentsSheet, DQ-87), for a page: a 16 px box, its words, and a line under them. It is the face of a <see cref="ContentButton"/>
/// of the variant <see cref="ButtonVariant.FileRow"/>, which has the keyboard and says whether it is on.
/// </summary>
public sealed class CheckFace : ContentView
{
    public static readonly BindableProperty IsOnProperty = BindableProperty.Create(nameof(IsOn), typeof(bool), typeof(CheckFace), false, propertyChanged: (face, _, _) => ((CheckFace)face).Show());

    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(CheckFace), string.Empty, propertyChanged: (face, _, now) => ((CheckFace)face)._words.Text = (string?)now ?? string.Empty);

    public static readonly BindableProperty DetailProperty = BindableProperty.Create(nameof(Detail), typeof(string), typeof(CheckFace), string.Empty, propertyChanged: (face, _, now) => ((CheckFace)face).ShowDetail((string?)now ?? string.Empty));

    /// <summary>The box alone, at the left of what it is for, with the edge the connections' frames draw (ConnectionsTrust, DQ-377).</summary>
    public static readonly BindableProperty IsAloneProperty = BindableProperty.Create(nameof(IsAlone), typeof(bool), typeof(CheckFace), false, propertyChanged: (face, _, _) => ((CheckFace)face).Show());

    private readonly Microsoft.Maui.Controls.Shapes.Path _tick = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Border _box;
    private readonly Label _words = LabelOf(TextStyles.BodyWrap, "Color.TitleInk");
    private readonly Label _detail = LabelOf(TextStyles.CaptionWrap, "Color.TitleInk");
    private readonly Grid _face;
    private readonly VerticalStackLayout _text = new() { Spacing = Metrics.ImportDialog.CheckLineGap };

    public CheckFace()
    {
        Icon.SetData(_tick, IconPaths.Check);
        Icon.SetSize(_tick, Metrics.ImportDialog.CheckTick);
        Icon.SetStrokeWidth(_tick, Metrics.ImportDialog.CheckTickStroke);
        _tick.SetDynamicResource(Shape.StrokeProperty, "Color.PrimaryFg");
        AutomationProperties.SetIsInAccessibleTree(_tick, false);
        _box = new Border
        {
            WidthRequest = Metrics.ImportDialog.CheckBox,
            HeightRequest = Metrics.ImportDialog.CheckBox,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.ImportDialog.CheckRadius },
            VerticalOptions = LayoutOptions.Start,
            Margin = Metrics.ImportDialog.CheckBoxMargin,
            Content = _tick,
        };
        _box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        AutomationProperties.SetIsInAccessibleTree(_box, false);
        _detail.IsVisible = false;
        _text.Add(_words);
        _text.Add(_detail);
        _face = new Grid { ColumnSpacing = Metrics.ImportDialog.CheckGap, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)] };
        _face.Add(_box, 0, 0);
        _face.Add(_text, 1, 0);
        Content = _face;
        Show();
    }

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    public bool IsAlone
    {
        get => (bool)GetValue(IsAloneProperty);
        set => SetValue(IsAloneProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>What it means, under its words; nothing is drawn for an empty one.</summary>
    public string Detail
    {
        get => (string)GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    // The words can be from outside.
    private static Label LabelOf(string style, string ink)
    {
        Label label = new() { StyleClass = ["no-hyphens"] };
        label.SetDynamicResource(StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, ink);
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        label.TextType = TextType.Text;
        return label;
    }

    private void Show()
    {
        _tick.IsVisible = IsOn;
        _text.IsVisible = !IsAlone;
        _face.ColumnSpacing = IsAlone ? 0 : Metrics.ImportDialog.CheckGap;
        _box.StrokeThickness = IsOn ? 0 : IsAlone ? Metrics.Connections.LineTickEdge : Metrics.ImportDialog.CheckEdge;
        _box.SetDynamicResource(Border.StrokeProperty, IsAlone ? "Color.TextSecondary" : "Color.BorderColor");
        _box.SetDynamicResource(BackgroundColorProperty, IsOn ? "Color.Primary" : "Color.PanelBg");
    }

    private void ShowDetail(string text)
    {
        _detail.Text = text;
        _detail.IsVisible = text.Length > 0;
    }
}
