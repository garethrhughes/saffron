using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Design;

namespace Saffron.UI.Commits;

public sealed partial class CommitView : ContentView
{
    private CommitViewModel? _panel;

    public CommitView()
    {
        InitializeComponent();
    }

    /// <summary>A push started: the keyboard moves to Cancel, which takes the primary button's place (review of stream C, minor 10).</summary>
    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_panel is not null)
        {
            _panel.CancelPushFocusRequested -= FocusCancelPush;
        }

        _panel = BindingContext as CommitViewModel;
        if (_panel is not null)
        {
            _panel.CancelPushFocusRequested += FocusCancelPush;
        }
    }

    private void FocusCancelPush() => CancelPushButton.Focus();

    /// <summary>The message box lost the keyboard: the pull request's title and body are drafted from what was typed (review of stream C).</summary>
    private void OnMessageUnfocused(object? sender, FocusEventArgs e) => _panel?.MessageBoxLeft();

    /// <summary>The pull request's title or body took the keyboard: drafted from the typed message first, if it has not been.</summary>
    private void OnPullRequestEditorFocused(object? sender, FocusEventArgs e) => _panel?.PullRequestEditorEntered();

    /// <summary>
    /// One of the panel's text boxes has the keyboard: the message, the rule or the report's folder. A text box is not a keyboard stop,
    /// so the thread asks here too when it decides whether focus was inside the panel (reviewer of stream B, accessibility).
    /// </summary>
    public bool HasFocusedInput => MessageEditor.IsFocused || RuleEditor.IsFocused || ReportFolderEntry.IsFocused
        || PullRequestTitleEntry.IsFocused || PullRequestBodyEditor.IsFocused;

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
/// One of WsDone's three switches, drawn off: surface-raised with the thumb at the left, at half strength (DQ-216). The pull
/// request's and the worktree's are slice 5c's, and the push switch is drawn so when the branch has nowhere to push (feature 0035,
/// DQ-244), so it is not a control and takes no focus; the screen reader reads it as off, and why.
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

/// <summary>
/// The face of a working switch (feature 0035, AC-9; WsDone lines 132 to 134): 34 by 20, fully rounded, its 16 thumb inset 2. On:
/// the primary fill with the thumb at the right, as WsDone draws it; off: surface-raised with the thumb at the left, at full
/// strength, unlike <see cref="OffSwitch"/>. It is the content of a <see cref="Controls.ContentButton"/>, which takes the press,
/// the keyboard and the focus ring.
/// </summary>
public sealed class SwitchFace : Border
{
    public static readonly BindableProperty IsOnProperty = BindableProperty.Create(
        nameof(IsOn), typeof(bool), typeof(SwitchFace), false, propertyChanged: (face, _, _) => ((SwitchFace)face).Show());

    private readonly Border _thumb;

    public SwitchFace()
    {
        StrokeThickness = 0;
        WidthRequest = Metrics.CommitPanel.SwitchWidth;
        HeightRequest = Metrics.CommitPanel.SwitchHeight;
        Padding = Metrics.CommitPanel.SwitchPadding;
        StrokeShape = new RoundRectangle { CornerRadius = Metrics.CommitPanel.SwitchRadius };
        InputTransparent = true;
        _thumb = new Border
        {
            StrokeThickness = 0,
            WidthRequest = Metrics.CommitPanel.SwitchThumb,
            HeightRequest = Metrics.CommitPanel.SwitchThumb,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.CommitPanel.SwitchThumbRadius },
        };
        _thumb.SetDynamicResource(BackgroundColorProperty, "Color.SwitchThumb");
        Content = _thumb;
        Show();
    }

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    private void Show()
    {
        SetDynamicResource(BackgroundColorProperty, IsOn ? "Color.Primary" : "Color.SurfaceRaised");
        _thumb.HorizontalOptions = IsOn ? LayoutOptions.End : LayoutOptions.Start;
    }
}
