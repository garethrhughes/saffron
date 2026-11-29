using Microsoft.Maui.Controls;

namespace Spike.UI;

public partial class ShellPage : ContentPage
{
    public ShellPage()
    {
        BindingContext = new ShellViewModel();
        InitializeComponent();
    }
}
