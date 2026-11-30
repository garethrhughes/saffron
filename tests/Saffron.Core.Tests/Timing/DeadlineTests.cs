using Saffron.Core.Timing;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Timing;

public sealed class DeadlineTests
{
    private readonly ManualTimeProvider _time = new();

    [Fact]
    public async Task A_wait_ends_when_the_clock_reaches_the_moment_and_not_before()
    {
        long deadline = Deadline.In(_time, TimeSpan.FromMilliseconds(50));
        Task waiting = Deadline.WaitAsync(_time, deadline, TestContext.Current.CancellationToken);

        _time.Advance(TimeSpan.FromMilliseconds(49));
        waiting.IsCompleted.ShouldBeFalse();
        Deadline.Remaining(_time, deadline).ShouldBe(TimeSpan.FromMilliseconds(1));
        _time.Advance(TimeSpan.FromMilliseconds(1));

        await waiting.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Deadline.HasPassed(_time, deadline).ShouldBeTrue();
    }

    [Fact]
    public async Task A_wait_for_a_moment_that_has_passed_ends_at_once()
    {
        long deadline = Deadline.In(_time, TimeSpan.FromMilliseconds(5));
        _time.Advance(TimeSpan.FromMilliseconds(5));

        await Deadline.WaitAsync(_time, deadline, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_wait_can_be_cancelled()
    {
        using CancellationTokenSource cancel = new();
        Task waiting = Deadline.WaitAsync(_time, Deadline.In(_time, TimeSpan.FromHours(1)), cancel.Token);

        await cancel.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => waiting);
    }
}
