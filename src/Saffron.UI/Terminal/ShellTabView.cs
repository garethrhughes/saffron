using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Terminal;

/// <summary>A shell's tab (WsTerminal): "Shell 1" alone, with no mark and no lock. While the pointer is on it its × is in the space at its right (PLACEHOLDER: the frame draws none).</summary>
public sealed class ShellTabView : ContentView
{
    private readonly ContentButton _tab = new() { Variant = ButtonVariant.Segment };
    private readonly ContentButton _close = new() { Variant = ButtonVariant.Segment, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Opacity = 0 };
    private readonly Border _face;
    private readonly Label _label = new() { VerticalOptions = LayoutOptions.Center };
    private readonly Action? _closeShown;
    private ShellTabItem? _shown;
    private bool _lookQueued;

    /// <param name="acceptsClose">Whether a press on the × counts: not at once after the tabs moved under the pointer.</param>
    /// <param name="closeShown">The × came: a press on its way was meant for the tab.</param>
    public ShellTabView(Func<bool> acceptsClose, Action? closeShown = null)
    {
        ArgumentNullException.ThrowIfNull(acceptsClose);
        _closeShown = closeShown;
        _label.SetDynamicResource(StyleProperty, TextStyles.Mono12);
        _label.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        _face = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = Metrics.Terminal.TabRadius }, Padding = Metrics.Terminal.TabPadding, Content = _label };
        _tab.Content = _face;

        Path cross = new() { VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, InputTransparent = true };
        Icon.SetSize(cross, Metrics.Terminal.ShellTabClose);
        Icon.SetStrokeWidth(cross, Metrics.Terminal.TabMarkStroke);
        Icon.SetData(cross, IconPaths.Cross);
        cross.SetDynamicResource(Shape.StrokeProperty, "Color.TitleInk");
        AutomationProperties.SetIsInAccessibleTree(cross, false);
        _close.Content = new Grid { WidthRequest = Metrics.Terminal.ShellTabCloseHit, HeightRequest = Metrics.Terminal.ShellTabCloseHit, Children = { cross } };
        _close.AcceptsPointerPress = () => _close.Opacity > 0 && acceptsClose();
        _tab.PropertyChanged += OnPointer;
        _close.PropertyChanged += OnPointer;
        Content = new Grid { Children = { _tab, _close } };
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        _shown?.PropertyChanged -= OnTabChanged;
        _shown = BindingContext as ShellTabItem;
        if (_shown is not { } tab)
        {
            return;
        }

        tab.PropertyChanged += OnTabChanged;
        _tab.Command = tab.SelectCommand;
        _close.Command = tab.CloseCommand;
        _label.Text = tab.Label;
        SemanticProperties.SetDescription(_close, tab.CloseName);
        DesignId.SetId(_tab, $"button:{tab.Label}");
        DesignId.SetId(_close, $"button:Close {tab.Label}");
        Show(tab);
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is ShellTabItem tab && ReferenceEquals(tab, _shown))
        {
            Show(tab);
        }
    }

    private void Show(ShellTabItem tab)
    {
        _face.SetDynamicResource(BackgroundColorProperty, tab.IsSelected ? "Color.SurfaceRaised" : "Color.TermBgClear");
        _label.SetDynamicResource(Label.TextColorProperty, tab.Tab.IsRunning ? "Color.TitleInk" : "Color.TextSecondary");
        SemanticProperties.SetDescription(_tab, tab.AccessibleName);
    }

    // As a command's tab: the × goes a moment after the pointer, which is on neither for a turn on its way from one to the other.
    private void OnPointer(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ContentButton.PointerState))
        {
            return;
        }

        if (IsUnderPointer)
        {
            ShowClose(true);
        }
        else if (!_lookQueued)
        {
            _lookQueued = true;
            Dispatcher.DispatchDelayed(Metrics.Terminal.TabCloseLinger, () =>
            {
                _lookQueued = false;
                ShowClose(IsUnderPointer);
            });
        }
    }

    private bool IsUnderPointer => _tab.PointerState != ButtonPointerState.Rest || _close.PointerState != ButtonPointerState.Rest;

    private void ShowClose(bool on)
    {
        if (on == _close.Opacity > 0)
        {
            return;
        }

        _close.Opacity = on ? 1 : 0;
        if (on)
        {
            _closeShown?.Invoke();
        }
    }
}
