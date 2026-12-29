using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Hosting;
using Saffron.App.Composition;
using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Input;
using Saffron.Platform;
using Saffron.Platform.Files;
using Saffron.Platform.Input;
using Saffron.Platform.Logging;
using Saffron.Platform.Startup;
using Saffron.Platform.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Shell;

namespace Saffron.App;

/// <summary>
/// The Windows and Mac Catalyst composition root. Types are registered explicitly: no assembly scanning
/// (proposal 0001, section 6). Slice 0 gives these platforms the shared shell with no platform work:
/// the operating system draws the window frame and buttons, there is no key hook, text styles carry no
/// correction, and buttons activate by tap. Their own pass is slice 9.
/// </summary>
public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // Until native button handlers exist here, a tap on a button's content activates it.
        ContentButton.ActivatesOnTap = true;

        MauiAppBuilder builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<SaffronApp>()
            .ConfigureFonts(fonts =>
            {
                foreach (FontFace face in Fonts.All)
                {
                    fonts.AddFont(face.FileName, face.Alias);
                }
            });

        AppPaths paths = AppPaths.ForThisMachine();
        builder.Logging.AddSaffronFileLogging(new LoggingOptions(), paths);

        KeyCapStyle keyCaps = OperatingSystem.IsMacCatalyst() ? KeyCapStyle.AppleSymbols : KeyCapStyle.Words;
        builder.Services.AddSingleton(new LaunchOptions());
        builder.Services.AddSingleton<IAppPaths>(paths);
        // macOS draws its traffic lights over the top bar's leading edge (SaffronApp hides the title bar).
        double leadingInset = OperatingSystem.IsMacCatalyst() ? Metrics.TopBar.MacWindowControlsClearance : 0;
        SystemWindowChrome chrome = new(leadingInset);
        builder.Services.AddSingleton(chrome);
        builder.Services.AddSingleton<IWindowChrome>(chrome);
        builder.Services.AddSingleton<IKeyboardService>(new PassiveKeyboardService(keyCaps));
        builder.Services.AddSingleton<IFolderPicker, UnavailableFolderPicker>();
        builder.Services.AddSingleton<ShellViewModel>();
        builder.Services.AddSingleton<ShellPage>();

        // The engine is the composition here too (slice 1). Until this head's own pass (slice 9) its secret
        // store is the stub that fails closed, so the app starts and says it cannot keep a token.
        builder.Services.AddSaffronEngine(paths);

        return builder.Build();
    }
}
