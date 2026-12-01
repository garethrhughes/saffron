using System.ComponentModel;
using Microsoft.Maui.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

public sealed partial class ThreadView : ContentView
{
    private ThreadViewModel? _thread;

    public ThreadView()
    {
        InitializeComponent();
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
    }
}
