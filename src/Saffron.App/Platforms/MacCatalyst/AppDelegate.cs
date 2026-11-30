using Foundation;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace Saffron.App;

/// <summary>The UIKit application delegate MAUI requires on Mac Catalyst.</summary>
[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
