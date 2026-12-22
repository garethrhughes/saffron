namespace Saffron.UI.Commits;

/// <summary>
/// One thing the Commit panel shows that something newer than a read can change: a switch the user turns, the pull request, the saved
/// token, the rule (issues #53 and #64). A read notes <see cref="Count"/> before it begins and asks <see cref="Since"/> when it ends; if
/// it changed on the way, the read may be the older of the two, and what the panel shows stays. All but <see cref="Count"/> on the UI thread.
/// </summary>
internal sealed class ReadGuard
{
    private int _count;
    private int _underWay;

    /// <summary>How many changes there have been. A read may begin on any thread.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>The user turned it and the engine has not answered: until it does, only the user moves it.</summary>
    public bool IsUnderWay => _underWay > 0;

    /// <summary>It changed.</summary>
    public void Changed() => Interlocked.Increment(ref _count);

    /// <summary>The user turned it, and the engine is asked to keep it. <see cref="End"/> must follow, kept or not.</summary>
    public void Begin()
    {
        _underWay++;
        Changed();
    }

    /// <summary>The engine answered, or failed to.</summary>
    public void End()
    {
        _underWay--;
        Changed();
    }

    /// <summary>Whether it changed after <paramref name="count"/> was noted, or is changing now.</summary>
    public bool Since(int count) => IsUnderWay || _count != count;
}
