using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>DQ-17: a reply's first message carries the model alias for its model line; the reply's later messages do not.</summary>
public sealed class ModelLineTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FakeTurn TwoMessages() => new FakeTurn().Session()
        .Emit(new MessageStarted()).Emit(new TextDelta("First.")).Emit(new MessageCompleted("First."))
        .Emit(new MessageStarted()).Emit(new TextDelta("Second.")).Emit(new MessageCompleted("Second."))
        .Emit(new TurnCompleted());

    [Fact]
    public async Task Only_the_first_message_of_each_reply_names_the_model_live_and_when_read_back()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(TwoMessages());
        ThreadId thread = await _fixture.StartThreadAsync("Two things");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        _fixture.Provider.Enqueue(TwoMessages());
        (await _fixture.Engine.Threads.SendAsync(thread, "Again", Token)).ShouldBe(SendBlock.None);
        await view.WaitForTurnAsync(2, ThreadState.Done);
        await using ThreadView later = _fixture.Observe(thread);
        await later.WaitForAsync(seen => seen.Header is not null);

        string?[] expected = ["fake-default", null, "fake-default", null];
        view.Items.OfType<AgentMessageItem>().Select(message => message.Model).ShouldBe(expected);
        later.Items.OfType<AgentMessageItem>().Select(message => message.Model).ShouldBe(expected);
    }
}
