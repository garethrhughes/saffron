using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

public sealed class TimeLimitTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly ManualTimeProvider _time = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A server that answered before Saffron waited had its answer lost: the token's source was disposed when the question ended, and
    /// then asked for the token. Seen as 115 of 1,000 listings under load; here the answer is always first.
    /// </summary>
    [Fact]
    public async Task An_answer_that_is_there_before_the_wait_is_given()
    {
        (await TimeLimit.RunAsync(_ => Task.FromResult(7), Limit, _time, Token)).ShouldBe(7);
        await Should.ThrowAsync<IOException>(() => TimeLimit.RunAsync(_ => Task.FromException<int>(new IOException()), Limit, _time, Token));
    }

    [Fact]
    public async Task The_limit_ends_the_wait_and_cancels_what_was_asked()
    {
        CancellationToken given = default;
        TaskCompletionSource<int> never = new();
        Task<int> asked = TimeLimit.RunAsync(token => { given = token; return never.Task; }, Limit, _time, Token);

        _time.Advance(Limit - TimeSpan.FromSeconds(1));
        (asked.IsCompleted, given.IsCancellationRequested).ShouldBe((false, false));
        _time.Advance(TimeSpan.FromSeconds(1));

        await Should.ThrowAsync<TimeoutException>(() => asked);
        given.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public async Task The_callers_cancel_is_a_cancel_and_not_the_limit()
    {
        using CancellationTokenSource stop = new();
        Task<int> asked = TimeLimit.RunAsync(_ => new TaskCompletionSource<int>().Task, Limit, _time, stop.Token);

        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => asked);
    }
}
