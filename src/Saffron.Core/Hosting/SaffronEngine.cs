using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Notifications;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workspace;

namespace Saffron.Core.Hosting;

/// <param name="LogDirectory">Handed back on start, so a start-up error page can say where the log is.</param>
public sealed record EngineOptions(IAppPaths Paths, string LogDirectory)
{
    /// <summary>Takes the lock that keeps a second engine off the same data folder; null when it is held. Replaced only by tests, which need to let go of it the way a killed process does.</summary>
    public Func<IAppPaths, IDisposable?> AcquireLock { get; init; } = static paths => DataFolderLock.TryAcquire(paths.DataDirectory);

    /// <summary>The user's home folder, shown as <c>~</c> in the paths on the Providers card (feature 0002, section 2.6). Given by the head: Core reads no environment. Null shows paths whole.</summary>
    public string? HomeDirectory { get; init; }

    /// <summary>
    /// The in-app hub the runtime's bridge reaches (feature 0003, section 2.4). Given by the head. None: every run it would
    /// open is refused, so a turn with tools fails closed.
    /// </summary>
    public IBridgeHub? BridgeHub { get; init; }

    /// <summary>Facts about processes and the kills the process tree needs (section 2.5). None: nothing can be inspected or swept.</summary>
    public IProcessInspector? Processes { get; init; }

    /// <summary>The system notification for a thread that waits for the user (section 6.5). None: nothing is sent.</summary>
    public IUserNotifier? Notifier { get; init; }
}

/// <summary>The hub when the head gives none: every run is refused, so nothing is decided and a turn with tools fails closed.</summary>
internal sealed class RefusingBridgeHub : IBridgeHub
{
    public BridgeRun Open(Providers.RunId run, IBridgeHandler handler) => throw new InvalidOperationException("No bridge hub is available on this platform.");
}

/// <summary>No process can be inspected: every check that needs one refuses, and the sweep kills nothing.</summary>
internal sealed class NoProcessInspector : IProcessInspector
{
    public bool IsSupported => false;

    public string? BootId => null;

    public ProcessFacts? Read(int pid) => null;

    public Stream? OpenImage(int pid) => null;

    public IReadOnlyList<string>? MappedFiles(int pid) => null;

    public IReadOnlyList<string>? EnvironmentNames(int pid) => null;

    public IReadOnlyList<int> InSession(int sessionId, uint userId) => [];

    public IReadOnlyList<ProcessFacts> Descendants(int pid) => [];

    public void KillGroup(int groupId)
    {
    }

    public void Kill(int pid)
    {
    }
}

/// <summary>Sends nothing: the in-app card and diamond remain.</summary>
internal sealed class SilentNotifier : IUserNotifier
{
    public void NeedsYou(Contracts.Threads.ThreadId thread, string notificationId)
    {
    }

    public void Withdraw(string notificationId)
    {
    }
}

/// <summary>
/// The engine behind the four Saffron.Contracts services (feature brief 0001, section 2.1), built from a store,
/// one provider and a secret store. A head makes one, registers its four members, and calls
/// <see cref="StartAsync"/> before the first frame. Nothing here knows a window, a vendor or a keychain API.
/// </summary>
public sealed partial class SaffronEngine : IEngineHost, IAsyncDisposable
{
    private readonly EngineOptions _options;
    private readonly IThreadStore _store;
    private readonly EngineLifecycle _lifecycle = new();
    private readonly ProviderSettingsService _settings;
    private readonly ThreadEngine _threads;
    private readonly WorkspaceService _workspace;
    private readonly ILogger<SaffronEngine> _logger;
    private IDisposable? _lock;
    private int _started;
    private int _stopped;

