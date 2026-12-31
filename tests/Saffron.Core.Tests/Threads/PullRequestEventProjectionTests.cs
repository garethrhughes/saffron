using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>
/// Feature 0036, AC-8, AC-10 and AC-12: the pull request's events as transcript rows and event-log lines. Codes, counts, flags, the
/// host and a short commit only: never a title, body, repository, address or check name (none is in an event to begin with).
/// </summary>
public sealed class PullRequestEventProjectionTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly string Head = new('a', 40);

    [Fact]
    public void An_opened_pull_request_is_its_row_and_its_log_line()
    {
        StoredEvent opened = Event(EventKinds.PullRequestOpened, $$"""{"host":"github.com","number":12,"draft":true,"head_commit":"{{Head}}","already_open":false}""");

        EventProjection.ToItem(opened).ShouldBe(new PullRequestItem(4, 12, "github.com", Draft: true, AlreadyOpen: false, At));
        EventProjection.ToRow(opened).Fields.ShouldBe(
        [
            new EventLogField("host", "github.com"),
            new EventLogField("number", "12"),
            new EventLogField("draft", "true"),
            new EventLogField("already_open", "false"),
            new EventLogField("head_commit", Head[..12]),
        ]);
    }

    [Fact]
    public void A_finished_wait_is_a_log_line_with_its_counts_and_no_row()
    {
        StoredEvent finished = Event(EventKinds.ChecksFinished, """{"conclusion":"failed","total":5,"passed":3,"failed":2,"running":0,"waited_ms":90000}""");

        EventProjection.ToItem(finished).ShouldBeNull();
        EventProjection.ToRow(finished).Fields.ShouldBe(
        [
            new EventLogField("conclusion", "failed"),
            new EventLogField("total", "5"),
            new EventLogField("passed", "3"),
            new EventLogField("failed", "2"),
            new EventLogField("running", "0"),
            new EventLogField("waited_ms", "90000"),
        ]);
    }

    [Fact]
    public void A_removal_after_the_merge_is_its_row_and_its_log_line()
    {
        StoredEvent removed = Event(EventKinds.WorktreeRemovedAfterMerge, """{"branch_deleted":true}""");

        EventProjection.ToItem(removed).ShouldBe(new MergeOutcomeItem(4, MergeWatchStatus.Removed, BranchDeleted: true, At));
        EventProjection.ToRow(removed).Fields.ShouldBe([new EventLogField("branch_deleted", "true")]);
    }

    [Theory]
    [InlineData(WorktreeKeptReasons.BranchMoved, MergeWatchStatus.KeptBranchMoved)]
    [InlineData(WorktreeKeptReasons.WorkTreeChanged, MergeWatchStatus.KeptWorkTreeChanged)]
    [InlineData(WorktreeKeptReasons.ClosedUnmerged, MergeWatchStatus.KeptClosedUnmerged)]
    [InlineData(WorktreeKeptReasons.WatchExpired, MergeWatchStatus.KeptWatchExpired)]
    [InlineData(WorktreeKeptReasons.RemovalFailed, MergeWatchStatus.KeptRemovalFailed)]
    [InlineData(WorktreeKeptReasons.HooksReachTree, MergeWatchStatus.KeptHooksReachTree)]
    [InlineData(WorktreeKeptReasons.FiltersReachTree, MergeWatchStatus.KeptFiltersReachTree)]
    [InlineData(WorktreeKeptReasons.SettingsInProject, MergeWatchStatus.KeptSettingsInProject)]
    [InlineData(WorktreeKeptReasons.HeadElsewhere, MergeWatchStatus.KeptHeadElsewhere)]
    public void Each_kept_reason_is_its_row_and_its_log_line(string reason, MergeWatchStatus status)
    {
        StoredEvent kept = Event(EventKinds.WorktreeKept, $$"""{"reason":"{{reason}}"}""");

        EventProjection.ToItem(kept).ShouldBe(new MergeOutcomeItem(4, status, BranchDeleted: false, At));
        EventProjection.ToRow(kept).Fields.ShouldBe([new EventLogField("reason", reason)]);
    }

    [Fact]
    public void The_three_rows_are_among_the_kinds_the_thread_view_pages()
    {
        EventKinds.Items.ShouldBeSubsetOf(EventKinds.Items);
        ((string[])[EventKinds.PullRequestOpened, EventKinds.WorktreeRemovedAfterMerge, EventKinds.WorktreeKept]).ShouldBeSubsetOf(EventKinds.Items);
        EventKinds.Items.ShouldNotContain(EventKinds.ChecksFinished);
    }

    private static StoredEvent Event(string kind, string payload) => new("t1", 4, null, kind, At, payload);
}
