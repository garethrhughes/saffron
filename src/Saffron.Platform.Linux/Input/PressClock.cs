namespace Saffron.Platform.Linux.Input;

/// <summary>
/// How long ago the event being handled was made. GTK gives an event the display's time, in milliseconds of 32 bits; X and the Wayland compositors take it from the
/// clock that <c>g_get_monotonic_time</c> reads, though neither has to. So the two are compared as they are when they are near each other; when they aren't, the event that arrived the
/// soonest is taken for one handled at once, and the others are measured by it.
/// </summary>
/// <param name="now">The clock that never goes back, in milliseconds.</param>
public sealed class PressClock(Func<long> now)
{
    /// <summary>No window stands still for so long and is then used: the display's clock has changed.</summary>
    internal const long Longest = 60_000;

    // How far the display's clock is behind ours; null before the first event.
    private long? _behind;
    private long? _made;

    /// <summary>Zero when no event is being handled.</summary>
    public TimeSpan Age => _made is { } made ? TimeSpan.FromMilliseconds(Math.Max(0, now() - made)) : TimeSpan.Zero;

    /// <summary>An event is handled from here to <see cref="Handled"/>. <paramref name="eventTime"/> is zero for one that has no time.</summary>
    public void Handling(uint eventTime)
    {
        if (eventTime == 0)
        {
            _made = null;
            return;
        }

        // The 32 bits wrap after 49 days.
        long behind = unchecked((int)((uint)now() - eventTime));
        if (_behind is not { } known || behind < known || behind - known > Longest)
        {
            known = Math.Abs(behind) <= Longest ? Math.Min(0, behind) : behind;
            _behind = known;
        }

        _made = now() - (behind - known);
    }

    public void Handled() => _made = null;
}
