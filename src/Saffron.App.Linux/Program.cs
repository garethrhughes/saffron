using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Saffron.Platform.Startup;

namespace Saffron.App.Linux;

public sealed class Program : GtkMauiApplication
{
    private const int UsageExitCode = 2;

    private static LaunchOptions _options = new();
    private static MauiApp? _app;

    public static int Main(string[] args)
    {
        if (LaunchOptions.Parse(args, out string? error) is not { } options)
        {
            // The one place a console write is right: the process is refusing to start and there is no window.
            Console.Error.WriteLine(error);
            Console.Error.WriteLine(LaunchOptions.Usage);
            return UsageExitCode;
        }

        if (options.FidelityFixture is { } fixture && !MauiProgram.IsKnownFixture(fixture))
        {
            Console.Error.WriteLine($"There is no fixture called {fixture} in this build.");
            return UsageExitCode;
        }

        _options = options;

        // GTK takes a window's class and (for a window that is not a GtkApplicationWindow) its Wayland app id
        // from the program name. Under `dotnet Saffron.dll` that would be "dotnet". Naming the program after
        // the application id is what lets a desktop find the desktop entry, and so the icon, for the window.
        // (GirCore resolves the native GLib only after its module is initialised; the backend does that later.)
        Program app = new();
        GLib.Module.Initialize();
        GLib.Functions.SetPrgname(app.ApplicationId);

        // GTK's own argument parser rejects options it does not know, so it is given none.
        app.Run([]);

        // The window has closed: working threads are paused and the store is flushed before the process ends.
        _app?.Services.GetService<AppLifetime>()?.Stop();
        return 0;
    }

    /// <summary>
    /// The backend would otherwise write <c>~/.local/share/applications/&lt;application id&gt;.desktop</c> on every
    /// launch, pointing at whichever build ran last and at an icon by absolute path. Saffron never writes into
    /// the user's desktop configuration by itself: a package carries its own desktop entry, and a build run
    /// from <c>bin/</c> gets one from <c>scripts/dev/install-desktop-entry.sh</c> when the developer asks.
    /// </summary>
    protected override bool CreateDesktopEntry => false;

    protected override MauiApp CreateMauiApp() => _app = MauiProgram.CreateMauiApp(_options);
}
