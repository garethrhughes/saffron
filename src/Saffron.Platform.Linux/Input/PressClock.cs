namespace Saffron.Platform.Linux.Input;

/// <summary>
/// How long ago the event being handled was made. GTK gives an event the display's time, in milliseconds of 32 bits; X and the Wayland compositors take it from the
/// clock that <c>g_get_monotonic_time</c> reads, though neither has to. So the two are compared as they are when they are near each other; when they aren't, the event that arrived the
/// soonest is taken for one handled at once, and the others are measured by it. A display's clock can also fall behind while Saffron runs, and every press would look too old from then
/// on: when the events of three moments are all as late, that is the clock, and it is measured anew. Whatever is in doubt meanwhile counts as old.
/// </summary>
/// <param name="now">The clock that never goes back, in milliseconds.</param>
public sealed class PressClock(Func<long> now)
{
    /// <summary>No window stands still for so long and is then used, but by one who pressed long ago: the display's clock has changed, or the press is as old.</summary>
    internal const long Longest = 60_000;

    /// <summary>A press as late as this is refused by what asks; less is only a longer wait. So only a clock that looks this far off is worth measuring anew.</summary>
    private const long Late = 400;

    /// <summary>What a window that stood still handles late, it handles at once: events this far apart are of different moments.</summary>
    private const long Apart = 1_000;
    private const long Alike = 50;
    private const int Enough = 3;

    // How far the display's clock is behind ours; null before the first event.
    private long? _behind;

    // Late events that were all as late, moment after moment: the clock that has moved, not the window that stood still.
    private long _alike;
    private long _alikeAt;
    private int _alikes;

    // When the clock was last begun anew; what comes in the same moment can be as old as what began it.
    private long? _anewAt;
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
        long at = now();
        long behind = unchecked((int)((uint)at - eventTime));

        // One near our clock reads it, or one a little ahead of it, unless it was measured otherwise.
        long? known = Math.Abs(behind) <= Longest ? (_behind is { } near && Math.Abs(near) <= Longest ? near : 0)
            : _behind is { } other && Math.Abs(behind - other) <= Longest ? other : null;
        if (known is not { } offset || behind < offset - Late)
        {
            // The first of a display with a clock of its own, one whose clock has changed, or a press from more than a minute ago: which, nothing says. This one
            // doesn't count, nor what comes in its moment, and the next are measured by it.
            _behind = behind;
            _anewAt = at;
            _alikes = 0;
            Refuse();
            return;
        }

        _behind = Math.Min(offset, behind);
        if (_anewAt is { } anew && at - anew < Apart && Math.Abs(_behind.Value) > Late)
        {
            Refuse();
            return;
        }

        _anewAt = null;
        _made = at - (behind - _behind.Value);
        _isUnknown = false;
        if (at - _made.Value <= Late)
        {
            _alikes = 0;
        }
        else if (_alikes == 0 || Math.Abs(behind - _alike) > Alike)
        {
            (_alike, _alikeAt, _alikes) = (behind, at, 1);
        }
        else if (at - _alikeAt >= Apart)
        {
            (_alikeAt, _alikes) = (at, _alikes + 1);
            if (_alikes == Enough)
            {
                // From the next one on.
                _behind = behind;
                _alikes = 0;
            }
        }
    }

    private void Refuse()
    {
        _made = null;
        _isUnknown = true;
    }

    public void Handled()
    {
        _made = null;
        _isUnknown = false;
    }
}
