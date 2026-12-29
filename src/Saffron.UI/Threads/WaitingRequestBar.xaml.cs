using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>The bar of the request that waits (feature 0050, AC-6a). It has one button, and no key on it allows or denies.</summary>
public sealed partial class WaitingRequestBar : ContentView
{
    private ThreadViewModel? _thread;
    private bool _byKey;

    public WaitingRequestBar()
    {
        InitializeComponent();

        // Held since something else had it, Enter is no press on this.
        ShowIt.AcceptsKeyPress = () => _thread?.Keyboard.IsRepeat != true;
        ShowIt.KeyboardPressBegan += (_, _) => _byKey = true;
        ShowIt.KeyboardPressRefused += (_, _) => _byKey = false;
        ShowIt.Clicked += (_, _) =>
        {
            bool byKey = _byKey;
            _byKey = false;
            if (byKey)
            {
                // Hidden with the keyboard on it, the platform gives that to the window's next button, and Enter still held presses it.
                KeyboardFocus.LeaveInPlatform?.Invoke();
                KeyTaken?.Invoke();
            }

            _thread?.ShowRequest(byKey);
        };
        ShowIt.SizeChanged += (_, _) => FitTitle();
    }

    /// <summary>Show it was pressed by key, before the whole window goes back: the keyboard is the card's from here, and goes nowhere else first (AC-6a).</summary>
    public event Action? KeyTaken;

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_thread is not null)
        {
            _thread.PropertyChanged -= OnThreadChanged;
        }

        _thread = BindingContext as ThreadViewModel;
        if (_thread is not null)
        {
            _thread.PropertyChanged += OnThreadChanged;
        }

        ShowRequest();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        FitTitle();
    }

    private void OnThreadChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ThreadViewModel.WaitingRequest))
        {
            ShowRequest();
        }
    }

    // The last one stays drawn while the bar goes: a text gone first would be seen as a jump.
    private void ShowRequest()
    {
        if (_thread?.WaitingRequest is not { } request)
        {
            return;
        }

        TitleLabel.Text = request.Title;
        LineLabel.SetDynamicResource(StyleProperty, request.IsLiteral ? TextStyles.Mono12 : TextStyles.Caption);
        LineLabel.Text = request.Line;
    }

    // A long title gives way before Show it does; XAML can't say that of a column.
    private void FitTitle()
    {
        double room = Width - Metrics.ChangesWindow.BarPadding.HorizontalThickness - Metrics.ChangesWindow.Diamond - Metrics.ChangesWindow.DiamondMargin.HorizontalThickness
            - ShowIt.Width - (3 * Metrics.ChangesWindow.BarGap);
        if (ShowIt.Width > 0 && room > 0 && TitleLabel.MaximumWidthRequest != room)
        {
            TitleLabel.MaximumWidthRequest = room;
        }
    }
}
