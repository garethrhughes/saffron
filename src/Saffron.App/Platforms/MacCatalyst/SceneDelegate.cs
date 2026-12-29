using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Saffron.Platform.Windowing;

namespace Saffron.App;

/// <summary>
/// The UIKit scene delegate named in Info.plist's scene manifest. The Mac Catalyst 27 SDK requires the scene
/// lifecycle (MT7199); MAUI's own delegate creates the one window. Program.Main keeps it from being trimmed.
/// </summary>
[Register("SceneDelegate")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "UIKit's scene delegate, named as UIKit and MAUI name it.")]
public class SceneDelegate : MauiUISceneDelegate
{
    public override void WillConnect(UIKit.UIScene scene, UIKit.UISceneSession session, UIKit.UISceneConnectionOptions connectionOptions)
    {
        base.WillConnect(scene, session, connectionOptions);

        // The AppKit window exists once the scene has connected: place the traffic lights in the top bar then.
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
            MacTrafficLights.Place(
                Saffron.UI.Design.Metrics.TopBar.Height, Saffron.UI.Design.Metrics.TopBar.MacWindowControlsLeft,
                IPlatformApplication.Current!.Services.GetRequiredService<SystemWindowChrome>().SetFullScreen));
    }
}
