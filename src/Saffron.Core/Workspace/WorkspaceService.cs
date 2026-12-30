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
using Saffron.Core.Text;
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

/// <summary>
/// The side panel and the new-thread form (feature brief 0001, section 2.1; feature 0004, sections 2 and 9): the
/// Scratchpad's threads, the projects with theirs, and what a new thread in a project can be placed in.
/// </summary>
internal sealed partial class WorkspaceService : IWorkspaceService
{
    /// <summary>The setting older builds kept the open thread in.</summary>
    private const string SelectionKey = "workspace.selection";

    private readonly IThreadStore _store;
    private readonly ThreadCatalog _catalog;
    private readonly ProviderSettingsService _settings;
    private readonly ThreadEngine _threads;
    private readonly ProjectService _projects;
    private readonly Func<string, Func<Task<RemoveProjectResult>>, CancellationToken, Task<RemoveProjectResult>> _removeWithConnections;
    private readonly ProjectBelongingsReader _belongings;
    private readonly IGitTool _git;
    private readonly MachineNotices _notices;
    private readonly EngineLifecycle _lifecycle;
    private readonly TimeProvider _time;
    private readonly ILogger<WorkspaceService> _logger;

    /// <summary>Which projects' new threads start in the checkout (feature 0047, round D).</summary>
    private readonly Commits.PushSwitches _myCheckout;

    /// <param name="removeWithConnections">Removes a project, as given, with what is kept of its connections (feature 0040, AC-23).</param>
    public WorkspaceService(
        IThreadStore store, ThreadCatalog catalog, ProviderSettingsService settings, ThreadEngine threads, ProjectService projects,
        Func<string, Func<Task<RemoveProjectResult>>, CancellationToken, Task<RemoveProjectResult>> removeWithConnections, ProjectBelongingsReader belongings, IGitTool git, MachineNotices notices, EngineLifecycle lifecycle,
        TimeProvider time, ILogger<WorkspaceService> logger)
    {
        _store = store;
        _myCheckout = new Commits.PushSwitches(store, time, Commits.PushSwitches.MyCheckoutPrefix);
        _catalog = catalog;
        _settings = settings;
        _threads = threads;
        _projects = projects;
        _removeWithConnections = removeWithConnections;
        _belongings = belongings;
        _git = git;
        _notices = notices;
        _lifecycle = lifecycle;
        _time = time;
        _logger = logger;
        _settings.Changed += OnSettingsChanged;
        _notices.Changed += OnNoticeChanged;
    }

    /// <summary>
    /// Feature 0037, AC-10: Saffron opens on All threads whatever was open, so what was open is not kept. Migration 0016 deleted the
    /// setting; one written since by an older build is deleted here, unread.
    /// </summary>
    public async Task ForgetSelectionAsync(CancellationToken cancellationToken)
    {
        if (await _store.ReadSettingAsync(SelectionKey, cancellationToken).ConfigureAwait(false) is not null)
        {
            await _store.WriteAsync(new WriteCommand([new SetSetting(SelectionKey, ValueJson: null, _time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);
        }
    }

    public IAsyncEnumerable<WorkspaceDeltaBatch> ObserveAsync(CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        return ObserveCoreAsync(cancellationToken);
    }

    /// <summary>A thread that does not exist is not selected. Nothing is stored (feature 0037, AC-10).</summary>
    public Task SelectAsync(WorkspaceSelection selection, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(selection);
        if (_catalog.Select(selection) && selection is ThreadSelected opened)
        {
            _threads.OnOpened(opened.Id);
        }

        return Task.CompletedTask;
    }

    public IAsyncEnumerable<AllThreadsDeltaBatch> ObserveAllThreadsAsync(CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        return _threads.ObserveAllThreadsAsync(cancellationToken);
    }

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

    public Task<ProjectBelongings> ReadBelongingsAsync(string projectId, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(projectId);
        return _belongings.ReadAsync(projectId, cancellationToken);
    }

    /// <summary>
    /// Feature 0004, section 2.4 (O-8): a project with threads is refused. With the row go its draft, its commands and what was accepted, the settings kept by its id
    /// (<see cref="ProjectService.RemoveAsync"/>), and its connections with their values and sign-ins (feature 0040, AC-23). No file of the project's, and no git.
    /// </summary>
    public async Task<RemoveProjectResult> RemoveProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        _lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(projectId);
        RemoveProjectResult result = _projects.WhyNotRemove(projectId)
            ?? await _removeWithConnections(projectId, () => _projects.RemoveAsync(projectId, CancellationToken.None), cancellationToken).ConfigureAwait(false);
        if (result is RemoveProjectResult.Removed or RemoveProjectResult.RemovedValuesLeft && _catalog.Selection is NewThreadSelected { Source: ProjectSource source } && source.ProjectId == projectId)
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
        _catalog.AllRowsChanged.CompleteAll();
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
                if (next.Composer.Block != last.Composer.Block || next.Composer.Checker != last.Composer.Checker || next.OtherWorkingThreads != last.OtherWorkingThreads || next.WouldQueue != last.WouldQueue)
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

        // Drawn, and nothing is found by them: the folder's name, which anyone may have made, with its hidden characters as U+FFFD.
        string name = ThreadTitles.Shown(project.Name);
        string display = HiddenCharacters.Replace(_projects.DisplayPath(project.Path));
        if (!_projects.IsAvailable(project))
        {
            WorktreeNotOffered(_logger, "project_missing");
            return (new ThreadLocation(ThreadLocationKind.Project, name, WorkspaceKind.Checkout, DisplayPath: display), CheckoutOnly(WorktreeUnavailable.ProjectMissing));
        }

        ProbeResult probe = await _git.ProbeAsync(project.Path, cancellationToken).ConfigureAwait(false);
        if (probe is not Repository { Facts: RepositoryFacts repository })
        {
            NotUsable reason = (NotUsable)probe;
            WorktreeNotOffered(_logger, reason.Code);
            return (new ThreadLocation(ThreadLocationKind.Project, name, WorkspaceKind.Checkout, DisplayPath: display), CheckoutOnly(reason.Reason));
        }

        IReadOnlyList<BaseBranch> bases = await _git.ListBasesAsync(repository, cancellationToken).ConfigureAwait(false);
        string? defaultBase = WorktreeBranches.DefaultBase(repository, bases);
        WorkspaceKind first = await _myCheckout.ReadAsync(projectId, cancellationToken).ConfigureAwait(false) ? WorkspaceKind.Checkout : WorkspaceKind.Worktree;
        WorkspaceOptions options = new([WorkspaceKind.Worktree, WorkspaceKind.Checkout], first, bases, defaultBase, Unavailable: null);
        return (new ThreadLocation(ThreadLocationKind.Project, name, first, BaseBranch: first == WorkspaceKind.Worktree ? defaultBase : null, DisplayPath: display), options);
    }

    private static WorkspaceOptions CheckoutOnly(WorktreeUnavailable reason) => new([WorkspaceKind.Checkout], WorkspaceKind.Checkout, [], DefaultBase: null, reason);

    [LoggerMessage(EventId = 1066, Level = LogLevel.Information, Message = "New worktree not offered: {Reason}")]
    private static partial void WorktreeNotOffered(ILogger logger, string reason);
}
