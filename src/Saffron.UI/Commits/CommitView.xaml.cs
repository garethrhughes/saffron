using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Design;

namespace Saffron.UI.Commits;

public sealed partial class CommitView : ContentView
{
    public CommitView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// One of the panel's text boxes has the keyboard: the message, the rule or the report's folder. A text box is not a keyboard stop,
    /// so the thread asks here too when it decides whether focus was inside the panel (reviewer of stream B, accessibility).
    /// </summary>
    public bool HasFocusedInput => MessageEditor.IsFocused || RuleEditor.IsFocused || ReportFolderEntry.IsFocused;

    /// <summary>The close button of the panel over the thread (DQ-91), at the header's right. Its binding context is its owner's.</summary>
    public View? CloseButton
    {
        get => HeaderEnd.Count > 1 ? (View)HeaderEnd[1] : null;
        set
        {
            while (HeaderEnd.Count > 1)
            {
                HeaderEnd.RemoveAt(1);
            }

            if (value is not null)
            {
                HeaderEnd.Add(value);
            }
        }
    }
}

/// <summary>
/// One of WsDone's three switches, drawn off: surface-raised with the thumb at the left, at half strength (DQ-216). Publishing is
/// slice 5b's, so it is not a control yet and takes no focus; the screen reader reads it as off, and why.
/// </summary>
public sealed class OffSwitch : Border
{
    public OffSwitch()
    {
        StrokeThickness = 0;
        WidthRequest = Metrics.CommitPanel.SwitchWidth;
        HeightRequest = Metrics.CommitPanel.SwitchHeight;
        Padding = Metrics.CommitPanel.SwitchPadding;
        Opacity = Metrics.CommitPanel.OffOpacity;
        StrokeShape = new RoundRectangle { CornerRadius = Metrics.CommitPanel.SwitchRadius };
        SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
        Border thumb = new()
        {
            StrokeThickness = 0,
            WidthRequest = Metrics.CommitPanel.SwitchThumb,
            HeightRequest = Metrics.CommitPanel.SwitchThumb,
            HorizontalOptions = LayoutOptions.Start,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.CommitPanel.SwitchThumbRadius },
        };
        thumb.SetDynamicResource(BackgroundColorProperty, "Color.SwitchThumb");
        Content = thumb;
        AutomationProperties.SetIsInAccessibleTree(this, true);
        SemanticProperties.SetDescription(this, "Off. " + CommitSentences.ComesLater);
    }
}
