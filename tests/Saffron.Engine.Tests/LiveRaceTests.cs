using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// The reviewer's reproduction (slice 2a review): a message that closes between the view's snapshot of the live
/// message and its read of the store was shown twice, once from the store and once as the live snapshot.
/// </summary>
public sealed class LiveRaceTests : IAsyncDisposable
{
    private InterceptingStore? _store;
    private readonly EngineFixture _fixture;

    public LiveRaceTests() => _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact(Timeout = 60_000)]
    public async Task A_message_that_closes_while_a_view_opens_is_shown_once()
    {
        await _fixture.StartAsync();
        TurnGate streaming = new();
        TurnGate closed = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new MessageStarted()).Emit(new TextDelta("Hello there"))
            .Wait(streaming).Emit(new MessageCompleted("Hello there")).Wait(closed).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync("Hi");
        await streaming.Reached.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        _store!.BeforeFlush = async () =>
        {
            streaming.Release();
            await closed.Reached.WaitAsync(TimeSpan.FromSeconds(20));
        };
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        ThreadReset reset = view.Batches.SelectMany(b => b.Deltas).OfType<ThreadReset>().First();
        string seqs = string.Join(",", reset.Snapshot.Items.Select(i => i.GetType().Name + "@" + i.Seq));
        closed.Release();
        reset.Snapshot.Items.OfType<AgentMessageItem>().Count().ShouldBe(1, seqs);
    }
}
