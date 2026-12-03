using Foundation;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace Saffron.App;

/// <summary>The UIKit application delegate MAUI requires on Mac Catalyst.</summary>
[Register("AppDelegate")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "UIKit's application delegate, named as UIKit and MAUI name it.")]
public class AppDelegate : MauiUIApplicationDelegate
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
