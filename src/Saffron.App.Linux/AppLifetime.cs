using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Dispatching;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Input;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Logging;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;

namespace Saffron.App.Linux;

/// <summary>
/// Starts the engine when the window is created and stops it when the app ends. The services behind
/// Saffron.Contracts are resolved only after the engine has answered Ready: before that, and after any
/// other answer, a call to one would throw.
/// </summary>
public sealed partial class AppLifetime(IServiceProvider services, ShellViewModel shell, IAppPaths paths, ILogger<AppLifetime> logger)
{
    private const string LogFolder = "logs";

    /// <summary>How long a quit waits for the engine to pause its threads and flush (the brief's 8 s for a pause, and a margin).</summary>
    private static readonly TimeSpan StopPatience = TimeSpan.FromSeconds(10);

    private AppSession? _session;

    /// <summary>Call once, on the UI thread, with the window's dispatcher. The engine starts off that thread.</summary>
    public void Start(IDispatcher dispatcher)
    {
        if (_session is not null)
        {
            return;
        }

        IUiDispatcher ui = new MauiUiDispatcher(dispatcher);
        WrapDispatcher(ref ui);
        Subscription.Faulted = exception => StreamFailed(logger, exception.GetType().Name);
        Saffron.Platform.Linux.Processes.CoreFileLimit.Report(Program.CoreFileLimitSet, logger);
        if (services.GetService<IEngineHost>() is not { } host)
        {
            // A head built without an engine (before the engine workstream lands) can only say so.
            NoEngine(logger);
            shell.ShowStartupError(new EngineStart(EngineStartOutcome.StorageUnavailable, Path.Combine(paths.DataDirectory, LogFolder)));
            return;
        }

        _session = new AppSession(host, ui, shell, () => Compose(ui));
        _ = StartAsync(_session, ui);
    }

    /// <summary>Blocks until the engine has stopped, or the patience runs out. Called by <see cref="Program"/> as the process ends.</summary>
    public void Stop()
    {
        if (_session is not { } session)
        {
            return;
        }

        _session = null;
        try
        {
            if (session.StopAsync(CancellationToken.None).Wait(StopPatience))
            {
                Stopped(logger);
            }
            else
            {
                StopTimedOut(logger);
            }
        }
        catch (AggregateException exception)
        {
            StopFailed(logger, exception.InnerException?.GetType().Name ?? exception.GetType().Name);
        }
    }

    private async Task StartAsync(AppSession session, IUiDispatcher ui)
    {
        try
        {
            await session.StartAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // An engine that threw instead of answering is an engine that did not start.
            StartFailed(logger, exception.GetType().Name);
            ui.Post(() => shell.ShowStartupError(new EngineStart(EngineStartOutcome.StorageUnavailable, Path.Combine(paths.DataDirectory, LogFolder))));
        }
    }

    /// <summary>A build with the fidelity hooks times each post to the UI thread (feature 0005, V2d-16); no other build wraps it.</summary>
    static partial void WrapDispatcher(ref IUiDispatcher ui);

