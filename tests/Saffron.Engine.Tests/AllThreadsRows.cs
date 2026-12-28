using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Shouldly;

namespace Saffron.Engine.Tests;

/// <summary>A thread's row as All threads is told of it.</summary>
internal static class AllThreadsRows
{
    public static async Task<AllThreadsRow> RowAsync(EngineFixture fixture, ThreadId thread, CancellationToken token)
    {
        AllThreadsDeltaBatch first = await TurnTests.FirstAsync(fixture.Engine.Workspace.ObserveAllThreadsAsync(token));
        return first.Deltas.ShouldHaveSingleItem().ShouldBeOfType<AllThreadsReset>().Rows.Single(row => row.Id == thread);
    }

    /// <summary>
    /// DQ-261, DQ-433: whether the row, the side panel's too, and the thread's header of a thread stopped with no reason say that the user stopped it, now and, worked out from its events, once
    /// Saffron has been opened again; and what is stored is a stopped thread with no reason, as it always was.
    /// </summary>
    public static async Task SaysWhoStoppedItAsync(EngineFixture fixture, ThreadId thread, bool byUser, CancellationToken token)
    {
        AllThreadsRow before = await RowAsync(fixture, thread, token);
        (before.State, before.Reason, before.StoppedByUser).ShouldBe((ThreadState.Stopped, ThreadStateReason.None, byUser));
        await ElsewhereAsync(fixture, thread, byUser, token);
        fixture.Column($"SELECT state || ':' || coalesce(state_reason, '') FROM thread WHERE id = '{thread.Value}'").ShouldBe(["stopped:"]);

        await fixture.RestartAsync();

        AllThreadsRow after = await RowAsync(fixture, thread, token);
        (after.State, after.Reason, after.StoppedByUser).ShouldBe((ThreadState.Stopped, ThreadStateReason.None, byUser));
        await ElsewhereAsync(fixture, thread, byUser, token);
    }

    private static async Task ElsewhereAsync(EngineFixture fixture, ThreadId thread, bool byUser, CancellationToken token)
    {
        WorkspaceDeltaBatch first = await TurnTests.FirstAsync(fixture.Engine.Workspace.ObserveAsync(token));
        WorkspaceSnapshot panel = first.Deltas.OfType<WorkspaceReset>().Single().Snapshot;
        panel.Scratchpad.Concat(panel.Projects.SelectMany(project => project.Threads)).Single(row => row.Id == thread).StoppedByUser.ShouldBe(byUser);
        await using ThreadView view = fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Header!.StoppedByUser.ShouldBe(byUser);
    }
}
