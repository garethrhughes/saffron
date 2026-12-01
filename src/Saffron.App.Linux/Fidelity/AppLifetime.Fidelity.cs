using System.Diagnostics;
using Saffron.UI.Infrastructure;

namespace Saffron.App.Linux;

/// <summary>Compiled only with SAFFRON_FIDELITY_HOOKS: every post to the UI thread is timed, for the measurements the hooks write.</summary>
public sealed partial class AppLifetime
{
    static partial void WrapDispatcher(ref IUiDispatcher ui)
    {
        TimedUiDispatcher timed = new(ui);
        TimedUiDispatcher.Current = timed;
        ui = timed;
    }
}

/// <summary>
/// Runs each post as the window's dispatcher does and, while <see cref="Recording"/>, keeps how long it took: the
/// "longest dispatcher post" of feature 0005's check V2d-16. Read and switched on the UI thread only.
/// </summary>
public sealed class TimedUiDispatcher(IUiDispatcher inner) : IUiDispatcher
{
    private readonly List<double> _milliseconds = [];

    /// <summary>The one this process made, for the hook that reads it.</summary>
    public static TimedUiDispatcher? Current { get; set; }

    public bool Recording { get; set; }

    public void Post(Action action) => inner.Post(() =>
    {
        long started = Stopwatch.GetTimestamp();
        action();
        if (Recording)
        {
            _milliseconds.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    });

    /// <summary>The posts timed since the last call, in the order they ran.</summary>
    public double[] Take()
    {
        double[] taken = [.. _milliseconds];
        _milliseconds.Clear();
        return taken;
    }
}
