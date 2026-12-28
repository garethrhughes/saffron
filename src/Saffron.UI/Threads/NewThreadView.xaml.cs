using System.ComponentModel;
using Microsoft.Maui.Controls;

namespace Saffron.UI.Threads;

public sealed partial class NewThreadView : ContentView
{
    private NewThreadViewModel? _form;

    public NewThreadView()
    {
        InitializeComponent();
    }

    public bool FocusMessageBox() => ComposerPart.FocusInput();

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_form is not null)
        {
            _form.PropertyChanged -= OnFormChanged;
            _form.Composer.PropertyChanged -= OnComposerChanged;
            _form.Composer.PermissionListEscaped -= OnPermissionListEscaped;
            _form.MenuClosed -= OnMenuClosed;
        }

        _form = BindingContext as NewThreadViewModel;
        if (_form is not null)
        {
            _form.PropertyChanged += OnFormChanged;
            _form.Composer.PropertyChanged += OnComposerChanged;
            _form.Composer.PermissionListEscaped += OnPermissionListEscaped;
            _form.MenuClosed += OnMenuClosed;
        }
    }

    // The popover opens upward from the chip whose list it is (DQ-61).
    private void OnFormChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(NewThreadViewModel.OpenMenu) && ChipOf(_form?.OpenMenu) is { } chip)
        {
            MenuPopover.Anchor = chip;
        }
    }

    private void OnComposerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ComposerViewModel.IsAllowanceListOpen) && _form?.Composer.IsAllowanceListOpen == true && PermissionChip is { } chip)
        {
            AllowancePopover.Anchor = chip;
        }
    }

    private void OnPermissionListEscaped() => PermissionChip?.Focus();

    private Controls.ContentButton? PermissionChip => ComposerPart.ChipButton(Saffron.Contracts.Threads.ComposerChipIds.Permissions);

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
        ChipMenu.Agent => ComposerPart.ChipButton(Saffron.Contracts.Threads.ComposerChipIds.Agent),
        _ => null,
    };
}
