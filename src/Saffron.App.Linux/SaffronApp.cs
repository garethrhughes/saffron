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
    private const string PlatformName = "linux-gtk4";

    private readonly IServiceProvider _services;
    private readonly ILogger<SaffronApp> _logger;
    private readonly long _started = Stopwatch.GetTimestamp();
    private readonly string _version;
    private Window? _window;

    public SaffronApp(IServiceProvider services, ILogger<SaffronApp> logger, LaunchOptions options)
    {
        _services = services;
        _logger = logger;
        Palette = options.Theme is { } name ? Themes.Find(name) ?? Themes.Default : Themes.Default;

        Themes.Apply(Resources, Palette);
        TextStyles.AddTo(Resources, TextRendering.Gtk4Pango);
        Saffron.UI.Controls.EditorTextReplacement.GoesThroughEmpty = true; // an editor's text replaced in place loops (Platform.Linux README)

        _version = typeof(SaffronApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        AppLog.Started(_logger, _version, PlatformName, Palette.Name);
    }

    /// <summary>The theme this launch shows. The picker and the saved setting arrive with slice 9.</summary>
    public SaffronPalette Palette { get; }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        if (_window is not null)
        {
            return PresentInsteadOfOpening();
        }

        ShellPage page = _services.GetRequiredService<ShellPage>();
        ShellViewModel shellModel = _services.GetRequiredService<ShellViewModel>();
        shellModel.AppVersion = _version;
        Window window = new(page)
        {
            Title = shellModel.WindowTitle,
            Width = Metrics.Window.DesignWidth,
            Height = Metrics.Window.DesignHeight,
        };

        // Item 7: the open thread's title, a page's name, or "Saffron" alone.
        shellModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ShellViewModel.WindowTitle))
            {
                window.Title = shellModel.WindowTitle;
            }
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
        _window = window;
        return window;
    }

    /// <summary>
    /// The app was activated again from outside (a second launch of Saffron itself never gets this far). The
    /// backend insists on a window for every activation, so it is given an empty one that closes as soon as
    /// it exists, and the real window is asked to come forward. Nothing else is built: one window, one engine.
    /// </summary>
    private Window PresentInsteadOfOpening()
    {
        Window extra = new(new ContentPage()) { Width = 1, Height = 1 };
        extra.Created += (_, _) =>
        {
            CloseWindow(extra);
            _services.GetRequiredService<Gtk4Shell>().Present();
        };
        return extra;
    }
}
