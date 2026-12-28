using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0037, AC-12: which group a thread is in, the order inside it, its button, and what each filter shows (ADR 0077, point 12).</summary>
public sealed class AllThreadsGroupsTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    internal static AllThreadsRow Row(string id, ThreadState state, int minutesAgo = 0, bool canRetry = false, bool byUser = false) =>
        new(new ThreadId(id), "Title " + id, null, state, ThreadStateReason.None, Noon.AddMinutes(-minutesAgo), CanRetry: canRetry, StoppedByUser: byUser);

    private static string Order(AllThreadsGroup group, IReadOnlyList<ThreadId> waiting, params AllThreadsRow[] rows) =>
        string.Join(",", AllThreadsGroups.InOrder(group, rows, waiting).Select(row => row.Id.Value));

    [Theory]
    [InlineData(ThreadState.NeedsYou, AllThreadsGroup.NeedsYou)]
    [InlineData(ThreadState.Failed, AllThreadsGroup.NeedsYou)]
    [InlineData(ThreadState.Stopped, AllThreadsGroup.NeedsYou)]
    [InlineData(ThreadState.Working, AllThreadsGroup.Working)]
    [InlineData(ThreadState.Queued, AllThreadsGroup.Queued)]
    [InlineData(ThreadState.Done, AllThreadsGroup.Done)]
    [InlineData(ThreadState.Draft, null)]
    public void Each_state_has_its_group_and_a_draft_has_none(ThreadState state, AllThreadsGroup? group)
    {
        AllThreadsGroups.Of(Row("a", state)).ShouldBe(group);
    }

    [Fact]
    public void A_thread_the_user_stopped_is_done_and_one_saffron_stopped_or_the_user_paused_needs_the_user()
    {
        // Feature 0047, DQ-261.
        AllThreadsRow stopped = Row("stopped", ThreadState.Stopped, 5, byUser: true);
        AllThreadsGroups.Of(stopped).ShouldBe(AllThreadsGroup.Done);
        AllThreadsGroups.ActionOf(stopped).ShouldBe(AllThreadsAction.Open);
        AllThreadsGroups.Of(Row("saffron", ThreadState.Stopped)).ShouldBe(AllThreadsGroup.NeedsYou);
        AllThreadsGroups.Of(Row("paused", ThreadState.Stopped) with { Reason = ThreadStateReason.Paused }).ShouldBe(AllThreadsGroup.NeedsYou);

        AllThreadsRow[] rows = [Row("old", ThreadState.Done, 9), stopped, Row("new", ThreadState.Done, 1), Row("failed", ThreadState.Failed)];
        Order(AllThreadsGroup.Done, [], rows).ShouldBe("new,stopped,old");
        Order(AllThreadsGroup.NeedsYou, [], rows).ShouldBe("failed");
    }

    [Fact]
    public void Needs_you_lists_the_longest_waiting_first_then_failed_and_stopped_latest_first()
    {
        Order(
            AllThreadsGroup.NeedsYou,
            [new ThreadId("w2"), new ThreadId("w1")],
            Row("done", ThreadState.Done), Row("stopped", ThreadState.Stopped, 5), Row("w1", ThreadState.NeedsYou, 50), Row("failed", ThreadState.Failed, 1), Row("w2", ThreadState.NeedsYou, 2))
            .ShouldBe("w2,w1,failed,stopped");
    }

    [Fact]
    public void A_waiting_thread_the_waiting_list_does_not_name_yet_comes_after_those_it_does()
    {
        Order(AllThreadsGroup.NeedsYou, [new ThreadId("named")], Row("late", ThreadState.NeedsYou, 1), Row("early", ThreadState.NeedsYou, 9), Row("named", ThreadState.NeedsYou))
            .ShouldBe("named,early,late");
    }

    [Theory]
    [InlineData(AllThreadsGroup.Working, ThreadState.Working, "new,tie-a,tie-b,old")]
    [InlineData(AllThreadsGroup.Done, ThreadState.Done, "new,tie-a,tie-b,old")]
    [InlineData(AllThreadsGroup.Queued, ThreadState.Queued, "old,tie-a,tie-b,new")]
    public void Working_and_done_are_latest_first_and_the_queue_is_oldest_first(AllThreadsGroup group, ThreadState state, string order)
    {
        Order(group, [], Row("tie-b", state, 5), Row("old", state, 9), Row("new", state, 1), Row("tie-a", state, 5)).ShouldBe(order);
    }

    [Theory]
    [InlineData(ThreadState.NeedsYou, false, AllThreadsAction.Review)]
    [InlineData(ThreadState.Failed, true, AllThreadsAction.Retry)]
    [InlineData(ThreadState.Failed, false, AllThreadsAction.Open)]
    [InlineData(ThreadState.Stopped, false, AllThreadsAction.Open)]
    [InlineData(ThreadState.Working, false, AllThreadsAction.Open)]
    [InlineData(ThreadState.Queued, false, AllThreadsAction.StartNow)]
    [InlineData(ThreadState.Done, false, AllThreadsAction.Open)]
    public void A_rows_button_follows_its_state(ThreadState state, bool canRetry, AllThreadsAction action)
    {
        AllThreadsGroups.ActionOf(Row("a", state, canRetry: canRetry)).ShouldBe(action);
    }

    [Theory]
    [InlineData(AllThreadsFilter.All, "NeedsYou,Working,Queued,Done")]
    [InlineData(AllThreadsFilter.NeedsYou, "NeedsYou")]
    [InlineData(AllThreadsFilter.Working, "Working")]
    [InlineData(AllThreadsFilter.Done, "Done")]
    public void A_filter_shows_the_group_it_names_and_all_shows_every_group(AllThreadsFilter filter, string groups)
    {
        string.Join(",", Enum.GetValues<AllThreadsGroup>().Where(group => AllThreadsGroups.Shows(filter, group))).ShouldBe(groups);
    }
}
