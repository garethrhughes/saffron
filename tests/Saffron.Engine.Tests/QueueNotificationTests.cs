using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Notifications;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0037, where the queue meets the notifications (AC-4, AC-5, AC-6, AC-14, AC-15): a queued thread that fails says so once, one that
/// waits or begins sends nothing, and a quit closes the notifier only when the loop can send no more.
/// </summary>
public sealed class QueueNotificationTests : IAsyncDisposable
{
    private readonly ShiftableTimeProvider _time = new();
    private readonly QueueWorld _world;

    public QueueNotificationTests() => _world = new QueueWorld(_time);
    private readonly SemaphoreSlim _settled = new(0);

    private static CancellationToken Token => QueueWorld.Token;

    private EngineFixture Fixture => _world.Fixture;

    private RecordingNotifier Notifier => _world.Fixture.Notifier;

    public async ValueTask DisposeAsync()
    {
        await _world.DisposeAsync();
        _settled.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_queued_thread_whose_folder_is_gone_sends_failed_once_after_the_store_holds_it(bool byUser)
    {
        (ThreadId first, ThreadId gone) = await GoneAsync();
        List<string> states = [];
        Notifier.BeforeSend = (thread, _) =>
        {
            if (thread == gone)
            {
                states.Add(_world.Stored(gone));
            }
        };

        await FailAsync(first, gone, byUser);

        Notifier.Sent.Where(sent => sent.Thread == gone).ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Failed);
        states.ShouldBe(["failed"]);
        Notifier.Showing.ShouldContain(up => up.Thread == gone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failure_the_store_refuses_sends_none_and_the_one_it_takes_later_sends_one(bool byUser)
    {
        (ThreadId first, ThreadId gone) = await GoneAsync();
        Fixture.Signals.NotificationSettled = () => _settled.Release();
        _world.Store.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Failed);

        await FailAsync(first, gone, byUser);

        // Two are over: the first thread's Finished (or, by hand, only this one) and the failure's, which was dropped.
        for (int settled = byUser ? 1 : 2; settled > 0; settled--)
        {
            (await _settled.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        }

        _world.Stored(gone).ShouldBe("queued");
        Notifier.Sent.ShouldNotContain(sent => sent.Thread == gone);

        _world.Store.FailWrite = null;
        (await _world.Threads.StartNowAsync(gone, Token)).ShouldBe(SendBlock.None);
        Notifier.Sent.Where(sent => sent.Thread == gone).ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Failed);
    }

    [Fact]
    public async Task A_thread_that_waits_sends_nothing_and_its_begin_withdraws_what_an_earlier_run_left()
    {
        await _world.StartAsync();
        await Fixture.Engine.RunSettings.SetRunningCapAsync(1, Token);
        await _world.PassAsync(2);
        await _world.WorkingAsync("One");
        await _world.QueuedAsync("Two");

        // The store keeps the time to the millisecond: two of the same one are taken by id, in either order, after a restart.
        _time.Advance(TimeSpan.FromSeconds(1));
        ThreadId byHand = await _world.QueuedAsync("Three");
        await Fixture.CloseAsync();
        Notifier.Withdrawn.ShouldBeEmpty();
        TurnGate begun = _world.HoldNextTurn();

        // Resumed, the next run begins Two; Three is begun by hand. The working one, stopped by the quit, is left alone.
        await _world.StartAsync();
        Notifier.Withdrawn.ShouldBeEmpty();
        await _world.Threads.ResumeQueueAsync(Token);
        await QueueWorld.WithinAsync(begun.Reached, "the turn the queue began");
        Notifier.Withdrawn.ShouldBe([NotificationSlots.EarlierRun]);
        TurnGate now = _world.HoldNextTurn();
        (await _world.Threads.StartNowAsync(byHand, Token)).ShouldBe(SendBlock.None);
        await QueueWorld.WithinAsync(now.Reached, "the turn begun by hand");

        Notifier.Withdrawn.ShouldBe([NotificationSlots.EarlierRun, NotificationSlots.EarlierRun]);
        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task Quitting_while_the_queue_sends_a_notification_closes_them_after_it()
    {
        // The recording notifier keeps no memory of its close, so one sent after it would stay up.
        (ThreadId first, ThreadId gone) = await GoneAsync();
        TaskCompletionSource sending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource letGo = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Notifier.BeforeSend = (thread, _) =>
        {
            if (thread == gone)
            {
                sending.SetResult();
                Patience.Block(letGo.Task, "the notification was let go", Token);
            }
        };
        Fixture.Signals.QueueEndAwaited = () => waits.TrySetResult();
        await _world.EndAsync(first);
        await QueueWorld.WithinAsync(sending.Task, "the queue's notification");

        Task close = Fixture.CloseAsync();
        try
        {
            await QueueWorld.WithinAsync(waits.Task, "the quit to wait for the loop");
        }
        finally
        {
            letGo.SetResult();
        }

        await QueueWorld.WithinAsync(close, "the quit");
        Notifier.Sent.ShouldContain(sent => sent.Thread == gone);
        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_quit_given_up_while_it_waits_for_the_queue_still_takes_the_notifications_down()
    {
        (ThreadId first, _) = await GoneAsync();
        (Task reached, TaskCompletionSource release) = _world.HoldWriteTo(ThreadState.Failed);
        await _world.EndAsync(first);
        await reached;
        await Notifier.SentAsync(1, Token);
        bool closed = false;
        Notifier.OnClose = () => closed = true;
        using CancellationTokenSource patience = new();
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.QueueEndAwaited = () => waits.TrySetResult();

        Task stop = Fixture.Engine.StopAsync(patience.Token);
        await QueueWorld.WithinAsync(waits.Task, "the quit to wait for the loop");
        closed.ShouldBeFalse();
        await patience.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => stop);
        release.SetResult();

        closed.ShouldBeTrue();
        Notifier.Showing.ShouldBeEmpty();
        await Fixture.Store.DisposeAsync();
    }

    [Fact]
    public async Task An_answer_to_the_commands_card_the_store_refuses_leaves_its_notification_to_be_withdrawn_later()
    {
        await _world.StartAsync();
        (string project, string folder) = await _world.ProjectAsync();
        WorkflowFiles.Write(Path.Combine(folder, Contracts.Hosting.AppIdentity.ProjectFolderName, "commands.yml"), "check: \"true\"\n");
        ThreadId thread = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Checkout, null));
        await Notifier.SentAsync(1, Token);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        long asked = view.Gate!.RequestSeq;
        _world.Store.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any();

        (await _world.Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.NotNow), Token)).ShouldBe(SendBlock.NotSaved);
        Notifier.Showing.ShouldHaveSingleItem().Thread.ShouldBe(thread);

        // Answered again, and taken: the card is answered, and so its notification goes.
        _world.Store.FailWrite = null;
        _world.HoldNextTurn();
        (await _world.Threads.AnswerGateAsync(thread, asked, new GateAnswer(GateAnswers.NotNow), Token)).ShouldBe(SendBlock.None);
        Notifier.Showing.ShouldBeEmpty();
    }

    /// <summary>Two threads working, the cap, and one queued behind them whose worktree is gone.</summary>
    private async Task<(ThreadId First, ThreadId Gone)> GoneAsync()
    {
        await _world.StartAsync();
        (string project, _) = await _world.ProjectAsync();
        ThreadId first = await _world.WorkingAsync("One");
        await _world.WorkingAsync("Two");
        ThreadId gone = await _world.StartAsync(new ProjectSource(project), "The task", new Placement(WorkspaceKind.Worktree, "main"));
        await _world.PassAsync(2);
        Directory.Delete(Fixture.Paths.WorktreeDirectory(project, gone.Value), recursive: true);
        return (first, gone);
    }

    /// <summary>The thread's turn to begin comes: the loop's, once the first thread ends, or the user's own.</summary>
    private async Task FailAsync(ThreadId first, ThreadId gone, bool byUser)
    {
        if (byUser)
        {
            await _world.Threads.StartNowAsync(gone, Token);
            return;
        }

        int passes = _world.Passes;
        await _world.EndAsync(first);
        await _world.PassAsync(passes + 1);
    }
}
