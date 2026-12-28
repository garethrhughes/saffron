using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Terminal;

/// <summary>"Jump to the end" (TerminalDrawer, "Scrolled back"; DQ-399): a pill over the text's last line, at its right, in a command's tab and in the user's shell alike. Its words are Saffron's, always the same.</summary>
public static class JumpToEndButton
{
    public static ContentButton Create()
    {
        Path arrow = new() { VerticalOptions = LayoutOptions.Center, InputTransparent = true };
        Icon.SetSize(arrow, Metrics.Terminal.JumpIcon);
        Icon.SetStrokeWidth(arrow, Metrics.Terminal.JumpStroke);
        Icon.SetData(arrow, IconPaths.ToEnd);
        arrow.SetDynamicResource(Shape.StrokeProperty, "Color.TitleInk");
        AutomationProperties.SetIsInAccessibleTree(arrow, false);
        Label words = new() { Text = TerminalSentences.JumpToEnd, VerticalOptions = LayoutOptions.Center };
        words.SetDynamicResource(VisualElement.StyleProperty, TextStyles.CaptionMedium);
        words.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Border face = new()
        {
            StrokeThickness = Metrics.Terminal.Border,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.FullyRounded },
            Padding = Metrics.Terminal.JumpPadding,
            Content = new HorizontalStackLayout { Spacing = Metrics.Terminal.JumpGap, Children = { arrow, words } },
        };
        face.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        ContentButton button = new()
        {
            Variant = ButtonVariant.RaisedPill,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            Margin = Metrics.Terminal.JumpMargin,
            Content = face,
        };
        SemanticProperties.SetDescription(button, TerminalSentences.JumpToEnd);
        DesignId.SetId(button, "button:Jump to the end");
        return button;
    }
}
