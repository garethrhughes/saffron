using Microsoft.Maui.Controls;

namespace Saffron.UI.Shell;

public sealed partial class ShellPage : ContentPage
{
    public ShellPage(ShellViewModel viewModel)
    {
        BindingContext = viewModel;
        InitializeComponent();
    }
}
