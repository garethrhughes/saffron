using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>docs/design/WsAll.dc.html (feature 0037): the frame's six rows, each a thread that opens.</summary>
public static partial class Fixtures
{
    public const string WsAll = "WsAll";

    /// <summary>All threads with no done thread, drawn with the Done filter chosen (DQ-262).</summary>
    public const string AllThreadsEmpty = "all-threads-empty";

    /// <summary>The frame's queued thread, open (AC-13; DQ-264).</summary>
    public const string ThreadQueued = "thread-queued";

    /// <summary>All threads as Saffron opens with threads that were queued when it closed: paused until Resume (AC-18; DQ-269).</summary>
    public const string AllThreadsPaused = "all-threads-paused";

    /// <summary>One of them, open (AC-18; DQ-269).</summary>
    public const string ThreadPaused = "thread-paused";

    /// <summary>docs/design/SettingsGeneral.dc.html: Settings, General (AC-16).</summary>
    public const string SettingsGeneral = "SettingsGeneral";

    private const string AllThreadsCommand = "npm install --save-dev msw";

    public static readonly ThreadId CoverPhotoThread = new("fixture-cover-photo");
    public static readonly ThreadId StorageMeterThread = new("fixture-storage-meter");
    public static readonly ThreadId QueuedThread = new("fixture-infosec-sweep");
    public static readonly ThreadId PrintOrderThread = new("fixture-print-order");
    public static readonly ThreadId PausedThread = new("fixture-paused");
    public static readonly ThreadId WaitingThread = new("fixture-waiting");
    public static readonly ThreadId StoppedThread = new("fixture-stopped");

