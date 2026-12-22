namespace Saffron.Engine.Testing;

/// <summary>
/// How long an engine test waits for something the engine is about to do (corrections-log pattern 3; review R3 of
/// slice 2d). A sound engine answers in milliseconds, so the limit is generous. But a break in the engine makes every
/// test that waits on the broken thing run to its limit, one after another, and a run that takes many minutes to go
/// red reads as a hang. So once one wait in this process has run to its limit the run is red already, and every later
/// wait is given a short one: the tests still fail, each for its own reason, in seconds. A wait that fails on the short
/// limit says so, and names the wait that ran out first (review round 2, N4): a reader must not take a 3 s timeout in
/// a slow run for a fault of that test.
/// </summary>
public static class Patience
{
    private static readonly TimeSpan UsualLimit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ShortenedLimit = TimeSpan.FromSeconds(3);

    private static string? _firstToRunOut;

    public static TimeSpan Limit => Volatile.Read(ref _firstToRunOut) is null ? UsualLimit : ShortenedLimit;

    /// <summary>The name of the test that is running, when the test project can say (set once by its fixture).</summary>
    public static Func<string?>? TestName { get; set; }

    /// <summary>
    /// A wait ran to its limit: the run has failed. Returns what to throw: what was waited for, the limit it was given
    /// and, when that limit was the shortened one, which wait shortened it.
    /// </summary>
    /// <param name="what">What was waited for, in a few words.</param>
    /// <param name="limit">The limit that wait was given.</param>
    public static TimeoutException RanOut(string what, TimeSpan limit)
    {
        string here = (TestName?.Invoke() is string test ? test + ": " : string.Empty) + what;
        string? first = Interlocked.CompareExchange(ref _firstToRunOut, here, null);
        return new TimeoutException(Message(what, limit, first));
    }

    /// <summary>Blocks until <paramref name="task"/> ends, for a hook that must hold the thread it is called on; no longer than any other wait.</summary>
    public static void Block(Task task, string what, CancellationToken cancellationToken)
    {
        TimeSpan limit = Limit;
        if (!task.Wait((int)limit.TotalMilliseconds, cancellationToken))
        {
            throw RanOut(what, limit);
        }
    }

    /// <summary>What a wait that ran out says. <paramref name="first"/>: the wait that had run out before it, or null when it is the first.</summary>
    public static string Message(string what, TimeSpan limit, string? first) => first is null || limit > ShortenedLimit
        ? $"Not within {limit.TotalSeconds:0} s: {what}."
        : $"Not within {limit.TotalSeconds:0} s: {what}. The limit was shortened from {UsualLimit.TotalSeconds:0} s because an earlier wait in this run had already run out: {first}.";
}
