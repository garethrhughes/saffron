using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Design;
using Saffron.UI.Threads;

namespace Saffron.UI.Controls;

/// <summary>
/// Formatted and Source, at the right of a Markdown file's title (feature 0050, AC-11; DQ-544): the look and the one stop in the Tab order of the Changes panel's scope group.
/// Left and Right choose, and Space or Enter turns it; the dialog has those keys.
/// </summary>
internal sealed class FileSwitch : Border
{
    public const string SwitchId = "div:file switch";

    private readonly (ContentButton Button, Border Face, Label Words, bool IsFormatted)[] _sides;

    /// <param name="choose">Told what is chosen; null: only the source can be shown, and the switch is dimmed.</param>
    public FileSwitch(Action<bool>? choose)
    {
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = Metrics.DiffPanel.ScopeRadius };
        Padding = Metrics.DiffPanel.ScopePadding;
        VerticalOptions = LayoutOptions.Center;
        SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
        DesignId.SetId(this, SwitchId);
        AutomationProperties.SetIsInAccessibleTree(this, true);
        _sides = [Side(FileViewSentences.Formatted, isFormatted: true, choose), Side(FileViewSentences.Source, isFormatted: false, choose)];
        Content = new HorizontalStackLayout { Spacing = Metrics.DiffPanel.ScopeGap, Children = { _sides[0].Button, _sides[1].Button } };
        if (choose is null)
        {
            IsEnabled = false;
            Opacity = Metrics.DiffPanel.DisabledOpacity;
        }
        else
        {
            // It comes with a dialog, so it takes the keyboard as such a part does: the stops a head finds by itself are those of its first page.
            KeyboardStop.SetIsRead(this, true);
            KeyboardStop.SetRingOutside(this, true);
            KeyboardStop.SetKeys(this, static _ => false);
        }

        Show(isFormatted: false);
    }

    public void Show(bool isFormatted)
    {
        SemanticProperties.SetDescription(this, FileViewSentences.SwitchName(isFormatted));
        foreach ((ContentButton button, Border face, Label words, bool isThat) in _sides)
        {
            bool isChosen = isThat == isFormatted;
            SemanticProperties.SetDescription(button, Changes.ChangesSentences.ScopeName(words.Text, isChosen));
            words.SetDynamicResource(StyleProperty, isChosen ? TextStyles.CaptionMedium : TextStyles.Caption);

            // The other has the group's own colour, not none: GTK's backend keeps the last colour of a border whose colour is taken away.
            face.SetDynamicResource(BackgroundColorProperty, isChosen ? "Color.Surface" : "Color.SurfaceRaised");
        }
    }

    private static (ContentButton Button, Border Face, Label Words, bool IsFormatted) Side(string text, bool isFormatted, Action<bool>? choose)
    {
        Label words = new() { Text = text };
        words.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Border face = new() { StrokeThickness = 0, Padding = Metrics.DiffPanel.ScopeButtonPadding, StrokeShape = new RoundRectangle { CornerRadius = Metrics.DiffPanel.ScopeButtonRadius }, Content = words };
        ContentButton button = new() { Variant = ButtonVariant.Segment, Content = face, IsEnabled = choose is not null };
        button.Clicked += (_, _) => choose?.Invoke(isFormatted);
        DesignId.SetId(button, "button:" + text);
        return (button, face, words, isFormatted);
    }
}
