using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Startup;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Shell;

namespace Saffron.App.Linux;

/// <summary>The MAUI application: resources, then the one window with its one page (ADR 0003).</summary>
public sealed class SaffronApp : Application
{
    private const string WindowTitle = "Saffron";
    private const string PlatformName = "linux-gtk4";

    private readonly IServiceProvider _services;
    private readonly ILogger<SaffronApp> _logger;
    private readonly long _started = Stopwatch.GetTimestamp();

    public SaffronApp(IServiceProvider services, ILogger<SaffronApp> logger, LaunchOptions options)
    {
        _services = services;
        _logger = logger;
        Palette = options.Theme is { } name ? Themes.Find(name) ?? Themes.Default : Themes.Default;

        Themes.Apply(Resources, Palette);
        TextStyles.AddTo(Resources, TextRendering.Gtk4Pango);

        string version = typeof(SaffronApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        AppLog.Started(_logger, version, PlatformName, Palette.Name);
    }

    /// <summary>The theme this launch shows. The picker and the saved setting arrive with slice 9.</summary>
    public SaffronPalette Palette { get; }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        ShellPage page = _services.GetRequiredService<ShellPage>();
        Window window = new(page)
        {
            Title = WindowTitle,
            Width = Metrics.Window.DesignWidth,
            Height = Metrics.Window.DesignHeight,
        };

        // The engine starts now, off this thread, so it is under way before the first frame is drawn.
        _services.GetRequiredService<AppLifetime>().Start(page.Dispatcher);

        Gtk4Shell shell = _services.GetRequiredService<Gtk4Shell>();
        window.Created += (_, _) => shell.Attach(page, Palette);
        window.MinimumWidth = Metrics.MinimumWindow.Width;
        window.MinimumHeight = Metrics.MinimumWindow.Height;
        window.Destroying += (_, _) => AppLog.Stopping(_logger);
        long elapsedMilliseconds = (long)Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
        AppLog.WindowCreated(_logger, elapsedMilliseconds);
        return window;
    }
}
