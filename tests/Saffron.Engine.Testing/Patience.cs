namespace Saffron.Engine.Testing;

/// <summary>
/// How long an engine test waits for something the engine is about to do (corrections-log pattern 3; review R3 of
/// slice 2d). A sound engine answers in milliseconds, so the limit is generous. But a break in the engine makes every
/// test that waits on the broken thing run to its limit, one after another, and a run that takes many minutes to go
/// red reads as a hang. So once one wait in this process has run to its limit the run is red already, and every later
/// wait is given a short one: the tests still fail, each for its own reason, in seconds.
/// </summary>
public static class Patience
{
    private static readonly TimeSpan Usual = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan OnceARunIsRed = TimeSpan.FromSeconds(3);

    private static int _ranOut;

    public static TimeSpan Limit => Volatile.Read(ref _ranOut) == 0 ? Usual : OnceARunIsRed;

    /// <summary>A wait ran to its limit: the run has failed.</summary>
    public static void RanOut() => Volatile.Write(ref _ranOut, 1);
}
