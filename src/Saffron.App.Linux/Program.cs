using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using Saffron.Platform.Startup;

namespace Saffron.App.Linux;

public sealed class Program : GtkMauiApplication
{
    private const int UsageExitCode = 2;

    private static LaunchOptions _options = new();

    public static int Main(string[] args)
    {
        if (LaunchOptions.Parse(args, out string? error) is not { } options)
        {
            // The one place a console write is right: the process is refusing to start and there is no window.
            Console.Error.WriteLine(error);
            Console.Error.WriteLine(LaunchOptions.Usage);
            return UsageExitCode;
        }

        _options = options;

        // GTK's own argument parser rejects options it does not know, so it is given none.
        new Program().Run([]);
        return 0;
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp(_options);
}
