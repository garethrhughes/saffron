using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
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
        _threads = new ThreadEngine(options.Paths, store, blobs, provider, logged, _settings, catalog, _lifecycle, time, loggers.CreateLogger<ThreadEngine>());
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
