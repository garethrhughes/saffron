using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

public sealed partial class ThreadView : ContentView
{
    private ThreadViewModel? _thread;

    public ThreadView()
    {
        InitializeComponent();
        ChangesPanel.LeaveRequested += () => Composer.FocusInput();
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
            Delete.IsVisible = !_thread.IsConfirmingDelete;
        }

        ShowChangesPanel();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        ShowChangesPanel();
    }

    // The panel's column is the frame's 420 wherever the thread column keeps its minimum beside it, and 300 at the
    // minimum window (feature 0005, section 10.5; DQ-71). XAML cannot say that, nor a column that is 0 while hidden.
    private void ShowChangesPanel()
    {
        bool open = _thread is { IsChangesOpen: true };
        if (!open && ChangesPanel.IsVisible && ChangesPanel.HasKeyboardFocus)
        {
            // Closed from inside it (Ctrl+D): focus goes where it was before it came into the panel, the composer (X2d-C4).
            Composer.FocusInput();
        }

        double width = open && Width > 0 ? Metrics.DiffPanel.WidthFor(Width) : 0;
        if (ChangesColumn.Width.Value != width)
        {
            ChangesColumn.Width = new GridLength(width);
        }

        ChangesPanel.IsVisible = open;
    }

    // "The agent is waiting for you", once when the approval card appears. The card itself never takes focus (D-19).
    private static void OnAnnounced(string text) => ScreenReader.Announce(text);

    // The Delete button gives way to the question; XAML has no "not" without a converter. Focus goes to Cancel, so the
    // focus GTK would otherwise move on to the next button never rests on "Delete thread and worktree" (feature 0004, 9.5).
    private void OnThreadChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ThreadViewModel.IsConfirmingDelete) && _thread is not null)
        {
            bool confirming = _thread.IsConfirmingDelete;
            if (confirming)
            {
                CancelDelete.Focus();
            }

            Delete.IsVisible = !confirming;
        }

        if (args.PropertyName == nameof(ThreadViewModel.IsChangesOpen))
        {
            ShowChangesPanel();
        }
    }
}