    public SaffronEngine(EngineOptions options, IThreadStore store, IProvider provider, ISecretStore secrets, TimeProvider time, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(loggers);
        _options = options;
        _store = store;
        _logger = loggers.CreateLogger<SaffronEngine>();
        ISecretStore logged = new LoggingSecretStore(secrets, loggers.CreateLogger<LoggingSecretStore>());
        ThreadCatalog catalog = new();
        _settings = new ProviderSettingsService(provider, logged, store, _lifecycle, time, options.HomeDirectory, loggers.CreateLogger<ProviderSettingsService>());
        BlobStore blobs = new(options.Paths, loggers.CreateLogger<BlobStore>());
        _threads = new ThreadEngine(
            options.Paths, store, blobs, provider, logged, _settings, catalog, _lifecycle, time, options.BridgeHub ?? new RefusingBridgeHub(),
            options.Processes ?? new NoProcessInspector(), options.Notifier ?? new SilentNotifier(), loggers.CreateLogger<ThreadEngine>());
        _workspace = new WorkspaceService(store, catalog, _settings, _threads, _lifecycle, time);
    }

    public IThreadService Threads => _threads;

    public IWorkspaceService Workspace => _workspace;

    public IProviderSettings Providers => _settings;

    public async Task<EngineStart> StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The engine is started once.");
        }

        EngineStartOutcome outcome = await Task.Run(() => OpenAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        Started(_logger, outcome);
        return new EngineStart(outcome, _options.LogDirectory);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        if (_lifecycle.IsReady)
        {
            // Stopped first, so no call starts a turn after the running ones have been paused.
            _lifecycle.MarkStopped();
            await _threads.PauseAllAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            _threads.CompleteObservers();
            _workspace.Complete();
            _settings.Complete();
            await _store.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        await _store.DisposeAsync().ConfigureAwait(false);
        _lock?.Dispose();
        Stopped(_logger);
    }

    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None).ConfigureAwait(false);

    private async Task<EngineStartOutcome> OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            PrivateFiles.CreateDirectory(_options.Paths.DataDirectory);
            PrivateFiles.CreateDirectory(_options.Paths.ScratchRoot);
            PrivateFiles.CreateDirectory(_options.Paths.ProviderRoot);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            DataFolderUnavailable(_logger, failure.GetType().Name);
            return EngineStartOutcome.StorageUnavailable;
        }

        // Before the database is opened at all: a second engine on the same folder must not migrate it,
        // recover its threads or sweep its folders.
        _lock = _options.AcquireLock(_options.Paths);
        if (_lock is null)
        {
            return EngineStartOutcome.AlreadyRunning;
        }

        StoreOpenOutcome opened = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        EngineStartOutcome? refused = opened switch
        {
            StoreOpenOutcome.MigrationFailedAndRestored => EngineStartOutcome.MigrationFailedAndRestored,
            StoreOpenOutcome.DatabaseNewerThanApp => EngineStartOutcome.DatabaseNewerThanApp,
            StoreOpenOutcome.Unavailable => EngineStartOutcome.StorageUnavailable,
            _ => null,
        };
        if (refused is EngineStartOutcome outcome)
        {
            _lock.Dispose();
            _lock = null;
            return outcome;
        }

        _store.WriteFailed = _threads.OnStoreWriteFailed;
        await _settings.InitializeAsync(cancellationToken).ConfigureAwait(false);
        WorkspaceSelection selection = await _workspace.ReadSelectionAsync(cancellationToken).ConfigureAwait(false);

        // Feature 0003, section 7.4: what a runtime left running when the app last died goes before anything else.
        await _threads.SweepProcessesAsync(cancellationToken).ConfigureAwait(false);
        await _threads.LoadAsync(selection, cancellationToken).ConfigureAwait(false);
        await _threads.SweepAsync(cancellationToken).ConfigureAwait(false);
        _lifecycle.MarkReady();
        return EngineStartOutcome.Ready;
    }

    [LoggerMessage(EventId = 1010, Level = LogLevel.Information, Message = "Engine start: {Outcome}")]
    private static partial void Started(ILogger logger, EngineStartOutcome outcome);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Information, Message = "Engine stopped")]
    private static partial void Stopped(ILogger logger);

    [LoggerMessage(EventId = 1012, Level = LogLevel.Error, Message = "The data folder could not be made: {Failure}")]
    private static partial void DataFolderUnavailable(ILogger logger, string failure);
}
