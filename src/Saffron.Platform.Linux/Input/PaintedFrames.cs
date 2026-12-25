namespace Saffron.Platform.Linux.Input;

/// <summary>
/// Tells when what is in the window now has been painted: after the first frame that began later, by the window's frame clock. One already under way when the call is made
/// can have laid out or drawn its part before. GTK stops the clock of a window that is hidden, minimised or, on Wayland, wholly covered; what waits is told once it runs again.
/// </summary>
public sealed class PaintedFrames
{
    private readonly List<Action> _next = [];
    private readonly List<Action> _inThis = [];
    private Gdk.FrameClock? _clock;
    private Action? _request;

    /// <summary>Follows the clock of <paramref name="window"/>, for as long as it is mapped: before that a frame can hold nothing.</summary>
    public void Follow(Gtk.Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.OnMap += (_, _) => Follow(window.GetFrameClock());
        window.OnUnmap += (_, _) => Follow(null as Gdk.FrameClock);
        if (window.GetMapped())
        {
            Follow(window.GetFrameClock());
        }
    }

    /// <summary>Calls <paramref name="painted"/> once, after a whole frame that begins from now on.</summary>
    public void After(Action painted)
    {
        ArgumentNullException.ThrowIfNull(painted);
        _next.Add(painted);
        Ask();
    }

    internal void Began()
    {
        _inThis.AddRange(_next);
        _next.Clear();
    }

    internal void Painted()
    {
        Action[] painted = [.. _inThis];
        _inThis.Clear();
        foreach (Action one in painted)
        {
            one();
        }

        // What asked during this frame may have asked for a paint this frame then did.
        Ask();
    }

    private void Follow(Gdk.FrameClock? clock)
    {
        if (_clock is { } before)
        {
            before.OnBeforePaint -= OnBegan;
            before.OnAfterPaint -= OnPainted;
        }

        _clock = clock;
        if (clock is not null)
        {
            clock.OnBeforePaint += OnBegan;
            clock.OnAfterPaint += OnPainted;
        }

        Runs(clock is null ? null : () => clock.RequestPhase(Gdk.FrameClockPhase.Paint));
    }

    /// <summary>Another clock runs from now on, or none.</summary>
    /// <param name="request">Asks it for a frame that paints; null while there is no clock.</param>
    internal void Runs(Action? request)
    {
        // The frame under way ends without being told of.
        _next.AddRange(_inThis);
        _inThis.Clear();
        _request = request;
        Ask();
    }

    // A window where nothing moves makes no frame by itself.
    private void Ask()
    {
        if (_next.Count > 0)
        {
            _request?.Invoke();
        }
    }

    private void OnBegan(Gdk.FrameClock sender, EventArgs args) => Began();

    private void OnPainted(Gdk.FrameClock sender, EventArgs args) => Painted();
}
