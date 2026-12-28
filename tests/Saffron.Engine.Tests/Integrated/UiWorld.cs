using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// The window's view models on the real engine, composed and started as the Linux head does (AppLifetime): the engine of a
/// <see cref="QueueWorld"/>, a UI thread the test stands in for, and no view. Nothing here is a fake of what the engine sends.
/// </summary>
internal sealed class UiWorld : IAsyncDisposable
{
    private AppSession? _session;
    private ProviderDirectory? _providers;

    public QueueWorld World { get; } = new();

    public TestDispatcher Ui { get; } = new();

    public ShellViewModel Shell { get; private set; } = null!;

    public WorkspaceViewModel Workspace => Shell.Workspace!;

    /// <summary>What the sentences name the provider by, as its card came from the engine.</summary>
    public ProviderWords Words => _providers!.Words;

    public AllThreadsViewModel AllThreads => Workspace.AllThreads;

    /// <summary>Starts the engine and shows the window, as opening Saffron does.</summary>
    public async Task OpenAsync()
    {
        TestKeyboard keyboard = new();
        Shell = Ui.Run(() => new ShellViewModel(new Chrome(), keyboard));
        ShellViewModel shell = Shell;
        _session = new AppSession(new Host(World), Ui, shell, () => Compose(shell, keyboard));
        await _session.StartAsync(QueueWorld.Token);
        await Ui.Until(() => shell.Workspace is { } workspace && (workspace.Current is not null || workspace.IsAllThreads));
    }

    /// <summary>Quits as closing the window does: on the UI thread the window lets go, then the engine stops (issue #73).</summary>
    public async Task QuitAsync()
    {
        if (_session is { } session)
        {
            _session = null;
            await Ui.RunAsync(() => session.StopAsync(CancellationToken.None));
            await World.Fixture.CloseAsync();
        }
    }

    public void Press(RailDestination destination) => Ui.Post(() =>
    {
        RailItem item = Shell.Destinations.Concat(Shell.BottomDestinations).Single(candidate => candidate.Destination == destination);
        item.SelectCommand.Execute(item);
    });

    /// <summary>Presses Workspace in the rail until All threads is on screen with its rows: once in the Workspace, twice from elsewhere.</summary>
    public async Task ShowAllThreadsAsync()
    {
        if (!Ui.Run(() => Shell.ShowsWorkspace))
        {
            Press(RailDestination.Workspace);
        }

        if (!Ui.Run(() => Workspace.IsAllThreads))
        {
            Press(RailDestination.Workspace);
        }

        await Ui.Until(() => Workspace.IsAllThreads && AllThreads.IsShown && AllThreads.Rows.Count > 0);
    }

    /// <summary>The row of <paramref name="thread"/> as All threads draws it now; null when it is not in the list.</summary>
    public AllThreadsThread? Row(ThreadId thread) => AllThreads.Rows.Rows.OfType<AllThreadsThread>().FirstOrDefault(row => row.Id == thread);

    /// <summary>The list as it reads: each heading's group, then its threads' titles.</summary>
    public string List() => string.Join(", ", AllThreads.Rows.Rows.Select(line => line is AllThreadsHeading heading ? heading.Group + ":" : ((AllThreadsThread)line).Title));

    /// <summary>Types <paramref name="text"/> in the Scratchpad's form and sends it; the thread that opens is returned once it is on screen.</summary>
    public async Task<ThreadViewModel> SendNewAsync(string text)
    {
        await Ui.RunAsync(() => Workspace.NewScratchpadThreadAsync());
        await Ui.Until(() => Workspace.Current is NewThreadViewModel form && form.Composer.IsComposerEnabled);
        await Ui.RunAsync(() =>
        {
            ComposerViewModel composer = ((NewThreadViewModel)Workspace.Current!).Composer;
            composer.Text = text;
            return composer.SubmitCommand.ExecuteAsync(null);
        });
        await Ui.Until(() => Workspace.OpenThread is { } open && open.Title == text);
        return Ui.Run(() => Workspace.OpenThread!);
    }

    public async ValueTask DisposeAsync()
    {
        await QuitAsync();
        await World.DisposeAsync();
    }

    private SessionViewModels Compose(ShellViewModel shell, TestKeyboard keyboard)
    {
        Core.Hosting.SaffronEngine engine = World.Fixture.Engine;
        ProviderDirectory providers = _providers = new ProviderDirectory(engine.Providers, Ui);
        ThreadServices threads = new(
            engine.Threads, Ui, keyboard, providers, TimeProvider.System, shell.OpenProviders, engine.Changes, new DialogPresenter(keyboard), engine.Stages, engine.Files)
        {
            OpenConnections = shell.OpenConnections,
            Commits = engine.Commits,
            CommitDrafts = engine.CommitDrafts,
            ReviewRules = engine.ReviewRules,
            PullRequests = engine.PullRequests,
        };
        return new SessionViewModels(
            providers, new WorkspaceViewModel(engine.Workspace, threads, new TestFolderPicker()), new SettingsViewModel(
                providers, general: new GeneralSettingsViewModel(engine.RunSettings, Ui),
                connections: new ConnectionsViewModel(new ConnectionsServices(engine.Connections, engine.ProjectConnections, engine.Threads, threads.Dialogs, keyboard, Ui) { Import = engine.ConnectionImport, FileChooser = new TestFolderPicker(), SignIn = engine.ConnectionSignIn }), dialogs: threads.Dialogs));
    }

    /// <summary>The engine is made as the world starts it, with the pass every start makes over.</summary>
    private sealed class Host(QueueWorld world) : IEngineHost
    {
        public async Task<EngineStart> StartAsync(CancellationToken cancellationToken)
        {
            await world.StartAsync();
            return new EngineStart(EngineStartOutcome.Ready, world.Fixture.LogDirectory);
        }

        public Task StopAsync(CancellationToken cancellationToken) => world.Fixture.Engine.StopAsync(cancellationToken);
    }

    private sealed class Chrome : IWindowChrome
    {
        public bool DrawsWindowControls => true;

        public void Minimise()
        {
        }

        public void ToggleMaximise()
        {
        }

        public void Close()
        {
        }
    }
}
