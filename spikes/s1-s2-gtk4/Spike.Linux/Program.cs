using System.Diagnostics;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

namespace Spike.Linux;

public class Program : GtkMauiApplication
{
    public static readonly long MainTimestamp = Stopwatch.GetTimestamp();
    public static readonly DateTime MainWallClock = DateTime.Now;

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public static void Main(string[] args)
    {
        _ = MainTimestamp;
        var app = new Program();
        app.Run(args);
    }
}
