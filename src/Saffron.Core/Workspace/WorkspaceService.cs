using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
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
/// The side panel and the new-thread form (feature brief 0001, section 2.1; feature 0004, sections 2 and 9): the
/// Scratchpad's threads, the projects with theirs, and what a new thread in a project can be placed in.
/// </summary>
internal sealed partial class WorkspaceService : IWorkspaceService
{
    private readonly IThreadStore _store;
    private readonly ThreadCatalog _catalog;
    private readonly ProviderSettingsService _settings;
    private readonly ThreadEngine _threads;
    private readonly ProjectService _projects;
    private readonly IGitTool _git;
    private readonly MachineNotices _notices;
    private readonly EngineLifecycle _lifecycle;
    private readonly TimeProvider _time;
    private readonly ILogger<WorkspaceService> _logger;

    public WorkspaceService(
        IThreadStore store, ThreadCatalog catalog, ProviderSettingsService settings, ThreadEngine threads, ProjectService projects, IGitTool git, MachineNotices notices, EngineLifecycle lifecycle,
        TimeProvider time, ILogger<WorkspaceService> logger)
    {
        _store = store;
        _catalog = catalog;
        _settings = settings;
        _threads = threads;
        _projects = projects;
        _git = git;
        _notices = notices;
        _lifecycle = lifecycle;
        _time = time;
        _logger = logger;
        _settings.Changed += OnSettingsChanged;
        _notices.Changed += OnNoticeChanged;
    }

    /// <summary>The remembered selection; a new-thread form for a project no longer listed is the Scratchpad's.</summary>
    public async Task<WorkspaceSelection> ReadSelectionAsync(CancellationToken cancellationToken)
    {
        WorkspaceSelection selection = SelectionSettings.FromJson(await _store.ReadSettingAsync(SelectionSettings.Key, cancellationToken).ConfigureAwait(false));
        return selection is NewThreadSelected { Source: ProjectSource project } && _projects.Find(project.ProjectId) is null
            ? new NewThreadSelected(new ScratchpadSource())
            : selection;
    }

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

    /// <summary>Feature 0037, AC-11: not built yet, so nothing may call it.</summary>
    public IAsyncEnumerable<AllThreadsDeltaBatch> ObserveAllThreadsAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("Feature 0037, AC-11: what All threads is told is not built yet.");

    public IAsyncEnumerable<NewThreadState> ObserveNewThreadAsync(ThreadSource source, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(source);
        return ObserveNewThreadCoreAsync(source, cancellationToken);
    }

