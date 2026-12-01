using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// The top bar's pill (delta 2026-12-01, items 18 and 19): the engine sends the threads waiting on the user, the one
/// that has waited longest first, in the snapshot and as each one starts or stops waiting.
/// </summary>
public sealed class NeedsYouTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public async ValueTask DisposeAsync()
    {
        _bounded.Dispose();
        await _fixture.DisposeAsync();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Bounds every wait on the workspace stream, so a missing delta fails the test instead of hanging it.</summary>
    private readonly CancellationTokenSource _bounded = CreateBounded();

    private static CancellationTokenSource CreateBounded()
    {
        CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(20));
        return source;
    }

    private IAsyncEnumerator<WorkspaceDeltaBatch> ObserveWorkspace() =>
        _fixture.Engine.Workspace.ObserveAsync(_bounded.Token).GetAsyncEnumerator(_bounded.Token);

    private static FakeTurn Asking(FakeAsk ask) => new FakeTurn().Session()
        .Emit(new ToolCallStarted(ask.Request.CallId, ask.Request.Tool, ask.Request.Effect, ask.Request.Target, ask.Request.InputJson, ask.Request.Verdict))
        .Ask(ask)
        .Emit(new ToolResult(ask.Request.CallId, ToolOutcome.Succeeded, "ok", OmittedBlocks: 0))
        .Emit(new TurnCompleted());

    private async Task<(ThreadId Thread, ThreadView View)> WaitingAsync(string callId, string text)
    {
        _fixture.Provider.Enqueue(Asking(FakeAsk.Command(callId, "npm test")));
        ThreadId thread = await _fixture.StartThreadAsync(text);
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        return (thread, view);
    }

    /// <summary>Reads deltas until the list of waiting threads is <paramref name="expected"/>.</summary>
    private static async Task WaitForNeedsYouAsync(IAsyncEnumerator<WorkspaceDeltaBatch> deltas, IReadOnlyList<ThreadId> expected)
    {
        while (await deltas.MoveNextAsync())
        {
            foreach (WorkspaceDelta delta in deltas.Current.Deltas)
            {
                IReadOnlyList<ThreadId>? now = delta switch
                {
                    WorkspaceReset reset => reset.Snapshot.NeedsYou,
                    NeedsYouChanged changed => changed.OldestFirst,
                    _ => null,
                };
                if (now is not null && now.SequenceEqual(expected))
                {
                    return;
                }
            }
        }

        throw new ShouldAssertException("The workspace stream ended before the waiting threads were " + string.Join(", ", expected));
    }

    [Fact]
    public async Task A_thread_waiting_on_the_user_is_sent_and_goes_when_it_is_answered()
    {
        await _fixture.StartAsync();
        await using IAsyncEnumerator<WorkspaceDeltaBatch> deltas = ObserveWorkspace();
        await WaitForNeedsYouAsync(deltas, []);

        (ThreadId thread, ThreadView view) = await WaitingAsync("c1", "Run the tests");
        await using (view)
        {
            await WaitForNeedsYouAsync(deltas, [thread]);
            (await WorkspaceTests.SnapshotAsync(_fixture)).NeedsYou.ShouldBe([thread]);

            await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
            await WaitForNeedsYouAsync(deltas, []);
        }

        (await WorkspaceTests.SnapshotAsync(_fixture)).NeedsYouCount.ShouldBe(0);
    }

    [Fact]
    public async Task The_thread_that_has_waited_longest_comes_first()
    {
        await _fixture.StartAsync();
        (ThreadId first, ThreadView firstView) = await WaitingAsync("c1", "First");
        (ThreadId second, ThreadView secondView) = await WaitingAsync("c2", "Second");
        await using (firstView)
        await using (secondView)
        {
            (await WorkspaceTests.SnapshotAsync(_fixture)).NeedsYou.ShouldBe([first, second]);
        }
    }

    [Fact]
    public async Task A_deleted_thread_stops_waiting()
    {
        await _fixture.StartAsync();
        await using IAsyncEnumerator<WorkspaceDeltaBatch> deltas = ObserveWorkspace();
        (ThreadId thread, ThreadView view) = await WaitingAsync("c1", "Run the tests");
        await using (view)
        {
            await WaitForNeedsYouAsync(deltas, [thread]);
            await _fixture.Engine.Threads.DeleteAsync(thread, Token);
            await WaitForNeedsYouAsync(deltas, []);
        }
    }
}
