using System.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Terminal;

/// <summary>
/// One tab of the drawer (WsTerminal): its command's mark, the command, and the lock of a command an agent ran. While the pointer is on the tab its × is in
/// the lock's place (as the designer has it since 2026-12-27). The strip is one keyboard stop, where Delete closes the shown tab.
/// </summary>
public sealed class TerminalTabView : ContentView
{
    private readonly ContentButton _tab = new() { Variant = ButtonVariant.Segment };
    private readonly ContentButton _close = new() { Variant = ButtonVariant.Segment, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Opacity = 0 };
    private readonly Border _face;
    private readonly StatusMark _mark = new() { VerticalOptions = LayoutOptions.Center, GlyphSize = Metrics.Terminal.TabMark };
    private readonly Label _label = new() { VerticalOptions = LayoutOptions.Center };
    private readonly Path _lock = Drawn(IconPaths.Lock, Metrics.Terminal.TabLock, Metrics.Terminal.TabLockStroke);
    private TerminalTab? _shown;
    private readonly Action? _closeShown;
    private bool _lookQueued;

    /// <param name="acceptsClose">Whether a press on the × counts: not at once after the tabs moved under the pointer (AC-19).</param>
    /// <param name="closeShown">The × came in the lock's place: a press on its way was meant for the lock.</param>
    public TerminalTabView(Func<bool> acceptsClose, Action? closeShown = null)
    {
        ArgumentNullException.ThrowIfNull(acceptsClose);
        _closeShown = closeShown;
        _label.SetDynamicResource(StyleProperty, TextStyles.Mono12);
        _label.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        _face = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Terminal.TabRadius },
            HeightRequest = Metrics.Terminal.BarControlHeight,
            Padding = Metrics.Terminal.TabPadding,
            Content = new HorizontalStackLayout { Spacing = Metrics.Terminal.TabGap, Children = { _mark, _label, _lock } },
        };
        _tab.Content = _face;
        _close.Content = new Grid
        {
            WidthRequest = Metrics.Terminal.TabCloseHit,
            HeightRequest = Metrics.Terminal.TabCloseHit,
            Children = { Drawn(IconPaths.Cross, Metrics.Terminal.TabMark, Metrics.Terminal.TabMarkStroke, LayoutOptions.Center) },
        };

        // The × is centred on the lock.
        _close.Margin = new Microsoft.Maui.Thickness(0, 0, Metrics.Terminal.TabPadding.Right - ((Metrics.Terminal.TabCloseHit - Metrics.Terminal.TabLock) / 2), 0);
        _close.AcceptsPointerPress = () => _close.Opacity > 0 && acceptsClose();
        _tab.PropertyChanged += OnPointer;
        _close.PropertyChanged += OnPointer;
        Content = new Grid { Children = { _tab, _close } };
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        _shown?.PropertyChanged -= OnTabChanged;
        _shown = BindingContext as TerminalTab;
        if (_shown is not { } tab)
        {
            return;
        }

        tab.PropertyChanged += OnTabChanged;
        _tab.Command = tab.SelectCommand;
        _close.Command = tab.CloseCommand;
        _label.Text = tab.Label;
        Tooltip.SetText(_tab, TerminalSentences.Tooltip(tab.Command));
        SemanticProperties.SetDescription(_close, tab.CloseName);
        DesignId.SetId(_tab, $"button:{tab.Label}");
        DesignId.SetId(_close, $"button:Close {tab.Label}");
        ShowRun(tab);
        ShowSelected(tab);
    }

    private static Path Drawn(string data, double size, double stroke, LayoutOptions? place = null)
    {
        Path path = new() { VerticalOptions = LayoutOptions.Center, HorizontalOptions = place ?? LayoutOptions.Start, InputTransparent = true };
        Icon.SetSize(path, size);
        Icon.SetStrokeWidth(path, stroke);
        Icon.SetData(path, data);
        path.SetDynamicResource(Shape.StrokeProperty, "Color.TitleInk");
        AutomationProperties.SetIsInAccessibleTree(path, false);
        return path;
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not TerminalTab tab || !ReferenceEquals(tab, _shown))
        {
            return;
        }

        if (args.PropertyName == nameof(TerminalTab.IsSelected))
        {
            ShowSelected(tab);
        }
        else if (args.PropertyName == nameof(TerminalTab.Mark))
        {
            ShowRun(tab);
        }
    }

    private void ShowRun(TerminalTab tab)
    {
        _mark.Kind = tab.Mark;
        SemanticProperties.SetDescription(_tab, tab.AccessibleName);
    }

    // Always a role: a value taken from a resource stays when the resource is taken away.
    private void ShowSelected(TerminalTab tab) => _face.SetDynamicResource(BackgroundColorProperty, tab.IsSelected ? "Color.SurfaceRaised" : "Color.TermBgClear");

    // The × shows at once and goes a moment after the pointer: on its way from the tab to the × it is on neither for a turn, and a × that went and came
    // back then would refuse the press it was reached for.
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
        _lock.Opacity = on ? 0 : 1;
        if (on)
        {
            _closeShown?.Invoke();
        }
    }
}
