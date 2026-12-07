using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>The fixture's own waits (feature 0014): a wait ends in a definite answer, never in its limit when it has one.</summary>
public sealed class EngineFixtureTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    /// <summary>
    /// A condition that throws, looked at after a commit, ends the wait with what it threw: whatever the exception, not
    /// only the store's own kinds, and not as a timeout after the limit.
    /// </summary>
    [Fact]
    public async Task A_condition_that_throws_after_a_commit_ends_the_wait_with_its_own_exception()
    {
        await _fixture.StartAsync();
        bool looked = false;
        Task waiting = _fixture.CommittedAsync(
            () =>
            {
                if (!looked)
                {
                    looked = true;
                    return false;
                }

                throw new ArgumentException("the condition's own failure");
            },
            "a condition that throws");

        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TurnCompleted()));
        await _fixture.StartThreadAsync("Commit something");

        (await Should.ThrowAsync<ArgumentException>(waiting)).Message.ShouldBe("the condition's own failure");
    }
}