    /// <summary>Feature 0004, section 2.2: the project is added and selected; a folder already open selects its project instead.</summary>
    public async Task<AddProjectResult> AddProjectAsync(string folder, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(folder);
        AddProjectResult result = await _projects.AddAsync(folder, cancellationToken).ConfigureAwait(false);
        string? selected = result switch
        {
            ProjectAdded added => added.ProjectId,
            ProjectNotAdded { Reason: ProjectRefusal.AlreadyOpen, ExistingProjectId: string existing } => existing,
            _ => null,
        };
        if (selected is not null)
        {
            await SelectAsync(new NewThreadSelected(new ProjectSource(selected)), cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Feature 0004, section 2.4 (O-8): the row and its draft only; a project with threads is refused.</summary>
    public async Task<RemoveProjectResult> RemoveProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(projectId);
        RemoveProjectResult result = await _projects.RemoveAsync(projectId, cancellationToken).ConfigureAwait(false);
        if (result == RemoveProjectResult.Removed && _catalog.Selection is NewThreadSelected { Source: ProjectSource source } && source.ProjectId == projectId)
        {
            await SelectAsync(new NewThreadSelected(new ScratchpadSource()), cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public async Task SaveDraftAsync(ThreadSource source, string text, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(text);
        await _store.WriteAsync(new WriteCommand([new SetDraft(DraftScopes.Of(source), text, _time.GetUtcNow())], Flush: false), cancellationToken).ConfigureAwait(false);
    }

    public Task DismissNoticeAsync(MachineNoticeKind kind, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        return _notices.DismissAsync(kind, cancellationToken);
    }

    public void Complete()
    {
        _catalog.Deltas.CompleteAll();
        _catalog.WorkingChanged.CompleteAll();
    }

    private void OnNoticeChanged() => _catalog.Deltas.Publish(new WorkspaceDeltaBatch([new MachineNoticeChanged(_notices.Current)]));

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
            snapshot = new WorkspaceSnapshot(_catalog.Rows(), _projects.Rows(), _catalog.Selection, _catalog.NeedsYou(), _settings.Footer, _notices.Current);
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
    /// The saved draft with the first state only. Later states come when the composer's block, the number of
    /// working threads or whether a start would queue (feature 0037, AC-9) changes, and carry the draft as it was last saved: the form keeps what is being typed.
    /// </summary>
    private async IAsyncEnumerable<NewThreadState> ObserveNewThreadCoreAsync(ThreadSource source, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Channel<bool> ticks = _catalog.WorkingChanged.Add();
        try
        {
            (ThreadLocation location, WorkspaceOptions? options) = await PlacementAsync(source, cancellationToken).ConfigureAwait(false);
            await _store.FlushAsync(cancellationToken).ConfigureAwait(false);
            string draft = await _store.ReadDraftAsync(DraftScopes.Of(source), cancellationToken).ConfigureAwait(false) ?? string.Empty;
            NewThreadState last = new(source, location, draft, Composer(options), _catalog.WorkingCount(), options) { WouldQueue = _threads.Slots.WouldQueue };
            yield return last;

            while (await ticks.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (ticks.Reader.TryRead(out _))
                {
                }

                await _store.FlushAsync(cancellationToken).ConfigureAwait(false);
                draft = await _store.ReadDraftAsync(DraftScopes.Of(source), cancellationToken).ConfigureAwait(false) ?? string.Empty;
                NewThreadState next = new(source, location, draft, Composer(options), _catalog.WorkingCount(), options) { WouldQueue = _threads.Slots.WouldQueue };
                if (next.Composer.Block != last.Composer.Block || next.OtherWorkingThreads != last.OtherWorkingThreads || next.WouldQueue != last.WouldQueue)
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

    /// <summary>The composer, blocked when the project's folder is missing (section 2.5).</summary>
    private ComposerState Composer(WorkspaceOptions? options)
    {
        ComposerState composer = _threads.NewThreadComposer();
        return options?.Unavailable == WorktreeUnavailable.ProjectMissing && composer.Block == SendBlock.None ? composer with { Block = SendBlock.ProjectMissing } : composer;
    }

    /// <summary>
    /// Feature 0004, sections 4.3 and 9.2: where a new thread from this source would run. The folder is probed each time
    /// the form opens, so one that becomes a repository later offers New worktree.
    /// </summary>
    private async Task<(ThreadLocation Location, WorkspaceOptions? Options)> PlacementAsync(ThreadSource source, CancellationToken cancellationToken)
    {
        if (source is not ProjectSource { ProjectId: string projectId } || _projects.Find(projectId) is not ProjectRecord project)
        {
            return (new ThreadLocation(ThreadLocationKind.Scratchpad, ThreadEngine.ScratchpadLabel), null);
        }

        string display = _projects.DisplayPath(project.Path);
        if (!_projects.IsAvailable(project))
        {
            WorktreeNotOffered(_logger, "project_missing");
            return (new ThreadLocation(ThreadLocationKind.Project, project.Name, WorkspaceKind.Checkout, DisplayPath: display), CheckoutOnly(WorktreeUnavailable.ProjectMissing));
        }

        ProbeResult probe = await _git.ProbeAsync(project.Path, cancellationToken).ConfigureAwait(false);
        if (probe is not Repository { Facts: RepositoryFacts repository })
        {
            NotUsable reason = (NotUsable)probe;
            WorktreeNotOffered(_logger, reason.Code);
            return (new ThreadLocation(ThreadLocationKind.Project, project.Name, WorkspaceKind.Checkout, DisplayPath: display), CheckoutOnly(reason.Reason));
        }

        IReadOnlyList<BaseBranch> bases = await _git.ListBasesAsync(repository, cancellationToken).ConfigureAwait(false);
        string? defaultBase = WorktreeBranches.DefaultBase(repository, bases);
        WorkspaceOptions options = new([WorkspaceKind.Worktree, WorkspaceKind.Checkout], WorkspaceKind.Worktree, bases, defaultBase, Unavailable: null);
        return (new ThreadLocation(ThreadLocationKind.Project, project.Name, WorkspaceKind.Worktree, BaseBranch: defaultBase, DisplayPath: display), options);
    }

    private static WorkspaceOptions CheckoutOnly(WorktreeUnavailable reason) => new([WorkspaceKind.Checkout], WorkspaceKind.Checkout, [], DefaultBase: null, reason);

    [LoggerMessage(EventId = 1066, Level = LogLevel.Information, Message = "New worktree not offered: {Reason}")]
    private static partial void WorktreeNotOffered(ILogger logger, string reason);
}
