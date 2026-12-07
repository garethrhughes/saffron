using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Timing;

public sealed class ManualTimeProviderTests
{
    private readonly ManualTimeProvider _time = new();

    [Fact]
    public async Task A_cancelled_wait_for_a_timer_is_no_longer_held()
    {
        using CancellationTokenSource cancel = new();
        _ = _time.ArmedAtAsync(_time.GetTimestamp() + 1, cancel.Token);

        // CancelAsync completes once every registration on the token has run.
        await cancel.CancelAsync();

        _time.ArmedWaiters.ShouldBe(0);
    }
}
