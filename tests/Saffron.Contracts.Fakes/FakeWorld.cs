using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>Which screen a fixture opens on.</summary>
public enum FixtureScreen
{
    Workspace,
    Providers,

    /// <summary>Settings, Projects (feature 0047, round D).</summary>
    Projects,

    /// <summary>Settings, Sandbox (feature 0047, round D).</summary>
    Sandbox,

    /// <summary>Settings, General (feature 0037, AC-16).</summary>
    General,

    /// <summary>Settings, Connections (feature 0040).</summary>
    Connections,

    /// <summary>The Agents and skills destination (feature 0010).</summary>
    Agents,
}

/// <summary>
/// The fakes joined the way the engine joins its services: a started thread gets a side-panel row and
/// becomes the selection, a changed header changes its row, a deleted thread loses its row and the selection
/// falls back to All threads, or to a new Scratchpad thread when none is left, and an accepted turn plays the fixture's reply.
/// </summary>
public sealed class FakeWorld
{
    private readonly Lock _gate = new();
    private readonly List<StreamScript> _scripts = [];
    private readonly TimeProvider _time;

    public FakeWorld(TimeProvider? time = null, EngineStart? start = null)
    {
        _time = time ?? TimeProvider.System;
        PullRequests = new FakePullRequestService(Commits);
        Commits.PullRequests = PullRequests;
        Host = start is null ? new FakeEngineHost() : new FakeEngineHost(start);
        Threads.HeaderPublished += OnHeaderPublished;
        Threads.TurnStarted += OnTurnStarted;
        RunSettings.CapChanged += cap => Workspace.PublishAllThreads(new RunningCapChanged(cap));
        Threads.QueueResumed += resumed => Workspace.PublishAllThreads(
            [.. Workspace.AllThreads.Where(row => resumed.Contains(row.Id)).Select(row => new AllThreadsRowChanged(row with { QueueBlock = SendBlock.None }))]);
    }

    public FakeEngineHost Host { get; }

    public FakeThreadService Threads { get; } = new();

    public FakeWorkspaceService Workspace { get; private set; } = new();

    public FakeProviderSettings Providers { get; private set; } = new();

    /// <summary>The user's own shells (feature 0045). Not joined to the others: a fixture or a test opens and fills them.</summary>
    public FakeUserShells Shells => field ??= new FakeUserShells(_time);

    /// <summary>What each thread changed (feature 0005). Not joined to the others: a fixture or a test sets what it lists.</summary>
    public FakeChangesService Changes { get; } = new();

    /// <summary>Each thread's strip and Stages view (feature 0018). Not joined to the others: a fixture or a test sets them.</summary>
    public FakeThreadStages Stages { get; } = new();

    /// <summary>What the file view reads (feature 0018, section 4). Not joined to the others: a fixture or a test sets it.</summary>
    public FakeThreadFiles Files { get; } = new();

    /// <summary>The folders commands can read (ADR 0059): one allowed and one refused, for Settings, Sandbox.</summary>
    public FakeToolchainSettings Toolchains { get; } = new();

    /// <summary>The package registries commands can reach (feature 0025), for Settings, Sandbox.</summary>
    public FakeRegistrySettings Registries { get; } = new();

    /// <summary>Each project's commands and place for new threads (feature 0047, round D).</summary>
    public FakeProjectSettings ProjectSettings { get; } = new();

    /// <summary>The running cap and the notifications switch (feature 0037), joined to All threads' footer.</summary>
    public FakeRunSettings RunSettings { get; } = new();

    /// <summary>The window's sizes (feature 0044, AC-2).</summary>
    public FakeWindowSizes WindowSizes { get; } = new();

    /// <summary>The Connections page's side of the engine (feature 0040). Not joined to the others: a fixture or a test sets what it holds.</summary>
    public FakeConnectionSettings Connections { get; } = new();

    /// <summary>Import a config (feature 0042).</summary>
    public FakeConnectionImport Import { get; } = new();

    /// <summary>The sign-in to a web server (feature 0043); it changes <see cref="Connections"/>.</summary>
    public FakeConnectionSignIn SignIn => field ??= new FakeConnectionSignIn(Connections);

    /// <summary>A thread's commit (feature 0020). Not joined to the others: a fixture or a test sets each thread's state.</summary>
    public FakeCommitService Commits { get; } = new();

    /// <summary>A thread's pull request (feature 0036), joined to <see cref="Commits"/> as the engine joins them.</summary>
    public FakePullRequestService PullRequests { get; }

    /// <summary>Each project's review rule (feature 0020): the shipped reviewer until a test sets one.</summary>
    public FakeReviewRules ReviewRules { get; } = new();

    /// <summary>The drafted commit message (feature 0020, AC-4).</summary>
    public FakeCommitMessageDrafts CommitDrafts { get; } = new();

    public FixtureScreen Screen { get; set; } = FixtureScreen.Workspace;

