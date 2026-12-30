using System.Runtime.CompilerServices;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

public sealed record DraftCall(ThreadSource Source, string Text);

/// <summary>
/// The side panel's data in memory. <see cref="Publish"/> applies deltas to the stored snapshot and sends
/// them as one batch. Selecting records the call and answers with a <see cref="SelectionChanged"/>, as the
/// engine does.
/// </summary>
public sealed class FakeWorkspaceService : IWorkspaceService
{
    private readonly Lock _gate = new();
    private readonly Feed<WorkspaceDeltaBatch> _feed;
    private readonly Dictionary<ThreadSource, NewThreadState> _newThreads = [];
    private readonly Dictionary<ThreadSource, Feed<NewThreadState>> _newThreadFeeds = [];
    private readonly List<WorkspaceSelection> _selections = [];
    private readonly List<DraftCall> _drafts = [];
    private readonly List<string> _addedFolders = [];
    private readonly List<string> _removedProjects = [];
    private readonly Feed<AllThreadsDeltaBatch> _allThreadsFeed;
    private readonly List<AllThreadsRow> _allThreads = [];
    private int _runningCap = RunSettings.DefaultCap;
    private WorkspaceSnapshot _snapshot;
    private int _nextProjectId;

    public FakeWorkspaceService(WorkspaceSnapshot? snapshot = null)
    {
        _snapshot = snapshot ?? new WorkspaceSnapshot([], [], new NewThreadSelected(new ScratchpadSource()), [], null);
        _feed = new Feed<WorkspaceDeltaBatch>(_gate);
        _allThreadsFeed = new Feed<AllThreadsDeltaBatch>(_gate);
    }

    /// <summary>What a new thread's composer starts with when no state was set for its source.</summary>
    public ComposerState DefaultComposer { get; set; } = new(SendBlock.None, []);

    public WorkspaceSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    public IReadOnlyList<WorkspaceSelection> Selections
    {
        get
        {
            lock (_gate)
            {
                return [.. _selections];
            }
        }
    }

    public IReadOnlyList<DraftCall> Drafts
    {
        get
        {
            lock (_gate)
            {
                return [.. _drafts];
            }
        }
    }

    /// <summary>
    /// What the next <see cref="AddProjectAsync"/> answers. Null: the folder is added as a new project named after its
    /// last part, listed last and selected, as the engine does (feature 0004, section 2.2).
    /// </summary>
    public AddProjectResult? NextAddResult { get; set; }

    /// <summary>Every folder passed to <see cref="AddProjectAsync"/>, in order.</summary>
    public IReadOnlyList<string> AddedFolders
    {
        get
        {
            lock (_gate)
            {
                return [.. _addedFolders];
            }
        }
    }

    /// <summary>Called with each project id passed to <see cref="RemoveProjectAsync"/>, once it is recorded: the definite moment a test waits on (feature 0014).</summary>
    public Action<string>? OnRemoveProject { get; set; }

    /// <summary>What there is to go with each project; nothing for one that isn't here.</summary>
    public Dictionary<string, ProjectBelongings> Belongings { get; } = new(StringComparer.Ordinal);

    /// <summary>What goes with a project can't be read.</summary>
    public bool BelongingsFail { get; set; }

    /// <summary>A project that is removed leaves a value of a connection in the keychain.</summary>
    public bool RemovalLeavesValues { get; set; }

    /// <summary>Every project id passed to <see cref="RemoveProjectAsync"/>, in order.</summary>
    public IReadOnlyList<string> RemovedProjects
    {
        get
        {
            lock (_gate)
            {
                return [.. _removedProjects];
            }
        }
    }

    /// <summary>Applies <paramref name="deltas"/> to the snapshot and sends them as one batch.</summary>
    public void Publish(params WorkspaceDelta[] deltas)
    {
        lock (_gate)
        {
            foreach (WorkspaceDelta delta in deltas)
            {
                _snapshot = Apply(_snapshot, delta);
            }

            _feed.Publish(new WorkspaceDeltaBatch(deltas));
        }
    }

    /// <summary>The rows of All threads (feature 0037, AC-11): empty until a fixture, a test or a started thread adds some.</summary>
    public IReadOnlyList<AllThreadsRow> AllThreads
    {
        get
        {
            lock (_gate)
            {
                return [.. _allThreads];
            }
        }
    }

    /// <summary>Applies <paramref name="deltas"/> to the rows of All threads and sends them as one batch.</summary>
    public void PublishAllThreads(params AllThreadsDelta[] deltas)
    {
        lock (_gate)
        {
            foreach (AllThreadsDelta delta in deltas)
            {
                switch (delta)
                {
                    case AllThreadsReset reset:
                        _allThreads.Clear();
                        _allThreads.AddRange(reset.Rows);
                        _runningCap = reset.RunningCap;
                        break;
                    case AllThreadsRowChanged { Row: AllThreadsRow row }:
                        int index = _allThreads.FindIndex(listed => listed.Id == row.Id);
                        if (index < 0)
                        {
                            _allThreads.Add(row);
                        }
                        else
                        {
                            _allThreads[index] = row;
                        }

                        break;
                    case AllThreadsRowRemoved removed:
                        _allThreads.RemoveAll(listed => listed.Id == removed.Id);
                        break;
                    case RunningCapChanged changed:
                        _runningCap = changed.RunningCap;
                        break;
                }
            }

            _allThreadsFeed.Publish(new AllThreadsDeltaBatch(deltas));
        }
    }

