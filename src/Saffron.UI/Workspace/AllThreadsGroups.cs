using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.UI.Workspace;

/// <summary>The groups of All threads, in the order the screen draws them (ADR 0077, point 12; WsAll).</summary>
public enum AllThreadsGroup
{
    NeedsYou,
    Working,
    Queued,
    Done,
}

/// <summary>The header's four filters (WsAll).</summary>
public enum AllThreadsFilter
{
    All,
    NeedsYou,
    Working,
    Done,
}

/// <summary>What a row's one button does.</summary>
public enum AllThreadsAction
{
    Review,
    Retry,
    Open,
    StartNow,
}

/// <summary>Where a thread stands on All threads (feature 0037, AC-12; ADR 0077, point 12). No view and no wording in it.</summary>
public static class AllThreadsGroups
{
    /// <summary>
    /// The thread's group; null for a draft, which is not a thread yet. One the user stopped waits on nothing, so it is Done; one that
    /// failed, that Saffron stopped or that the user paused is under Needs you (DQ-261). Only this line decides it.
    /// </summary>
    public static AllThreadsGroup? Of(AllThreadsRow row) => row.State switch
    {
        ThreadState.Stopped when row.StoppedByUser => AllThreadsGroup.Done,
        ThreadState.NeedsYou or ThreadState.Failed or ThreadState.Stopped => AllThreadsGroup.NeedsYou,
        ThreadState.Working => AllThreadsGroup.Working,
        ThreadState.Queued => AllThreadsGroup.Queued,
        ThreadState.Done => AllThreadsGroup.Done,
        _ => null,
    };

    /// <summary>Each filter shows the group it is named after; the frame draws none for Queued, so only All shows it (DQ-262).</summary>
    public static bool Shows(AllThreadsFilter filter, AllThreadsGroup group) => filter switch
    {
        AllThreadsFilter.NeedsYou => group == AllThreadsGroup.NeedsYou,
        AllThreadsFilter.Working => group == AllThreadsGroup.Working,
        AllThreadsFilter.Done => group == AllThreadsGroup.Done,
        _ => true,
    };

    public static AllThreadsAction ActionOf(AllThreadsRow row) => row.State switch
    {
        ThreadState.NeedsYou => AllThreadsAction.Review,
        ThreadState.Failed when row.CanRetry => AllThreadsAction.Retry,
        ThreadState.Queued => AllThreadsAction.StartNow,
        _ => AllThreadsAction.Open,
    };

    /// <summary>
    /// The group's threads in order: a waiting one by how long it has waited (<paramref name="needsYouOldestFirst"/>, the pill's
    /// own list; one it does not name yet after those it does), then failed and stopped, latest first; the queue oldest first;
    /// the others latest first. Threads of the same instant keep one order, by id.
    /// </summary>
    public static IReadOnlyList<AllThreadsRow> InOrder(AllThreadsGroup group, IEnumerable<AllThreadsRow> rows, IReadOnlyList<ThreadId> needsYouOldestFirst)
    {
        AllThreadsRow[] own = [.. rows.Where(row => Of(row) == group)];
        if (group == AllThreadsGroup.Queued)
        {
            return OldestFirst(own);
        }

        if (group != AllThreadsGroup.NeedsYou)
        {
            return LatestFirst(own);
        }

        Dictionary<ThreadId, int> places = [];
        foreach (ThreadId id in needsYouOldestFirst)
        {
            places.TryAdd(id, places.Count);
        }

        IEnumerable<AllThreadsRow> waiting = OldestFirst(own.Where(row => row.State == ThreadState.NeedsYou)).OrderBy(row => places.GetValueOrDefault(row.Id, int.MaxValue));
        return [.. waiting, .. LatestFirst(own.Where(row => row.State != ThreadState.NeedsYou))];
    }

    private static AllThreadsRow[] OldestFirst(IEnumerable<AllThreadsRow> rows) =>
        [.. rows.OrderBy(row => row.LatestActivity).ThenBy(row => row.Id.Value, StringComparer.Ordinal)];

    private static AllThreadsRow[] LatestFirst(IEnumerable<AllThreadsRow> rows) =>
        [.. rows.OrderByDescending(row => row.LatestActivity).ThenBy(row => row.Id.Value, StringComparer.Ordinal)];
}