    /// <summary>12:00 on the day the frames were exported; each row's latest activity is some minutes before it.</summary>
    private static readonly DateTimeOffset AllThreadsNoon = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    // The frame's side panel and pill are drawn as it draws them: the panel leaves out four of the six threads, and the pill
    // says 1 while two rows need the user (the frame's own difference).
    private static FakeWorld WithAllThreads(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace, new AllThreadsSelected());
        AllThreadsRow[] rows =
        [
            new(MainThread, "Model calls behind a Provider", ProjectSaffron, ThreadState.NeedsYou, ThreadStateReason.Approval, AllThreadsNoon.AddMinutes(-40), new AllThreadsStep(2, "developer"), Asks: WaitingFor.Command),
            new(CoverPhotoThread, "Cover photo for the spring issue", null, ThreadState.NeedsYou, ThreadStateReason.HeldSend, AllThreadsNoon.AddMinutes(-30)),
            // The frame names no agent in this row's sentence; the name here is only what the engine would send.
            new(StorageMeterThread, "Tighten the storage meter copy", ProjectNotes, ThreadState.Failed, ThreadStateReason.None, AllThreadsNoon.AddMinutes(-20), new AllThreadsStep(1, "developer"), RunErrorKind.ProviderError, CanRetry: true),
            new(WorkflowFileThread, "Document the workflow file", ProjectSaffron, ThreadState.Working, ThreadStateReason.None, AllThreadsNoon.AddMinutes(-2), new AllThreadsStep(1, "technical-writer")),
            new(QueuedThread, "Infosec sweep of the provider layer", ProjectSaffron, ThreadState.Queued, ThreadStateReason.None, AllThreadsNoon.AddMinutes(-10)),
            new(PrintOrderThread, "Print order question", null, ThreadState.Done, ThreadStateReason.None, AllThreadsNoon.AddMinutes(-60)),
        ];
        foreach (AllThreadsRow row in rows)
        {
            AddListedThread(world, row);
        }

        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(MainThread, rows[0].Title, rows[0].State, rows[0].Reason), ProjectSaffron, 0),
            new ThreadRowChanged(new ThreadRow(WorkflowFileThread, rows[3].Title, rows[3].State, rows[3].Reason), ProjectSaffron, 1),
            new NeedsYouChanged([MainThread]));
        world.Workspace.PublishAllThreads(new AllThreadsReset(rows, RunSettings.DefaultCap));
        return world;
    }

    private static FakeWorld WithNoneDone(TimeProvider? time)
    {
        FakeWorld world = WithAllThreads(time);
        world.Workspace.PublishAllThreads(new AllThreadsRowRemoved(PrintOrderThread));
        return world;
    }

    private static FakeWorld WithQueuedThreadOpen(TimeProvider? time)
    {
        FakeWorld world = WithAllThreads(time);
        world.Workspace.Publish(new SelectionChanged(new ThreadSelected(QueuedThread)));
        return world;
    }

    /// <summary>The queued thread and an older one are from the last run, and paused; the third was started in this one. The user stopped a fourth.</summary>
    private static FakeWorld WithPausedThreads(TimeProvider? time)
    {
        FakeWorld world = WithAllThreads(time);
        AllThreadsRow queued = world.Workspace.AllThreads.Single(row => row.Id == QueuedThread) with { QueueBlock = SendBlock.PausedSinceReopened };
        AllThreadsRow[] rows =
        [
            queued,
            queued with { Id = PausedThread, Title = "Sort the export menu by last use", ProjectId = ProjectNotes, LatestActivity = AllThreadsNoon.AddMinutes(-15) },
            queued with { Id = WaitingThread, Title = "Plan the autumn issue", ProjectId = null, LatestActivity = AllThreadsNoon.AddMinutes(-1), QueueBlock = SendBlock.None },

            // Not queued: the user stopped it, so it is under Done with the square (feature 0047, DQ-261).
            new(StoppedThread, "Rename the export menu", ProjectNotes, ThreadState.Stopped, ThreadStateReason.None, AllThreadsNoon.AddMinutes(-50), new AllThreadsStep(1, "developer"), StoppedByUser: true),
        ];
        foreach (AllThreadsRow row in rows)
        {
            AddListedThread(world, row);
        }

        world.Workspace.PublishAllThreads([.. rows.Select(row => new AllThreadsRowChanged(row))]);
        return world;
    }

    private static FakeWorld WithPausedThreadOpen(TimeProvider? time)
    {
        FakeWorld world = WithPausedThreads(time);
        world.Workspace.Publish(new SelectionChanged(new ThreadSelected(QueuedThread)));
        return world;
    }

    /// <summary>The thread behind <paramref name="row"/>, in the same state, with its task and what that state shows.</summary>
    private static void AddListedThread(FakeWorld world, AllThreadsRow row)
    {
        ThreadLocation location = row.ProjectId is string project
            ? new ThreadLocation(ThreadLocationKind.Project, project)
            : new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad");
        bool asks = row is { State: ThreadState.NeedsYou, Reason: ThreadStateReason.Approval };
        SendBlock block = row.State switch
        {
            ThreadState.Queued => SendBlock.Queued,
            ThreadState.Working => SendBlock.ThreadBusy,
            _ when asks => SendBlock.AwaitingApproval,
            _ => SendBlock.None,
        };
        List<ThreadItem> items = [new UserMessageItem(1, row.Title)];
        if (asks)
        {
            items.Add(ToolCall(2, "Bash", ToolKind.Command, AllThreadsCommand, ToolCallStatus.WaitingForYou));
        }

        if (row.Failure is RunErrorKind failure)
        {
            items.Add(new RunErrorItem(2, failure, row.CanRetry, RetryAfter: null));
        }

        world.Threads.AddThread(
            new ThreadHeader(row.Id, row.Title, location, row.State, row.Reason, CanPause: asks || row.State == ThreadState.Working),
            items,
            new ComposerState(block, ReplyChips, row.QueueBlock),
            failure: row.Failure is RunErrorKind kind ? new FailureCard(kind, row.CanRetry, RetryAfter: null, ToolCallsFinished: 0) : null,
            waiting: asks
                ? [new ApprovalCard(RequestSeq: 3, CallSeq: 2, "Bash", ToolKind.Command, AllThreadsCommand, Reason: null, EveryCommandAsks, ApprovalOfferKind.Exact, OfferLabel: null, MoreWaiting: 0)]
                : null);
    }
}
