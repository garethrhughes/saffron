using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Core.Diagnostics;
using Saffron.UI.Design;
using Saffron.UI.Shell;

namespace Saffron.App;

/// <summary>The MAUI application: resources, then the one window with its one page (ADR 0003).</summary>
public sealed class SaffronApp : Application
{
    private const string WindowTitle = "Saffron";

    private readonly IServiceProvider _services;
    private readonly ILogger<SaffronApp> _logger;
    private readonly long _started = Stopwatch.GetTimestamp();

    public SaffronApp(IServiceProvider services, ILogger<SaffronApp> logger)
    {
        _services = services;
        _logger = logger;

        Themes.Apply(Resources, Themes.Default);
        TextStyles.AddTo(Resources, TextRendering.Standard);

        string version = typeof(SaffronApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        string platform = OperatingSystem.IsMacCatalyst() ? "maccatalyst" : "windows";
        AppLog.Started(_logger, version, platform, Themes.Default.Name);
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        Window window = new(_services.GetRequiredService<ShellPage>())
        {
            Title = WindowTitle,
            Width = Metrics.Window.DesignWidth,
            Height = Metrics.Window.DesignHeight,
        };

        window.Destroying += (_, _) => AppLog.Stopping(_logger);
        long elapsedMilliseconds = (long)Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
        AppLog.WindowCreated(_logger, elapsedMilliseconds);
        return window;
    }
}
