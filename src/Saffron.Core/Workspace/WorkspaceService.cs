using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Hosting;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;

namespace Saffron.Core.Workspace;

/// <summary>The scope a draft is kept under: one per source (feature brief 0001, section 3.2).</summary>
internal static class DraftScopes
{
    public const string Scratchpad = "scratchpad";

    public static string Of(ThreadSource source) => source switch
    {
        ProjectSource project => "project:" + project.ProjectId,
        _ => Scratchpad,
    };
}

/// <summary>The <c>workspace.selection</c> setting: the last opened thread, or the new-thread form.</summary>
internal static class SelectionSettings
{
    public const string Key = "workspace.selection";

    private const string Thread = "thread";
    private const string NewThread = "new";

    public static string ToJson(WorkspaceSelection selection) => JsonSerializer.Serialize(
        selection switch
        {
            ThreadSelected selected => new SelectionSetting(Thread, ThreadId: selected.Id.Value),
            NewThreadSelected { Source: ProjectSource project } => new SelectionSetting(NewThread, ProjectId: project.ProjectId),
            _ => new SelectionSetting(NewThread),
        },
        EventJson.Default.SelectionSetting);

    /// <summary>A setting that is missing or cannot be read is a new Scratchpad thread (decision A-16).</summary>
    public static WorkspaceSelection FromJson(string? json)
    {
        if (json is not null)
        {
            try
            {
                SelectionSetting? setting = JsonSerializer.Deserialize(json, EventJson.Default.SelectionSetting);
                if (setting is { Kind: Thread, ThreadId: string id })
                {
                    return new ThreadSelected(new ThreadId(id));
                }

                if (setting is { Kind: NewThread, ProjectId: string project })
                {
                    return new NewThreadSelected(new ProjectSource(project));
                }
            }
            catch (JsonException)
            {
                // Falls through to the default.
            }
        }

        return new NewThreadSelected(new ScratchpadSource());
    }
}

/// <summary>
/// The side panel and the new-thread form (feature brief 0001, section 2.1). Projects are always empty in
/// slice 1, and nothing needs the user, so the count is always zero.
/// </summary>
internal sealed class WorkspaceService : IWorkspaceService
{
    private readonly IThreadStore _store;
    private readonly ThreadCatalog _catalog;
    private readonly ProviderSettingsService _settings;
    private readonly ThreadEngine _threads;
    private readonly EngineLifecycle _lifecycle;
    private readonly TimeProvider _time;

    public WorkspaceService(IThreadStore store, ThreadCatalog catalog, ProviderSettingsService settings, ThreadEngine threads, EngineLifecycle lifecycle, TimeProvider time)
    {
        _store = store;
        _catalog = catalog;
        _settings = settings;
        _threads = threads;
        _lifecycle = lifecycle;
        _time = time;
        _settings.Changed += OnSettingsChanged;
    }

    public async Task<WorkspaceSelection> ReadSelectionAsync(CancellationToken cancellationToken) =>
        SelectionSettings.FromJson(await _store.ReadSettingAsync(SelectionSettings.Key, cancellationToken).ConfigureAwait(false));

    public IAsyncEnumerable<WorkspaceDeltaBatch> ObserveAsync(CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        return ObserveCoreAsync(cancellationToken);
    }

    public async Task SelectAsync(WorkspaceSelection selection, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(selection);
        if (_catalog.Select(selection))
        {
            await _store.WriteAsync(new WriteCommand([new SetSetting(SelectionSettings.Key, SelectionSettings.ToJson(selection), _time.GetUtcNow())], Flush: false), cancellationToken).ConfigureAwait(false);
        }
    }

    public IAsyncEnumerable<NewThreadState> ObserveNewThreadAsync(ThreadSource source, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(source);
        return ObserveNewThreadCoreAsync(source, cancellationToken);
    }

    /// <summary>Stream A of feature 0004 builds this (section 2.2); the UI does not offer Open folder before then.</summary>
    public Task<AddProjectResult> AddProjectAsync(string folder, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Projects are added from slice 2c stream A on.");

    /// <summary>Stream A of feature 0004 builds this (section 2.4).</summary>
    public Task<RemoveProjectResult> RemoveProjectAsync(string projectId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Projects are removed from slice 2c stream A on.");

    public async Task SaveDraftAsync(ThreadSource source, string text, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(text);
        await _store.WriteAsync(new WriteCommand([new SetDraft(DraftScopes.Of(source), text, _time.GetUtcNow())], Flush: false), cancellationToken).ConfigureAwait(false);
    }

    public void Complete()
    {
        _catalog.Deltas.CompleteAll();
        _catalog.WorkingChanged.CompleteAll();
    }

    private void OnSettingsChanged()
    {
        _catalog.Deltas.Publish(new WorkspaceDeltaBatch([new ProviderFooterChanged(_settings.Footer)]));
        _catalog.WorkingChanged.Publish(true);
    }

    private async IAsyncEnumerable<WorkspaceDeltaBatch> ObserveCoreAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        WorkspaceSnapshot snapshot;
        Channel<WorkspaceDeltaBatch> channel;
        lock (_catalog.Gate)
        {
            snapshot = new WorkspaceSnapshot(_catalog.Rows(), Projects: [], _catalog.Selection, NeedsYouCount: 0, _settings.Footer);
            channel = _catalog.Deltas.Add();
        }

        try
        {
            yield return new WorkspaceDeltaBatch([new WorkspaceReset(snapshot)]);
            await foreach (WorkspaceDeltaBatch batch in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return batch;
            }
        }
        finally
        {
            _catalog.Deltas.Remove(channel);
        }
    }

    /// <summary>
    /// The saved draft with the first state only. Later states come when the composer's block or the number of
    /// working threads changes, and carry the draft as it was last saved: the form keeps what is being typed.
    /// </summary>
    private async IAsyncEnumerable<NewThreadState> ObserveNewThreadCoreAsync(ThreadSource source, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Channel<bool> ticks = _catalog.WorkingChanged.Add();
        try
        {
            ThreadLocation location = source is ProjectSource project
                ? new ThreadLocation(ThreadLocationKind.Project, project.ProjectId)
                : new ThreadLocation(ThreadLocationKind.Scratchpad, ThreadEngine.ScratchpadLabel);
            await _store.FlushAsync(cancellationToken).ConfigureAwait(false);
            string draft = await _store.ReadDraftAsync(DraftScopes.Of(source), cancellationToken).ConfigureAwait(false) ?? string.Empty;
            NewThreadState last = new(source, location, draft, _threads.NewThreadComposer(), _catalog.WorkingCount());
            yield return last;

            while (await ticks.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (ticks.Reader.TryRead(out _))
                {
                }

                await _store.FlushAsync(cancellationToken).ConfigureAwait(false);
                draft = await _store.ReadDraftAsync(DraftScopes.Of(source), cancellationToken).ConfigureAwait(false) ?? string.Empty;
                NewThreadState next = new(source, location, draft, _threads.NewThreadComposer(), _catalog.WorkingCount());
                if (next.Composer.Block != last.Composer.Block || next.OtherWorkingThreads != last.OtherWorkingThreads)
                {
                    last = next;
                    yield return next;
                }
            }
        }
        finally
        {
            _catalog.WorkingChanged.Remove(ticks);
        }
    }
}
