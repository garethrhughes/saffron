using Saffron.Contracts.Commits;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0036 (slice 5c) as a thread carries it: the pull request's change reaches the Commit panel at once (AC-10, AC-11); the
/// transcript's rows for an opened pull request and for the merge watch's outcome (DQ-255, DQ-257); and the composer once the
/// worktree is removed (AC-12).
/// </summary>
public sealed class PullRequestInThreadTests
{
    private static readonly PullRequestView Open12 = new(12, "github.com", Draft: false, AlreadyOpen: false, ChecksLine.Waiting, MergeWatchLine.Off);

    private static ThreadViewModel Shown(Harness harness)
    {
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);
        harness.Ui.Post(() => thread.Activate());
        return thread;
    }

    [Fact]
    public async Task A_pull_request_change_shows_on_the_commit_panel_at_once()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        world.Threads.Publish(Fixtures.MainThread, new PullRequestChanged(Open12 with { Checks = new ChecksLine(ChecksStatus.Passed, 3, 3, 0, 0, []) }));
        await harness.Ui.Until(() => thread.Commit.HasPullRequest);

        harness.Ui.Run(() => (thread.Commit.PullRequestLinkText, thread.Commit.ChecksText)).ShouldBe(("#12 on GitHub", "All 3 checks passed"));
    }

    /// <summary>Issue #53: the panel's read of the commit began before the change and ended after it, so what it read is older than the change.</summary>
    [Fact]
    public async Task A_read_that_began_before_a_pull_request_change_does_not_take_it_away()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Commits.ReadHold = read;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await world.Commits.ReadHeld.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        world.Threads.Publish(Fixtures.MainThread, new PullRequestChanged(Open12 with { Checks = new ChecksLine(ChecksStatus.Passed, 3, 3, 0, 0, []) }));
        await harness.Ui.Until(() => thread.Commit.HasPullRequest);
        read.SetResult();
        await harness.Ui.Until(() => thread.Commit.HasArrived);

        harness.Ui.Run(() => (thread.Commit.PullRequestLinkText, thread.Commit.ChecksText)).ShouldBe(("#12 on GitHub", "All 3 checks passed"));
    }

    /// <summary>The other side of issue #53: a read that begins after a change knows at least as much, so what it says is shown.</summary>
    [Fact]
    public async Task A_read_that_began_after_a_pull_request_change_is_shown()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Commit.HasArrived);
        world.Threads.Publish(Fixtures.MainThread, new PullRequestChanged(Open12));
        await harness.Ui.Until(() => thread.Commit.HasPullRequest);

        world.Commits.Change(Fixtures.MainThread, state => state with
        {
            PullRequest = state.PullRequest with { Opened = Open12 with { Checks = new ChecksLine(ChecksStatus.Passed, 3, 3, 0, 0, []) } },
        });
        await harness.Ui.RunAsync(thread.Commit.RefreshAsync);

        harness.Ui.Run(() => thread.Commit.ChecksText).ShouldBe("All 3 checks passed");
    }

    [Fact]
    public async Task An_opened_pull_request_draws_a_row_with_its_number()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        world.Threads.Publish(Fixtures.MainThread, new ItemsAppended(
            [new PullRequestItem(world.Threads.NextSeq(Fixtures.MainThread), 12, "github.com", Draft: true, AlreadyOpen: false, DateTimeOffset.UnixEpoch)]));
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<PullRequestRow>().Any());

        PullRequestRow row = harness.Ui.Run(() => thread.Rows.Rows.OfType<PullRequestRow>().Single());
        (row.Opened, row.Draft).ShouldBe(("Opened pull request #12", true));
    }

    [Fact]
    public async Task A_pull_request_found_already_open_says_so_in_its_row()
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        world.Threads.Publish(Fixtures.MainThread, new ItemsAppended(
            [new PullRequestItem(world.Threads.NextSeq(Fixtures.MainThread), 7, "github.com", Draft: false, AlreadyOpen: true, DateTimeOffset.UnixEpoch)]));
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<PullRequestRow>().Any());

        harness.Ui.Run(() => thread.Rows.Rows.OfType<PullRequestRow>().Single().Opened).ShouldBe("Pull request #7 was already open: it is this thread's now");
    }

    [Theory]
    [InlineData(MergeWatchStatus.Removed, true, "Merged: the worktree and its local branch were removed", false)]
    [InlineData(MergeWatchStatus.Removed, false, "Merged: the worktree was removed", false)]
    [InlineData(MergeWatchStatus.KeptClosedUnmerged, false, "Closed without merging: the worktree is kept", true)]
    public async Task The_merge_watchs_outcome_draws_a_row_saying_what_happened(MergeWatchStatus outcome, bool branchDeleted, string said, bool kept)
    {
        FakeWorld world = Fixtures.Create(Fixtures.WsDone)!;
        using Harness harness = new(world);
        using ThreadViewModel thread = Shown(harness);
        await harness.Ui.Until(() => thread.Title.Length > 0);

        world.Threads.Publish(Fixtures.MainThread, new ItemsAppended(
            [new MergeOutcomeItem(world.Threads.NextSeq(Fixtures.MainThread), outcome, branchDeleted, DateTimeOffset.UnixEpoch)]));
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<MergeOutcomeRow>().Any());

        MergeOutcomeRow row = harness.Ui.Run(() => thread.Rows.Rows.OfType<MergeOutcomeRow>().Single());
        (row.Outcome, row.Kept).ShouldBe((said, kept));
    }

    [Fact]
    public void A_thread_whose_worktree_was_removed_says_it_can_be_read_but_not_sent_more() =>
        RunSentences.ForBlock(SendBlock.WorktreeRemoved, ProviderWords.Unknown)
            .ShouldBe("This thread's worktree was removed when its pull request merged. You can read it, but not send it more.");
}
