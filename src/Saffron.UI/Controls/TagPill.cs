using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>A word of Saffron's about what stands before it, New, Changed or gone, in a pill (ConnectionsTrust, DQ-331). It is there only while it has a word.</summary>
public sealed class TagPill : ContentView
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(TagPill), string.Empty, propertyChanged: (pill, _, _) => ((TagPill)pill).Show());

    /// <summary>In the quieter ink: it says that there is nothing new.</summary>
    public static readonly BindableProperty IsQuietProperty = BindableProperty.Create(nameof(IsQuiet), typeof(bool), typeof(TagPill), false, propertyChanged: (pill, _, _) => ((TagPill)pill).Show());

    private readonly Label _word = new() { TextType = TextType.Text };

    public TagPill()
    {
        _word.SetDynamicResource(StyleProperty, TextStyles.Hint);
        Border pill = new()
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Connections.TagRadius },
            Padding = Metrics.Connections.TagPadding,
            Content = _word,
        };
        pill.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
        Content = pill;
        VerticalOptions = LayoutOptions.Center;
        Show();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsQuiet
    {
        get => (bool)GetValue(IsQuietProperty);
        set => SetValue(IsQuietProperty, value);
    }

    private void Show()
    {
        _word.Text = Text;
        _word.SetDynamicResource(Label.TextColorProperty, IsQuiet ? "Color.TextSecondary" : "Color.Warn");
        IsVisible = Text.Length > 0;
    }
}
