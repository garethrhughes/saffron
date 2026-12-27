using System.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Commits;

public sealed partial class CommitView : ContentView, IRuleMenuHost
{
    private CommitViewModel? _panel;

    public CommitView()
    {
        InitializeComponent();
        foreach (RefusalView refusal in new[] { MergeKept, ReadFailed, Refused })
        {
            refusal.WhyButton.Clicked += (_, _) => _panel?.AllowDrafts();
        }
    }

    /// <summary>A push started: the keyboard moves to Cancel, which takes the primary button's place (review of stream C, minor 10).</summary>
    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_panel is not null)
        {
            _panel.CancelPushFocusRequested -= FocusCancelPush;
            _panel.MessageTyped -= ShowMessageBox;
            _panel.PropertyChanged -= OnPanelChanged;
        }

        _panel = BindingContext as CommitViewModel;
        if (_panel is not null)
        {
            _panel.CancelPushFocusRequested += FocusCancelPush;
            _panel.MessageTyped += ShowMessageBox;
            _panel.PropertyChanged += OnPanelChanged;
            CommitButton.AcceptsPointerPress = PushButton.AcceptsPointerPress = OpenPullRequestButton.AcceptsPointerPress = _panel.AcceptsPrimaryPress;
            Refused.ActionButton.AcceptsPointerPress = _panel.AcceptsPrimaryPress;
            Refused.ActionButton.AcceptsKeyPress = _panel.AcceptsRefusalKey;
            Refused.ActionButton.FocusGiven = _panel.RefusalFocusGiven;
        }
    }

    /// <summary>
    /// Change opened the rule's rows: they come into view whole, as at the smallest window they would open under the fold. So does a refusal, when the strips scroll.
    /// </summary>
    private void OnPanelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CommitViewModel.RuleEditor) && _panel is { IsEditingRule: true } panel)
        {
            Body.Bring((panel.ShowsRuleOverSwitches ? RuleOverSwitches : RuleUnderSwitches).Editor, Metrics.RuleEditor.Gap);
        }

        if (args.PropertyName == nameof(CommitViewModel.ShowsRefusals) && _panel is { ShowsRefusals: true })
        {
            Strips.Bring(Refusals);
        }
    }

    /// <summary>The rule's list of agents opens under the button that asked for it.</summary>
    public void PlaceRuleMenu(VisualElement beside) => RuleMenu.Anchor = beside;

    private void FocusCancelPush() => CancelPushButton.Focus();

    /// <summary>The message box lost the keyboard: the pull request's title and body are drafted from what was typed (review of stream C).</summary>
    private void OnMessageUnfocused(object? sender, FocusEventArgs e) => _panel?.MessageBoxLeft();

    /// <summary>
    /// The message is typed in: its box is brought into view whole. GTK does so as a box takes the keyboard, but not when a strip that came since has pushed it out: at the
    /// smallest window what was typed went where nobody saw it (0047 round B, code review Major 3).
    /// </summary>
    private void ShowMessageBox() => Body.Show(MessageBox, Metrics.CommitPanel.MessageGap);

    /// <summary>The pull request's title or body took the keyboard: drafted from the typed message first, if it has not been.</summary>
    private void OnPullRequestEditorFocused(object? sender, FocusEventArgs e) => _panel?.PullRequestEditorEntered();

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
/// The face of a working switch (feature 0035, AC-9; WsDone lines 132 to 134): 36 by 20, fully rounded, its 16 thumb inset 2. On:
/// the primary fill with the thumb at the right, as WsDone draws it; off: surface-raised with the thumb at the left, at full
/// strength. A switch that can't be used isn't drawn (DQ-244). It is the content of a <see cref="Controls.ContentButton"/>, which takes the press,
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
