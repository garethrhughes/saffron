using System.ComponentModel;
using Microsoft.Maui.Controls;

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
        }

        _thread = BindingContext as ThreadViewModel;
        if (_thread is not null)
        {
            _thread.PropertyChanged += OnThreadChanged;
            Delete.IsVisible = !_thread.IsConfirmingDelete;
        }
    }

    // The Delete button gives way to the question; XAML has no "not" without a converter.
    private void OnThreadChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ThreadViewModel.IsConfirmingDelete) && _thread is not null)
        {
            Delete.IsVisible = !_thread.IsConfirmingDelete;
        }
    }
}
