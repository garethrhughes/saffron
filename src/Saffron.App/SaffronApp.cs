using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Input;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;

namespace Saffron.App;

/// <summary>The MAUI application: resources, then the one window with its one page (ADR 0003).</summary>
public sealed class SaffronApp : Application
{
    private const string WindowTitle = Saffron.Contracts.Hosting.AppIdentity.DisplayName;

    private readonly IServiceProvider _services;
    private readonly ILogger<SaffronApp> _logger;
    private readonly long _started = Stopwatch.GetTimestamp();

    public SaffronApp(IServiceProvider services, ILogger<SaffronApp> logger)
    {
        _services = services;
        _logger = logger;

        Themes.Apply(Resources, Themes.Default);
        TextStyles.AddTo(Resources, TextRendering.Standard);
        if (OperatingSystem.IsMacCatalyst())
        {
            IgnoreSafeArea(Resources);
        }

        string version = typeof(SaffronApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        string platform = OperatingSystem.IsMacCatalyst() ? "maccatalyst" : "windows";
        AppLog.Started(_logger, version, platform, Themes.Default.Name);
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        ShellPage page = _services.GetRequiredService<ShellPage>();
        Window window = new(page)
        {
            Title = WindowTitle,
            Width = Metrics.Window.DesignWidth,
            Height = Metrics.Window.DesignHeight,
            MinimumWidth = Metrics.MinimumWindow.Width,
            MinimumHeight = Metrics.MinimumWindow.Height,
        };

        // macOS: the app's own 44px top bar is the title bar (design README, "Top bar"). A hidden MAUI title bar
        // gives the page the title-bar region; the system still draws the traffic lights over its leading inset.
        if (OperatingSystem.IsMacCatalyst())
        {
            window.TitleBar = new TitleBar { IsVisible = false };

            // MAUI keeps a page, and every layout in it, out of the top safe area by default, which on Catalyst is
            // the title-bar strip: the top bar has to run to the window's top edge, under the traffic lights.
            page.SafeAreaEdges = SafeAreaEdges.None;
        }

        AppSession? session = StartEngine(page);
        window.Destroying += (_, _) =>
        {
            AppLog.Stopping(_logger);

            // For now (slice 9) the engine is asked to stop and the window does not wait for it.
            _ = session?.StopAsync(CancellationToken.None);
        };
        long elapsedMilliseconds = (long)Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
        AppLog.WindowCreated(_logger, elapsedMilliseconds);
        return window;
    }

    /// <summary>
    /// Mac Catalyst: no layout insets itself by the safe area (the title-bar strip); the window has no notch or home
    /// indicator to avoid. One implicit style per base type that carries SafeAreaEdges, applied to derived types.
    /// </summary>
    private static void IgnoreSafeArea(ResourceDictionary resources)
    {
        (Type Type, BindableProperty Property)[] targets =
        [
            (typeof(Layout), Layout.SafeAreaEdgesProperty),
            (typeof(ContentView), ContentView.SafeAreaEdgesProperty),
            (typeof(Border), Border.SafeAreaEdgesProperty),
            (typeof(ScrollView), ScrollView.SafeAreaEdgesProperty),
        ];
        foreach ((Type type, BindableProperty property) in targets)
        {
            resources.Add(new Style(type)
            {
                ApplyToDerivedTypes = true,
                Setters = { new Setter { Property = property, Value = SafeAreaEdges.None } },
            });
        }
    }

    /// <summary>
    /// Starts the engine off the UI thread; its services are resolved only once it has answered Ready.
    /// Run on a Mac (feature 0051), without tests: the Linux head's AppLifetime is the tested form.
    /// </summary>
    private AppSession? StartEngine(ShellPage page)
    {
        if (_services.GetService<IEngineHost>() is not { } host || page.BindingContext is not ShellViewModel shell)
        {
            return null;
        }

        MauiUiDispatcher ui = new(page.Dispatcher);
        AppSession session = new(host, ui, shell, () =>
        {
            ProviderDirectory providers = new(_services.GetRequiredService<IProviderSettings>(), ui);
            ThreadServices threads = new(
                _services.GetRequiredService<IThreadService>(),
                ui,
                _services.GetRequiredService<IKeyboardService>(),
                providers,
                TimeProvider.System,
                shell.OpenProviders,
                _services.GetRequiredService<IChangesService>(),
                new DialogPresenter(_services.GetRequiredService<IKeyboardService>()),
                _services.GetRequiredService<IThreadStages>(),
                _services.GetRequiredService<IThreadFiles>())
            {
                OpenConnections = shell.OpenConnections,
                Commits = _services.GetRequiredService<Saffron.Contracts.Commits.ICommitService>(),
                CommitDrafts = _services.GetRequiredService<Saffron.Contracts.Commits.ICommitMessageDrafts>(),
                ReviewRules = _services.GetRequiredService<Saffron.Contracts.Commits.IReviewRules>(),
            };
            threads.Dialogs.Selecting = threads.Selecting;
            return new SessionViewModels(providers, new WorkspaceViewModel(_services.GetRequiredService<IWorkspaceService>(), threads, _services.GetRequiredService<IFolderPicker>()), new SettingsViewModel(providers, dialogs: threads.Dialogs));
        });
        _ = session.StartAsync(CancellationToken.None);
        return session;
    }
}
