using Saffron.Platform.Linux.Windowing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>The lock that keeps two launches started together from both deciding they are the first.</summary>
public sealed class StartupLockTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("saffron-startup-lock-").FullName;

    private string LockPath => Path.Combine(_directory, "app.startup.lock");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void A_second_launch_cannot_take_the_lock_while_the_first_holds_it()
    {
        using StartupLock? first = StartupLock.Acquire(LockPath, TimeSpan.Zero, TimeProvider.System);

        StartupLock? second = StartupLock.Acquire(LockPath, TimeSpan.Zero, TimeProvider.System);

        first.ShouldNotBeNull();
        second.ShouldBeNull();
    }

    [Fact]
    public void The_lock_can_be_taken_again_once_it_is_let_go()
    {
        StartupLock.Acquire(LockPath, TimeSpan.Zero, TimeProvider.System)!.Dispose();

        using StartupLock? again = StartupLock.Acquire(LockPath, TimeSpan.Zero, TimeProvider.System);

        again.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_launch_that_waits_gets_the_lock_when_the_other_lets_go()
    {
        StartupLock first = StartupLock.Acquire(LockPath, TimeSpan.Zero, TimeProvider.System)!;
        Task<StartupLock?> waiting = Task.Run(() => StartupLock.Acquire(LockPath, TimeSpan.FromSeconds(30), TimeProvider.System), TestContext.Current.CancellationToken);

        first.Dispose();
        using StartupLock? second = await waiting;

        second.ShouldNotBeNull();
    }

    [Fact]
    public void A_lock_that_cannot_be_made_does_not_stop_the_launch()
    {
        StartupLock.Acquire(Path.Combine(_directory, "no-such-folder", "app.startup.lock"), TimeSpan.Zero, TimeProvider.System).ShouldBeNull();
    }
}
