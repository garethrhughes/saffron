using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

public sealed partial class NewThreadView : ContentView
{
    private NewThreadViewModel? _form;

    public NewThreadView()
    {
        InitializeComponent();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_form is not null)
        {
            _form.PropertyChanged -= OnFormChanged;
            _form.MenuClosed -= OnMenuClosed;
        }

        _form = BindingContext as NewThreadViewModel;
        if (_form is not null)
        {
            _form.PropertyChanged += OnFormChanged;
            _form.MenuClosed += OnMenuClosed;
        }
    }

    // The list opens under the chip it belongs to: its left edge is the chip's, inside the row's padding.
    private void OnFormChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(NewThreadViewModel.OpenMenu) || ChipOf(_form?.OpenMenu) is not { } chip)
        {
            return;
        }

        Menu.Margin = new Thickness(UnderRow.Padding.Left + chip.X, Metrics.ChipMenu.GapUnderChip - Metrics.Composer.NewThreadOuterGap, 0, 0);
    }

    // Escape gives focus back to the chip whose list it closed (feature 0004, section 9.5).
    private void OnMenuClosed(ChipMenu menu, bool byKeyboard)
    {
        if (byKeyboard)
        {
            ChipOf(menu)?.Focus();
        }
    }

    private Controls.ContentButton? ChipOf(ChipMenu? menu) => menu switch
    {
        ChipMenu.Project => ProjectChip,
        ChipMenu.Location => LocationChip,
        ChipMenu.Base => BaseChip,
        _ => null,
    };
}
