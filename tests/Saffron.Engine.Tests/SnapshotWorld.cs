using System.Text.Json;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;

namespace Saffron.Engine.Tests;

/// <summary>
/// What the snapshot and diff tests of feature 0005 share: an engine with one project that is a repository, turns that
/// change real files in the thread's folder, and waits that return only when what they waited for is committed.
/// </summary>
internal sealed class SnapshotWorld(EngineFixture? fixture = null) : IAsyncDisposable
{
    public static readonly Placement Worktree = new(WorkspaceKind.Worktree, "main");
    public static readonly Placement Checkout = new(WorkspaceKind.Checkout, null);

    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    public EngineFixture Fixture { get; } = fixture ?? new EngineFixture();

    /// <summary>The project's folder: the repository's top, or a folder under it.</summary>
    public string Folder { get; private set; } = string.Empty;

    public string Top { get; private set; } = string.Empty;

    public string ProjectId { get; private set; } = string.Empty;

    public FakeGitTool Git => Fixture.Git;

    public IThreadService Threads => Fixture.Engine.Threads;

    public IChangesService Changes => Fixture.Engine.Changes;

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => Fixture.DisposeAsync();

    /// <summary>Starts the engine and adds a project whose folder is a repository; <paramref name="relativeFolder"/> opens it at a folder under the top.</summary>
    public async Task StartAsync(string relativeFolder = "", bool repository = true)
    {
        await Fixture.StartAsync();
        Top = Path.Combine(Fixture.Root, "projects", "saffron-project");
        Folder = relativeFolder.Length == 0 ? Top : Path.Combine(Top, relativeFolder);
        Directory.CreateDirectory(Folder);
        if (repository)
        {
            string common = Path.Combine(Top, ".git");
            Git.AddRepository(Folder, new RepositoryFacts(Top, common, common, relativeFolder, "main", null), [new BaseBranch("main", false)]);
        }

        ProjectId = ((ProjectAdded)await Fixture.Engine.Workspace.AddProjectAsync(Folder, Token)).ProjectId;
    }

    /// <summary>For a world that made its own project (the integrated tests, with real git): the waits and reads here are then about it.</summary>
    public void Use(string projectId, string folder)
    {
        ProjectId = projectId;
        Folder = folder;
        Top = folder;
    }

    /// <summary>A turn that does <paramref name="act"/> to the folder it runs in, then ends as completed.</summary>
    public FakeTurn Editing(Action<string> act) => Acting(act).Emit(new TurnCompleted());

    /// <summary>A turn that does <paramref name="act"/> to the folder it runs in, and goes on as the test scripts it.</summary>
    public FakeTurn Acting(Action<string> act) => new FakeTurn().Session().Host((_, _) =>
    {
        act(Fixture.Provider.Requests[^1].WorkingDirectory);
        return Task.CompletedTask;
    });

