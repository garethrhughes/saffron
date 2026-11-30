using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace Saffron.App.WinUI;

/// <summary>The WinUI entry point MAUI requires on Windows.</summary>
public partial class App : MauiWinUIApplication
{
    public App()
    {
        InitializeComponent();
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