    private SessionViewModels Compose(IUiDispatcher ui)
    {
        ProviderDirectory providers = new(services.GetRequiredService<IProviderSettings>(), ui);

        // The window's drawn tooltips (DQ-92): set before any page is built.
        Tooltip.Presenter = new TooltipPresenter(TimeProvider.System, ui, services.GetRequiredService<IKeyboardService>());
        DialogPresenter dialogs = new(services.GetRequiredService<IKeyboardService>());
        ThreadServices threads = new(
            services.GetRequiredService<IThreadService>(),
            ui,
            services.GetRequiredService<IKeyboardService>(),
            providers,
            TimeProvider.System,
            shell.OpenProviders,
            services.GetRequiredService<IChangesService>(),
            dialogs,
            services.GetRequiredService<IThreadStages>(),
            services.GetRequiredService<IThreadFiles>())
        {
            OpenConnections = shell.OpenConnections,
            Commits = services.GetRequiredService<Saffron.Contracts.Commits.ICommitService>(),
            CommitDrafts = services.GetRequiredService<Saffron.Contracts.Commits.ICommitMessageDrafts>(),
            ReviewRules = services.GetRequiredService<Saffron.Contracts.Commits.IReviewRules>(),
            PullRequests = services.GetService<Saffron.Contracts.Commits.IPullRequestService>(),
            Clipboard = services.GetRequiredService<IClipboardWriter>(),
            PrimarySelection = services.GetService<IPrimarySelection>(),
            Failed = type => ThreadViewLog.Failed(logger, type),
            DraftNotStarted = (thread, code) => ThreadViewLog.DraftNotStarted(logger, thread.Value, code),
            Markdown = new Saffron.Core.Text.MarkdownWriter(),
            WindowSizes = services.GetRequiredService<IWindowSizes>(),
            LinkOpener = services.GetRequiredService<IReplyLinkOpener>(),
            Presence = services.GetService<IUserPresence>(),
            Shells = services.GetService<IUserShells>(),
            ShellScreens = services.GetService<IShellScreens>(),
        };
        dialogs.Selecting = threads.Selecting;
        if (threads.Shells is { } shells && services.GetService<Saffron.Platform.Linux.Windowing.Gtk4WindowChrome>() is { } chrome)
        {
            chrome.MayClose = new QuitQuestion(shells, services.GetService<IDesktopSession>(), dialogs, ui, TimeProvider.System, chrome.Close).MayClose;
        }

        WorkspaceViewModel workspace = new(services.GetRequiredService<IWorkspaceService>(), threads, services.GetRequiredService<IFolderPicker>())
        {
            Clipboard = services.GetRequiredService<IClipboardWriter>(),
        };
        return new SessionViewModels(
            providers,
            workspace,
            new SettingsViewModel(
                providers,
                new GitLineViewModel(services.GetRequiredService<IProviderSettings>(), ui, TimeProvider.System),
                new SandboxSettingsViewModel(
                    services.GetService<Saffron.Contracts.Sandbox.IRegistrySettings>() is { } registries ? new RegistryAccessViewModel(registries, ui) : null,
                    services.GetService<Saffron.Contracts.Sandbox.IToolchainSettings>() is { } toolchains ? new ToolchainFoldersViewModel(toolchains, ui) : null),
                services.GetService<IRunSettings>() is { } running ? new GeneralSettingsViewModel(running, ui) : null,
                services.GetService<Saffron.Contracts.Connections.IConnectionSettings>() is { } connections
                    ? new ConnectionsViewModel(new ConnectionsServices(connections, services.GetRequiredService<Saffron.Contracts.Connections.IProjectConnections>(), threads.Threads, threads.Dialogs, threads.Keyboard, ui, services.GetService<IFileOpener>())
                    {
                        Import = services.GetService<Saffron.Contracts.Connections.IConnectionImport>(),
                        FileChooser = services.GetRequiredService<IFolderPicker>() as IFileChooser,
                        SignIn = services.GetService<Saffron.Contracts.Connections.IConnectionSignIn>(),
                        Clipboard = services.GetRequiredService<IClipboardWriter>(),
                    })
                    : null,
                services.GetService<IProjectSettings>() is { } projects
                    ? new ProjectsSettingsViewModel(new ProjectsServices(
                        projects, threads.ReviewRules!, workspace, (project, stop) => threads.Threads.ListAgentsAsync(new ProjectSource(project), stop), threads.Dialogs, ui))
                    : null,
                threads.Dialogs));
    }

    [LoggerMessage(EventId = 2100, Level = LogLevel.Error, Message = "No engine is registered in this build; showing the start-up error")]
    private static partial void NoEngine(ILogger logger);

    [LoggerMessage(EventId = 2101, Level = LogLevel.Error, Message = "The engine failed to start: {Reason}")]
    private static partial void StartFailed(ILogger logger, string reason);

    [LoggerMessage(EventId = 2104, Level = LogLevel.Information, Message = "The engine stopped")]
    private static partial void Stopped(ILogger logger);

    [LoggerMessage(EventId = 2105, Level = LogLevel.Error, Message = "A service stream ended with {Reason}; what it fed is no longer updated")]
    private static partial void StreamFailed(ILogger logger, string reason);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Warning, Message = "The engine did not stop in time")]
    private static partial void StopTimedOut(ILogger logger);

    [LoggerMessage(EventId = 2103, Level = LogLevel.Error, Message = "The engine failed while stopping: {Reason}")]
    private static partial void StopFailed(ILogger logger, string reason);
}
