using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

public sealed partial class ThreadView : ContentView
{
    private readonly PanelViewSwitch _changesSwitch = new();
    private ThreadViewModel? _thread;

    public ThreadView()
    {
        InitializeComponent();
        ChangesPanel.ViewSwitch = _changesSwitch;
        ChangesPanel.LeaveRequested += () => Composer.FocusInput();
        EventsPanel.LeaveRequested += () => Composer.FocusInput();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_thread is not null)
        {
            _thread.PropertyChanged -= OnThreadChanged;
            _thread.Announced -= OnAnnounced;
        }

        _thread = BindingContext as ThreadViewModel;
        if (_thread is not null)
        {
            _thread.PropertyChanged += OnThreadChanged;
            _thread.Announced += OnAnnounced;
        }

        // The switch sits inside the Changes panel, whose content is the thread's Changes, but it is the thread's.
        _changesSwitch.BindingContext = _thread;
        ShowPanel();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        ShowPanel();
    }

    // The panel's column is the frame's 420 wherever the thread column keeps its minimum beside it, and 300 at the
    // minimum window (feature 0005, section 10.5; DQ-71). XAML cannot say that, nor a column that is 0 while hidden.
    private void ShowPanel()
    {
        bool changes = _thread is { IsChangesOpen: true };
        bool events = _thread is { IsEventsOpen: true };
        bool focusInside = (ChangesPanel.IsVisible && ChangesPanel.HasKeyboardFocus) || (EventsPanel.IsVisible && EventsPanel.HasKeyboardFocus);
        if (focusInside && ((ChangesPanel.IsVisible && !changes) || (EventsPanel.IsVisible && !events)))
        {
            // Closed or switched from inside it (the chord): focus goes where it was before it came into the panel, the composer (X2c-C4).
            Composer.FocusInput();
        }

        bool open = changes || events;
        double width = open && Width > 0 ? Metrics.DiffPanel.WidthFor(Width) : 0;
        if (PanelColumn.Width.Value != width)
        {
            PanelColumn.Width = new GridLength(width);
        }

        ChangesPanel.IsVisible = changes;
        EventsPanel.IsVisible = events;
    }

    // "The agent is waiting for you", once when the approval card appears. The card itself never takes focus (D-19).
    private static void OnAnnounced(string text) => ScreenReader.Announce(text);

    private void OnThreadChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ThreadViewModel.IsChangesOpen) or nameof(ThreadViewModel.IsEventsOpen))
        {
            ShowPanel();
        }
        else if (args.PropertyName == nameof(ThreadViewModel.IsMoreMenuOpen) && _thread is not null)
        {
            // Focus goes into the menu when it opens, and back to the ⋯ button when it closes.
            Dispatcher.Dispatch(() =>
            {
                if (_thread is null)
                {
                    return;
                }

                if (_thread.IsMoreMenuOpen)
                {
                    MoreMenu.FocusFirst();
                }
                else
                {
                    MoreButton.Focus();
                }
            });
        }
    }
}