    public static void Write(string folder, string name, string content)
    {
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>Starts a project thread and waits for its first turn to end in <paramref name="state"/>.</summary>
    public async Task<ThreadId> RunAsync(Placement placement, string text = "Hello", ThreadState state = ThreadState.Done)
    {
        ThreadId thread = await BeginAsync(placement, text);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(state);
        return thread;
    }

    public async Task<ThreadId> BeginAsync(Placement placement, string text = "Hello")
    {
        StartThreadResult result = await Threads.StartAsync(new ProjectSource(ProjectId), text, placement, Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>Sends <paramref name="text"/> and waits for that turn, the thread's <paramref name="turn"/>th, to end in <paramref name="state"/>.</summary>
    public async Task SendAsync(ThreadId thread, int turn, string text = "More", ThreadState state = ThreadState.Done)
    {
        await using ThreadView view = Fixture.Observe(thread);
        (await Threads.SendAsync(thread, text, Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(turn, state);
    }

    public string WorkingDirectory(ThreadId thread) => Fixture.Column($"SELECT working_directory FROM thread_workspace WHERE thread_id = '{thread.Value}'").ShouldHaveSingleItem();

    public string StoreFolder(ThreadId thread) => Fixture.Paths.SnapshotDirectory(thread.Value);

    /// <summary>The place the engine last gave git for the thread.</summary>
    public SnapshotPlace Place(ThreadId thread) => Git.Places.Last(place => place.ThreadId == thread.Value);

    /// <summary>Every <c>snapshot</c> event of the thread, in order, once there are at least <paramref name="attempts"/> and they are committed.</summary>
    public async Task<List<SnapshotPayload>> AttemptsAsync(ThreadId thread, int attempts)
    {
        await Fixture.CommittedAsync(() => SnapshotEvents(thread).Count >= attempts, $"{attempts} snapshot events");
        List<string> events = SnapshotEvents(thread);
        events.Count.ShouldBe(attempts, string.Join('\n', events));
        return [.. events.Select(json => JsonSerializer.Deserialize(json, EventJson.Default.SnapshotPayload)!)];
    }

    /// <summary>The thread's rows once <paramref name="attempts"/> snapshot events are committed.</summary>
    public async Task<IReadOnlyList<SnapshotRecord>> RowsAsync(ThreadId thread, int attempts)
    {
        await AttemptsAsync(thread, attempts);
        return await Fixture.Store.ReadSnapshotsAsync(thread.Value, Token);
    }

    public List<string> SnapshotEvents(ThreadId thread) =>
        Fixture.Column($"SELECT payload_json FROM event WHERE kind = 'snapshot' AND thread_id = '{thread.Value}' ORDER BY seq");

    /// <summary>Every event kind of the thread, in order.</summary>
    public List<string> EventKindsOf(ThreadId thread) => Fixture.Column($"SELECT kind FROM event WHERE thread_id = '{thread.Value}' ORDER BY seq");

    /// <summary>
    /// The list the Changes panel is first given for <paramref name="scope"/>. While a snapshot is still being taken the
    /// panel is told "nothing listed yet" before the list (review R9); that placeholder is passed over. A snapshot's event
    /// is written before its recording ends, so a test that waited for the event can open the panel inside that window
    /// (CI run 47016839797).
    /// </summary>
    public async Task<ChangesSnapshot> ListAsync(ThreadId thread, ChangesScope scope)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        stop.CancelAfter(WaitLimit);
        await foreach (ChangesBatch batch in Changes.ObserveAsync(thread, scope, stop.Token))
        {
            ChangesSnapshot snapshot = batch.Deltas.ShouldHaveSingleItem().ShouldBeOfType<ChangesReset>().Snapshot;
            if (!IsRecordingPlaceholder(snapshot))
            {
                return snapshot;
            }
        }

        throw new InvalidOperationException("The list ended before it said anything.");
    }

    /// <summary>
    /// Reads a list that stays open until the recording has ended, and gives what it holds then. Before that it can say "nothing listed yet", and what it says
    /// of the recording's end would come later, where a test expects something else (issue #89).
    /// </summary>
    public static async Task<ChangesSnapshot> RecordedAsync(IAsyncEnumerator<ChangesBatch> list)
    {
        ChangesSnapshot? snapshot = null;
        RecordingState recording = RecordingState.Recording;
        while (recording == RecordingState.Recording)
        {
            (await list.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
            foreach (ChangesDelta delta in list.Current.Deltas)
            {
                snapshot = (delta as ChangesReset)?.Snapshot ?? snapshot;
                recording = delta switch
                {
                    ChangesReset reset => reset.Snapshot.Recording,
                    RecordingChanged changed => changed.Recording,
                    _ => recording,
                };
            }
        }

        return snapshot.ShouldNotBeNull();
    }

    private static bool IsRecordingPlaceholder(ChangesSnapshot snapshot) =>
        snapshot is { Empty: ChangesEmpty.None, Files.Count: 0, MoreFiles: 0, Recording: RecordingState.Recording };

    /// <summary>Everything a file's stream sends, batch by batch, to its end.</summary>
    public async Task<List<FileDiffBatch>> OpenAsync(ThreadId thread, ChangesScope scope, string fileId)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        stop.CancelAfter(WaitLimit);
        List<FileDiffBatch> batches = [];
        await foreach (FileDiffBatch batch in Changes.ObserveFileAsync(thread, scope, fileId, stop.Token))
        {
            batches.Add(batch);
        }

        return batches;
    }
}
