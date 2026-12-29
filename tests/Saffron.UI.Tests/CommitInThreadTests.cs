using Saffron.Contracts.Commits;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Commits;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The Commit panel as a thread carries it (feature 0020, AC-3, AC-7 and AC-9; frame WsDone): the header's button says Commit while
/// the thread offers one, the panel's Changes view shows the Commit panel until View the whole diff, a thread seen working that
/// reaches Done opens on its commit, a Scratchpad thread keeps the diff, and a commit's row in the transcript.
/// </summary>
public sealed class CommitInThreadTests
{
    private TaskCompletionSource? _held;

    private static ThreadViewModel Shown(Harness harness, ChangesPanelState? panel = null, ThreadId? id = null)
    {
        ThreadViewModel thread = new(harness.Services, id ?? Fixtures.MainThread, panel);
        harness.Ui.Post(() => thread.Activate());
        return thread;
    }

    [Fact]
    public async Task A_done_thread_with_changes_says_commit_on_its_button_and_its_panel_shows_the_commit()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived && !thread.Commit.IsDrafting);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.Commit.Message.Length > 0);

        harness.Ui.Run(() => (thread.ChangesButtonText, thread.ShowsCommit, thread.ShowsChangesList, thread.Commit.Message))
            .ShouldBe((CommitSentences.Title, true, false, Fixtures.WsDoneMessage));
    }

    [Fact]
    public async Task View_the_whole_diff_shows_the_diff_and_the_header_button_goes_back_to_the_commit()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Post(() => thread.Commit.ViewWholeDiffCommand.Execute(null));
        harness.Ui.Run(() => (thread.ShowsCommit, thread.ShowsChangesList)).ShouldBe((false, true));

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsChangesOpen, thread.ShowsCommit)).ShouldBe((true, true));
    }

    [Fact]
    public async Task A_thread_seen_working_that_reaches_done_with_changes_opens_on_its_commit()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.Working);
        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(done));
        await harness.Ui.Until(() => thread.ShowsCommit);

        harness.Ui.Run(() => (thread.IsChangesOpen, thread.ChangesButtonText)).ShouldBe((true, CommitSentences.Title));
    }

    /// <summary>
    /// The same with a workflow's report, which makes the panel "offered" while the thread still works (the review of feature 0049): what
    /// the end adds changes no yes to a no, and the panel opens on it all the same, with a draft.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task With_a_report_there_already_the_end_of_the_thread_opens_its_commit(bool leftFromBefore, bool publishStop)
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        ThreadHeader ended = publishStop ? done with { State = ThreadState.NeedsYou, Reason = ThreadStateReason.HeldPublish, PublishStep = "publish" } : done;
        CommitState state = await world.Commits.ReadStateAsync(Fixtures.MainThread, TestContext.Current.CancellationToken);
        world.Commits.Set(publishStop ? state with { Files = [], PublishStep = "publish" } : state);
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        StagesView report = StagesView.None with { ReportPath = "/data/reports/0123/report.md" };
        if (leftFromBefore)
        {
            world.Stages.Publish(Fixtures.MainThread, report);
        }

        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.Working);
        if (!leftFromBefore)
        {
            world.Stages.Publish(Fixtures.MainThread, report);
        }

        await harness.Ui.Until(() => thread.Commit.HasReport);
        harness.Ui.Run(() => (thread.IsPanelOpen, thread.ChangesButtonText)).ShouldBe((false, CommitSentences.Title));

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(ended));
        await harness.Ui.Until(() => thread.State == ended.State);
        await harness.Ui.RunAsync(() => thread.CommitRead);

        harness.Ui.Run(() => (thread.ShowsCommit, thread.Commit.IsDrafting || thread.Commit.DraftLine == CommitSentences.Drafted)).ShouldBe((true, !publishStop));
    }

    /// <summary>The same with the panel open on the whole diff, seen while the thread still worked: the end goes to the commit.</summary>
    [Fact]
    public async Task The_end_of_the_thread_goes_from_the_whole_diff_to_its_commit_with_a_report_there_already()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        world.Stages.Publish(Fixtures.MainThread, StagesView.None with { ReportPath = "/data/reports/0123/report.md" });
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness, new ChangesPanelState { IsOpen = true });
        await harness.Ui.Until(() => thread.State == ThreadState.Working && thread.ShowsCommit);
        harness.Ui.Post(() => thread.Commit.ViewWholeDiffCommand.Execute(null));

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(done));
        await harness.Ui.Until(() => thread.State == ThreadState.Done);
        await harness.Ui.RunAsync(() => thread.CommitRead);

        harness.Ui.Run(() => (thread.ShowsCommit, thread.Commit.IsDrafting || thread.Commit.DraftLine == CommitSentences.Drafted)).ShouldBe((true, true));
    }

    /// <summary>A report alone is offered, but there is nothing to commit or publish: the end of the thread opens nothing.</summary>
    [Fact]
    public async Task A_report_alone_opens_no_panel_at_the_end_of_the_thread()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Commits.Set(await world.Commits.ReadStateAsync(Fixtures.MainThread, TestContext.Current.CancellationToken) with { Files = [] });
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        world.Stages.Publish(Fixtures.MainThread, StagesView.None with { ReportPath = "/data/reports/0123/report.md" });
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.Working && thread.Commit.HasReport);

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(done));
        await harness.Ui.Until(() => thread.State == ThreadState.Done);
        await harness.Ui.RunAsync(() => thread.CommitRead);

        harness.Ui.Run(() => (thread.Commit.IsOffered, thread.Commit.HasChanges, thread.IsPanelOpen)).ShouldBe((true, false, false));
    }

    /// <summary>
    /// A second read overtakes the one the thread's end began: the panel opens on what the newer one says, once. Closed by the user, it stays
    /// closed when the first one ends after all.
    /// </summary>
    [Fact]
    public async Task A_read_that_overtakes_the_one_of_the_threads_end_opens_the_commit_once()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = await EndingAsync(harness);

        await harness.Ui.RunAsync(thread.Commit.RefreshAsync);
        harness.Ui.Run(() => thread.ShowsCommit).ShouldBeTrue();
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();

        await LetEndAsync(harness, thread);
        await harness.Ui.RunAsync(thread.Commit.RefreshAsync);
        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();
    }

    /// <summary>The second read fails, and says nothing: the panel opens on the first one's word.</summary>
    [Fact]
    public async Task A_second_read_that_fails_leaves_the_panel_to_the_first()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = await EndingAsync(harness);
        harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");
        await harness.Ui.RunAsync(thread.Commit.RefreshAsync);
        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();

        await LetEndAsync(harness, thread);

        harness.Ui.Run(() => thread.ShowsCommit).ShouldBeTrue();
    }

    /// <summary>Sent on before its end was read: that end opens nothing any more, whichever read is shown next.</summary>
    [Fact]
    public async Task A_thread_sent_on_before_its_end_was_read_opens_no_panel()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = await EndingAsync(harness);
        harness.World.Threads.Publish(Fixtures.MainThread, new HeaderChanged(harness.World.Threads.HeaderOf(Fixtures.MainThread)! with { State = ThreadState.Working }));
        await harness.Ui.Until(() => thread.State == ThreadState.Working);

        await LetEndAsync(harness, thread);
        await harness.Ui.RunAsync(thread.Commit.RefreshAsync);

        harness.Ui.Run(() => (thread.Commit.HasChanges, thread.IsPanelOpen)).ShouldBe((true, false));
    }

    /// <summary>A thread seen working that has come to its end, whose read is held.</summary>
    private async Task<ThreadViewModel> EndingAsync(Harness harness)
    {
        FakeWorld world = harness.World;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.Working);
        world.Commits.ReadHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _held = world.Commits.ReadHold;
        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(done));
        await world.Commits.ReadHeld.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        return thread;
    }

    private async Task LetEndAsync(Harness harness, ThreadViewModel thread)
    {
        _held!.SetResult();
        await harness.Ui.RunAsync(() => thread.CommitRead);
    }

    /// <summary>A report that comes while the thread works, with nothing to commit: the header's button and the open panel take it at once.</summary>
    [Fact]
    public async Task A_report_that_comes_while_the_thread_works_is_shown_at_once()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        world.Threads.AddThread(world.Threads.HeaderOf(Fixtures.MainThread)! with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness, new ChangesPanelState { IsOpen = true });
        await harness.Ui.Until(() => thread.State == ThreadState.Working && thread.Strip.HasArrived);
        List<string?> changed = [];
        harness.Ui.Post(() => thread.PropertyChanged += (_, change) => changed.Add(change.PropertyName));

        world.Stages.Publish(Fixtures.MainThread, StagesView.None with { ReportPath = "/data/reports/0123/report.md" });
        await harness.Ui.Until(() => thread.Commit.HasReport);

        harness.Ui.Run(() => changed.ToList()).ShouldContain(nameof(ThreadViewModel.ChangesButtonText));
        harness.Ui.Run(() => changed.ToList()).ShouldContain(nameof(ThreadViewModel.ShowsCommit));
    }

    /// <summary>A thread that ended with nothing to commit has had its look: what comes to be offered later opens nothing by itself.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_thread_that_ended_with_nothing_to_open_for_opens_no_panel_later(bool readFails)
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        CommitState state = await world.Commits.ReadStateAsync(Fixtures.MainThread, TestContext.Current.CancellationToken);
        world.Commits.Set(state with { Files = [] });
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.State == ThreadState.Working);
        world.Commits.ReadFailure = readFails ? new IOException("The fake was told to fail.") : null;
        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(done));
        await harness.Ui.Until(() => thread.State == ThreadState.Done);
        await harness.Ui.RunAsync(() => thread.CommitRead);

        world.Commits.ReadFailure = null;
        world.Commits.Set(state);
        await harness.Ui.RunAsync(thread.Commit.RefreshAsync);

        harness.Ui.Run(() => (thread.Commit.HasChanges, thread.IsPanelOpen)).ShouldBe((true, false));
    }

    /// <summary>Issue #65: the read after a run failed, so the panel has no commit to show; opening it reads again.</summary>
    [Fact]
    public async Task Opening_the_panel_reads_again_when_the_read_after_a_run_failed()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        world.Commits.ReadFailure = new IOException("The fake was told to fail.");
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);
        harness.Ui.Run(() => thread.Commit.IsOffered).ShouldBeFalse();
        world.Commits.ReadFailure = null;
        int reads = world.Commits.Reads;

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.ShowsCommit);

        harness.Ui.Run(() => (thread.ChangesButtonText, thread.Commit.HasChanges)).ShouldBe((CommitSentences.Title, true));
        world.Commits.Reads.ShouldBe(reads + 1);
    }

    [Fact]
    public async Task While_every_read_fails_the_open_panel_reads_once_each_time_it_is_opened()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        world.Commits.ReadFailure = new IOException("The fake was told to fail.");
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);
        int reads = world.Commits.Reads;

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Run(() => thread.Commit.ReadAgain).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        harness.Ui.Post(() => thread.ShowEventsViewCommand.Execute(null));
        harness.Ui.Post(() => thread.ShowChangesViewCommand.Execute(null));
        await harness.Ui.Run(() => thread.Commit.ReadAgain).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        world.Commits.Reads.ShouldBe(reads + 2);
    }

    [Fact]
    public async Task A_thread_opened_already_done_does_not_open_its_panel_by_itself()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);

        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();
    }

    [Fact]
    public async Task A_done_thread_opened_with_the_panel_closed_sends_no_diff_for_a_draft()
    {
        // Reviewer, Major 1: selecting a thread, or the app starting on one, never sends its diff; showing the commit does.
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);

        (harness.World.CommitDrafts.Asked.Count, harness.Ui.Run(() => thread.Commit.IsOffered)).ShouldBe((0, true));
    }

    [Fact]
    public async Task Disposing_the_thread_view_cancels_the_draft_it_asked_for()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        harness.World.CommitDrafts.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        harness.Ui.Post(thread.Dispose);

        harness.World.CommitDrafts.LastToken.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public async Task Opening_the_commit_asks_for_the_draft()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        harness.World.CommitDrafts.Asked.ShouldBe([Fixtures.MainThread]);
    }

    [Fact]
    public async Task Opening_the_commit_with_its_button_starts_a_draft_that_was_held()
    {
        // Feature 0037, AC-15: the button's accessibility action presses no key and no pointer button.
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = Shown(harness);
        harness.Ui.Post(thread.Commit.HoldDrafts);
        await harness.Ui.Until(() => thread.Commit.HasArrived);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Feature 0049, AC-15: paused with the panel open (a draft is made), sent on, and finished without the thread being left: the
    /// message is drafted from what there is then. A workflow's report, written during the second run, made the panel "offered"
    /// before there was anything to commit; the end of the thread then changed nothing the panel was told of, and none was drafted.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_thread_paused_and_sent_on_drafts_a_message_when_it_finishes(bool writesReport)
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.Commit.DraftLine == CommitSentences.Drafted);
        await PublishAsync(done with { State = ThreadState.Stopped, Reason = ThreadStateReason.Paused });
        await harness.Ui.Until(() => thread.Commit.DraftLine == CommitSentences.Drafted);
        int before = world.CommitDrafts.Asked.Count;

        await PublishAsync(done with { State = ThreadState.Working, Reason = ThreadStateReason.None });
        if (writesReport)
        {
            world.Stages.Publish(Fixtures.MainThread, StagesView.None with { ReportPath = "/data/reports/0123/report.md" });
            await harness.Ui.Until(() => thread.Commit.HasReport);
        }

        world.CommitDrafts.Draft = "What the second run did";
        await PublishAsync(done);
        await harness.Ui.RunAsync(() => thread.CommitRead);

        // Set on the UI thread as the draft starts; what it asks of the service comes after, off that thread.
        harness.Ui.Run(() => thread.Commit.IsDrafting || thread.Commit.DraftLine == CommitSentences.Drafted).ShouldBeTrue();
        await harness.Ui.Until(() => !thread.Commit.IsDrafting);
        world.CommitDrafts.Asked.Count.ShouldBe(before + 1);
        harness.Ui.Run(() => (thread.ShowsCommit, thread.Commit.Message)).ShouldBe((true, "What the second run did"));

        async Task PublishAsync(ThreadHeader header)
        {
            world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(header));
            await harness.Ui.Until(() => thread.State == header.State);
        }
    }

    /// <summary>
    /// AC-15: nothing is sent for a draft while the panel is out of sight, though it is open: the window shows another destination, or
    /// Stages has the panel's place, as when a workflow is paused (a finished one leaves Stages for its commit). Coming back to it drafts.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_thread_that_finishes_while_its_panel_is_out_of_sight_drafts_only_once_it_is_seen(bool stages)
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        ThreadHeader done = world.Threads.HeaderOf(Fixtures.MainThread)!;
        world.Threads.AddThread(done with { State = ThreadState.Working }, [], new ComposerState(SendBlock.None, []));
        world.Stages.Publish(Fixtures.MainThread, StagesView.None with { IsWorkflow = stages });
        ThreadHeader ended = stages ? done with { State = ThreadState.Stopped, Reason = ThreadStateReason.Paused } : done;
        // Kept from answering, or it could be drafted before the look at it.
        world.CommitDrafts.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness, new ChangesPanelState { IsOpen = true });
        await harness.Ui.Until(() => thread.State == ThreadState.Working && thread.Strip.HasArrived);
        harness.Ui.Post(() =>
        {
            if (stages)
            {
                thread.OpenStages(null);
            }
            else
            {
                thread.SetInView(false);
            }
        });

        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(ended));
        await harness.Ui.Until(() => thread.State == ended.State);
        await harness.Ui.RunAsync(() => thread.CommitRead);
        harness.Ui.Run(() => (thread.ShowsCommit, thread.Commit.HasChanges, thread.Commit.IsDrafting, thread.Commit.DraftLine)).ShouldBe((true, true, false, string.Empty));

        harness.Ui.Post(() =>
        {
            thread.ShowConversation();
            thread.SetInView(true);
            thread.Commit.IsDrafting.ShouldBeTrue();
        });

        await world.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Save_report_names_the_report_by_its_file_alone()
    {
        // Infosec, M-1: the view carries the report's path in Saffron's store; the engine is given its file name, as it requires.
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        harness.World.Files.SaveAnswer = new ReportSaved(".saffron/reports/provider-interface.md");
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);

        harness.Ui.Post(() => thread.ApplyStages(StagesView.None with { ReportPath = "/home/u/.local/share/saffron/reports/0123/provider-interface.md" }));
        await harness.Ui.RunAsync(() => thread.Commit.SaveReportCommand.ExecuteAsync(null));

        harness.World.Files.Saves.Select(save => save.Report).ShouldBe(["provider-interface.md"]);
    }

    [Fact]
    public async Task A_scratchpad_thread_keeps_the_diff_and_never_reads_its_commit_state()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ChangesScratchpad)!);
        using ThreadViewModel thread = Shown(harness, id: Fixtures.OutlineThread);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Run(() => (thread.ChangesButtonText, thread.ShowsCommit, thread.ShowsChangesList)).ShouldBe((ChangesSentences.ChangesButton, false, true));
        await harness.Ui.Run(() => thread.CommitRead);
        (harness.World.Commits.Reads, harness.World.Commits.Requests.Count, harness.World.CommitDrafts.Asked.Count).ShouldBe((0, 0, 0));
    }

    [Fact]
    public async Task A_thread_with_no_commit_to_offer_keeps_the_diff()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        world.Commits.Set(CommitState.Without(Fixtures.MainThread, CommitUnavailable.NotARepository));
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Run(() => (thread.ChangesButtonText, thread.ShowsCommit)).ShouldBe((ChangesSentences.ChangesButton, false));
    }

    [Fact]
    public async Task A_commit_shows_in_the_transcript_as_its_row()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        world.Threads.Publish(Fixtures.MainThread, new ItemsAppended([new CommitItem(world.Threads.NextSeq(Fixtures.MainThread), "a1b2c3d", "Put model calls behind a Provider interface", "feat/provider-interface", WithoutReview: true, ChangedByHooks: true, DateTimeOffset.UnixEpoch)]));
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<CommitRow>().Any());

        CommitRow row = harness.Ui.Run(() => thread.Rows.Rows.OfType<CommitRow>().Single());
        (row.Committed, row.FirstLine, row.Branch, row.WithoutReview, row.ChangedByHooks)
            .ShouldBe(("Committed a1b2c3d", "Put model calls behind a Provider interface", "feat/provider-interface", "without review", "A hook changed this commit."));
        row.Steps.ShouldBe(string.Empty);
    }

    [Fact]
    public void A_commit_or_a_push_without_hooks_says_so_in_its_row()
    {
        CommitRow commit = new(new CommitItem(1, "a1b2c3d", "Put it", "feat/x", WithoutReview: true, ChangedByHooks: false, DateTimeOffset.UnixEpoch) { WithoutHooks = true }, "09:00");
        PushRow push = new(new PushItem(2, "origin", "feat/x", "feat/x", "a1b2c3d", HooksRan: false, SetUpstream: false, DateTimeOffset.UnixEpoch) { WithoutHooks = true }, "09:01");

        (commit.Marks, commit.AccessibleName).ShouldBe(("without review · without hooks", "Committed a1b2c3d, Put it, on feat/x, without review, without hooks, 09:00"));
        (push.WithoutHooks, push.AccessibleName).ShouldBe(("without hooks", "Pushed to origin as feat/x, a1b2c3d, without hooks, 09:01"));
    }

    [Fact]
    public async Task A_commits_row_says_which_steps_ran_on_what_was_committed()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        world.Threads.Publish(Fixtures.MainThread, new ItemsAppended([new CommitItem(world.Threads.NextSeq(Fixtures.MainThread), "a1b2c3d", "Put it", "feat/x", WithoutReview: false, ChangedByHooks: false, DateTimeOffset.UnixEpoch)
        {
            Steps = [new StepRan("developer", StepRanStatus.Ran), new StepRan("reviewer", StepRanStatus.Ran)],
        }]));
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<CommitRow>().Any());

        CommitRow row = harness.Ui.Run(() => thread.Rows.Rows.OfType<CommitRow>().Single());
        (row.Steps, row.AccessibleName.Contains(row.Steps, StringComparison.Ordinal)).ShouldBe(("Steps: developer ran, reviewer ran.", true));
    }
}
