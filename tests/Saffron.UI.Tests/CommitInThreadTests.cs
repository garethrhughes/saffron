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
    private static ThreadViewModel Shown(Harness harness, ChangesPanelState? panel = null)
    {
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread, panel);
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

    [Fact]
    public async Task A_thread_opened_already_done_does_not_open_its_panel_by_itself()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived && !thread.Commit.IsDrafting);

        harness.Ui.Run(() => thread.IsPanelOpen).ShouldBeFalse();
    }

    [Fact]
    public async Task A_scratchpad_thread_keeps_the_diff_and_never_reads_a_commit()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ChangesScratchpad)!);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));

        harness.Ui.Run(() => (thread.ChangesButtonText, thread.ShowsCommit, thread.ShowsChangesList)).ShouldBe((ChangesSentences.ChangesButton, false, true));
        harness.World.Commits.Requests.ShouldBeEmpty();
        harness.World.CommitDrafts.Asked.ShouldBeEmpty();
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
    }
}
