namespace Saffron.Platform.Linux.Input;

/// <summary>
/// How long ago the event being handled was made. GTK gives an event the display's time, in milliseconds of 32 bits; X and the Wayland compositors take it from the
/// clock that <c>g_get_monotonic_time</c> reads, though neither has to. So the two are compared as they are when they are near each other; when they aren't, the event that arrived the
/// soonest is taken for one handled at once, and the others are measured by it.
/// </summary>
/// <param name="now">The clock that never goes back, in milliseconds.</param>
public sealed class PressClock(Func<long> now)
{
    /// <summary>No window stands still for so long and is then used, but by one who pressed long ago: the display's clock has changed, or the press is as old.</summary>
    internal const long Longest = 60_000;

    // How far the display's clock is behind ours; null before the first event.
    private long? _behind;
    private long? _made;
    private bool _isUnknown;

    /// <summary>Zero when no event is being handled; the longest there is for one of an unknown age, which so never counts as new.</summary>
    public TimeSpan Age => _isUnknown ? TimeSpan.MaxValue : _made is { } made ? TimeSpan.FromMilliseconds(Math.Max(0, now() - made)) : TimeSpan.Zero;

    /// <summary>An event is handled from here to <see cref="Handled"/>. <paramref name="eventTime"/> is zero for one that has no time.</summary>
    public void Handling(uint eventTime)
    {
        if (eventTime == 0)
        {
            Handled();
            return;
        }

        // The 32 bits wrap after 49 days.
        long behind = unchecked((int)((uint)now() - eventTime));
        long? known = _behind;
        if (Math.Abs(behind) <= Longest)
        {
            // It reads our clock, or one a little ahead of it.
            _behind = Math.Min(known is { } near && Math.Abs(near) <= Longest ? near : 0, behind);
        }
        else if (known is { } other && Math.Abs(behind - other) <= Longest)
        {
            _behind = Math.Min(other, behind);
        }
        else
        {
            // The first of a display with a clock of its own, one whose clock has changed, or a press from more than a minute ago: which, nothing says. This one
            // doesn't count, and the next are measured by it.
            _behind = behind;
            _made = null;
            _isUnknown = true;
            return;
        }

        _made = now() - (behind - _behind.Value);
        _isUnknown = false;
    }

    public void Handled()
    {
        _made = null;
        _isUnknown = false;
    }
}