    /// <summary>The reply every accepted turn streams. Null: a turn stays working until a test publishes.</summary>
    public IReadOnlyList<ScriptedBlock>? Reply { get; set; }

    public double TokensPerSecond { get; set; } = StreamScript.DefaultTokensPerSecond;

    /// <summary>A thread that starts streaming <see cref="Reply"/> when the fixture is shown.</summary>
    public ThreadId? StreamsOnStart { get; set; }

    public void Use(FakeWorkspaceService workspace) => Workspace = workspace;

    public void Use(FakeProviderSettings providers) => Providers = providers;

    /// <summary>Starts whatever the fixture plays by itself. Call once the window shows it.</summary>
    public void Start()
    {
        if (StreamsOnStart is { } thread)
        {
            OnTurnStarted(thread);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            foreach (StreamScript script in _scripts)
            {
                script.Stop();
            }

            _scripts.Clear();
        }
    }

    private void OnTurnStarted(ThreadId thread)
    {
        if (Reply is not { } reply)
        {
            return;
        }

        StreamScript script = new(Threads, _time, thread, reply, TokensPerSecond);
        lock (_gate)
        {
            _scripts.Add(script);
        }

        script.Start();
    }

    private void OnHeaderPublished(ThreadId id, ThreadHeader? header)
    {
        WorkspaceSnapshot snapshot = Workspace.Snapshot;
        if (header is null)
        {
            List<WorkspaceDelta> removal = [new ThreadRowRemoved(id)];
            bool others = snapshot.Scratchpad.Concat(snapshot.Projects.SelectMany(candidate => candidate.Threads)).Any(thread => thread.Id != id) || Workspace.AllThreads.Any(thread => thread.Id != id);
            if (snapshot.Selection is ThreadSelected selected && selected.Id == id)
            {
                removal.Add(new SelectionChanged(others ? new AllThreadsSelected() : new NewThreadSelected(new ScratchpadSource())));
            }

            Workspace.Publish([.. removal]);
            if (Workspace.AllThreads.Any(row => row.Id == id))
            {
                Workspace.PublishAllThreads(new AllThreadsRowRemoved(id));
            }

            return;
        }

        ThreadRow row = new(id, header.Title, header.State, header.Reason);
        ProjectRow? project = snapshot.Projects.FirstOrDefault(candidate => candidate.Threads.Any(thread => thread.Id == id))
            ?? (header.Location.Kind == ThreadLocationKind.Project ? snapshot.Projects.FirstOrDefault(candidate => candidate.Name == header.Location.Label || candidate.Id == header.Location.Label) : null);
        IReadOnlyList<ThreadRow> list = project?.Threads ?? snapshot.Scratchpad;
        int existing = list.ToList().FindIndex(thread => thread.Id == id);
        AllThreadsRow? listed = Workspace.AllThreads.FirstOrDefault(candidate => candidate.Id == id);

        // The WsAll frame lists threads its side panel does not: one that changes there is not new, and selects nothing.
        bool isNew = existing < 0 && listed is null;

        // A new thread goes to the top of its list; a changed one stays where it is.
        List<WorkspaceDelta> deltas = [new ThreadRowChanged(row, project?.Id, Math.Max(existing, 0))];
        if (isNew)
        {
            deltas.Add(new SelectionChanged(new ThreadSelected(id)));
            Workspace.ClearDraft(header.Location.Kind == ThreadLocationKind.Project ? new ProjectSource(project?.Id ?? header.Location.Label) : new ScratchpadSource());
        }

        // As the engine: a thread that begins to wait for the user goes to the end of the list, and leaves it once it no longer does.
        bool waits = header.State == ThreadState.NeedsYou;
        if (waits != snapshot.NeedsYou.Contains(id))
        {
            deltas.Add(new NeedsYouChanged(waits ? [.. snapshot.NeedsYou, id] : [.. snapshot.NeedsYou.Where(waiting => waiting != id)]));
        }

        Workspace.Publish([.. deltas]);
        bool failed = header.State == ThreadState.Failed;
        AllThreadsRow after = (listed ?? new AllThreadsRow(id, header.Title, project?.Id, header.State, header.Reason, _time.GetUtcNow())) with
        {
            Title = header.Title,
            State = header.State,
            Reason = header.Reason,
            // A queued thread keeps its place, whatever changes in it; what holds it and what it asks for go with the state.
            LatestActivity = header.State == ThreadState.Queued && listed is not null ? listed.LatestActivity : _time.GetUtcNow(),
            QueueBlock = header.State == ThreadState.Queued && listed is not null ? listed.QueueBlock : SendBlock.None,
            Asks = header.State == ThreadState.NeedsYou && listed is not null ? listed.Asks : WaitingFor.None,
            Failure = failed ? listed?.Failure : null,
            CanRetry = failed && listed is { CanRetry: true },
        };
        Workspace.PublishAllThreads(new AllThreadsRowChanged(after));
    }
}