    /// <summary>Completes when a reader of All threads' rows has let go: the definite signal that the screen was left.</summary>
    public TaskCompletionSource AllThreadsLeft { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async IAsyncEnumerable<AllThreadsDeltaBatch> ObserveAllThreadsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            await foreach (AllThreadsDeltaBatch batch in _allThreadsFeed
                .ReadAsync(() => new AllThreadsDeltaBatch([new AllThreadsReset([.. _allThreads], _runningCap)]), cancellationToken).ConfigureAwait(false))
            {
                yield return batch;
            }
        }
        finally
        {
            AllThreadsLeft.TrySetResult();
        }
    }

    /// <summary>Sets what the new-thread form for <paramref name="state"/>'s source shows, and tells its observers.</summary>
    public void SetNewThread(NewThreadState state)
    {
        lock (_gate)
        {
            _newThreads[state.Source] = state;
            FeedFor(state.Source).Publish(state);
        }
    }

    /// <summary>What the engine does when a thread starts from <paramref name="source"/>: the stored draft goes.</summary>
    public void ClearDraft(ThreadSource source)
    {
        lock (_gate)
        {
            _newThreads[source] = StateFor(source) with { DraftText = string.Empty };
        }
    }

    public Task<AddProjectResult> AddProjectAsync(string folder, CancellationToken cancellationToken)
    {
        AddProjectResult result;
        int index;
        lock (_gate)
        {
            _addedFolders.Add(folder);
            result = NextAddResult ?? new ProjectAdded($"fake-project-{++_nextProjectId:D4}");
            index = _snapshot.Projects.Count;
        }

        if (result is ProjectAdded added)
        {
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            Publish(new ProjectChanged(new ProjectRow(added.ProjectId, name, [], DisplayPath: folder, CanRemove: true), index), new SelectionChanged(new NewThreadSelected(new ProjectSource(added.ProjectId))));
        }

        return Task.FromResult(result);
    }

    /// <summary>A draft saved here counts, as in the engine.</summary>
    public Task<ProjectBelongings> ReadBelongingsAsync(string projectId, CancellationToken cancellationToken) =>
        BelongingsFail ? Task.FromException<ProjectBelongings>(new IOException("disk")) : Task.FromResult(Belongings.GetValueOrDefault(projectId) ?? new ProjectBelongings(false, LeftOut: false, false, false, false, false, Drafts.LastOrDefault(draft => draft.Source == new ProjectSource(projectId)) is { Text.Length: > 0 }));

    public Task<RemoveProjectResult> RemoveProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        ProjectRow? project;
        lock (_gate)
        {
            _removedProjects.Add(projectId);
            project = _snapshot.Projects.FirstOrDefault(row => row.Id == projectId);
        }

        OnRemoveProject?.Invoke(projectId);

        if (project is null)
        {
            return Task.FromResult(RemoveProjectResult.NotFound);
        }

        if (project.Threads.Count > 0)
        {
            return Task.FromResult(RemoveProjectResult.HasThreads);
        }

        Publish(new ProjectRemoved(projectId));
        return Task.FromResult(RemovalLeavesValues ? RemoveProjectResult.RemovedValuesLeft : RemoveProjectResult.Removed);
    }

    public NewThreadState NewThreadOf(ThreadSource source)
    {
        lock (_gate)
        {
            return StateFor(source);
        }
    }

    public IAsyncEnumerable<WorkspaceDeltaBatch> ObserveAsync(CancellationToken cancellationToken) =>
        _feed.ReadAsync(() => new WorkspaceDeltaBatch([new WorkspaceReset(_snapshot)]), cancellationToken);

    /// <summary>When set, awaited before a selection is taken, so a test says in which order two asked for at once arrive.</summary>
    public Func<WorkspaceSelection, Task>? BeforeSelect { get; set; }

    /// <summary>As the engine: a thread it does not list is not selected.</summary>
    public async Task SelectAsync(WorkspaceSelection selection, CancellationToken cancellationToken)
    {
        if (BeforeSelect is { } before)
        {
            await before(selection).ConfigureAwait(false);
        }

        lock (_gate)
        {
            _selections.Add(selection);
            if (selection is ThreadSelected thread && !Lists(thread.Id))
            {
                return;
            }
        }

        Publish(new SelectionChanged(selection));
    }

    /// <summary>The thread has a row in the side panel or in All threads (a frame may list it in one only). Under the lock.</summary>
    private bool Lists(ThreadId thread) =>
        _snapshot.Scratchpad.Concat(_snapshot.Projects.SelectMany(project => project.Threads)).Any(row => row.Id == thread) || _allThreads.Any(row => row.Id == thread);

    /// <summary>What the next reading of a new thread's state fails with; null: it is read.</summary>
    public Exception? NextNewThreadReadFails { get; set; }

    public IAsyncEnumerable<NewThreadState> ObserveNewThreadAsync(ThreadSource source, CancellationToken cancellationToken)
    {
        if (NextNewThreadReadFails is { } failure)
        {
            NextNewThreadReadFails = null;
            throw failure;
        }

        Feed<NewThreadState> feed;
        lock (_gate)
        {
            feed = FeedFor(source);
        }

        return feed.ReadAsync(() => StateFor(source), cancellationToken);
    }

    /// <summary>Every notice the UI dismissed (R-056).</summary>
    public List<MachineNoticeKind> DismissedNotices { get; } = [];

    /// <summary>As the engine does: the dismissal is noted and the notice is cleared for every observer.</summary>
    public Task DismissNoticeAsync(MachineNoticeKind kind, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            DismissedNotices.Add(kind);
        }

        Publish(new MachineNoticeChanged(null));
        return Task.CompletedTask;
    }

    /// <summary>Waited for before a draft is stored: a save on its way, or, when it throws, one that fails.</summary>
    public Func<DraftCall, Task>? SavingDraft { get; set; }

    public async Task SaveDraftAsync(ThreadSource source, string text, CancellationToken cancellationToken)
    {
        if (SavingDraft is { } saving)
        {
            await saving(new DraftCall(source, text)).ConfigureAwait(false);
        }

        lock (_gate)
        {
            _drafts.Add(new DraftCall(source, text));
            _newThreads[source] = StateFor(source) with { DraftText = text };
        }
    }

    private Feed<NewThreadState> FeedFor(ThreadSource source)
    {
        if (!_newThreadFeeds.TryGetValue(source, out Feed<NewThreadState>? feed))
        {
            feed = new Feed<NewThreadState>(_gate);
            _newThreadFeeds.Add(source, feed);
        }

        return feed;
    }

    private NewThreadState StateFor(ThreadSource source)
    {
        if (_newThreads.TryGetValue(source, out NewThreadState? state))
        {
            return state;
        }

        // A project is labelled with its name, as the engine does; one the snapshot does not list, with its id.
        ThreadLocation location = source is ProjectSource project
            ? new ThreadLocation(ThreadLocationKind.Project, _snapshot.Projects.FirstOrDefault(row => row.Id == project.ProjectId)?.Name ?? project.ProjectId)
            : new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad");
        return new NewThreadState(source, location, string.Empty, DefaultComposer, 0);
    }

    private static WorkspaceSnapshot Apply(WorkspaceSnapshot snapshot, WorkspaceDelta delta) => delta switch
    {
        WorkspaceReset reset => reset.Snapshot,
        ThreadRowChanged changed => Upsert(Remove(snapshot, changed.Row.Id), changed),
        ThreadRowRemoved removed => Remove(snapshot, removed.Id),
        SelectionChanged changed => snapshot with { Selection = changed.Selection },
        NeedsYouChanged changed => snapshot with { NeedsYou = changed.OldestFirst },
        ProviderFooterChanged changed => snapshot with { Footer = changed.Footer },
        MachineNoticeChanged changed => snapshot with { Notice = changed.Notice },
        ProjectChanged changed => snapshot with { Projects = [.. snapshot.Projects.Where(row => row.Id != changed.Project.Id).Take(changed.Index), changed.Project, .. snapshot.Projects.Where(row => row.Id != changed.Project.Id).Skip(changed.Index)] },
        ProjectRemoved removed => snapshot with { Projects = [.. snapshot.Projects.Where(row => row.Id != removed.ProjectId)] },
        _ => snapshot,
    };

    private static WorkspaceSnapshot Remove(WorkspaceSnapshot snapshot, ThreadId id) => snapshot with
    {
        Scratchpad = [.. snapshot.Scratchpad.Where(row => row.Id != id)],
        Projects = [.. snapshot.Projects.Select(project => project with { Threads = [.. project.Threads.Where(row => row.Id != id)] })],
    };

    // An upsert by id: the old row is already gone, and Index is where the row sits afterwards.
    private static WorkspaceSnapshot Upsert(WorkspaceSnapshot snapshot, ThreadRowChanged changed)
    {
        if (changed.ProjectId is null)
        {
            return snapshot with { Scratchpad = Insert(snapshot.Scratchpad, changed) };
        }

        return snapshot with
        {
            Projects = [.. snapshot.Projects.Select(project => project.Id == changed.ProjectId ? project with { Threads = Insert(project.Threads, changed) } : project)],
        };
    }

    private static List<ThreadRow> Insert(IReadOnlyList<ThreadRow> rows, ThreadRowChanged changed)
    {
        List<ThreadRow> list = [.. rows];
        list.Insert(Math.Clamp(changed.Index, 0, list.Count), changed.Row);
        return list;
    }
}
