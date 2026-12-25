namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Whether a GTK button's <c>clicked</c> came from the keyboard (feature 0027, round 3, infosec L-4). GTK emits
/// <c>activate</c> for Space, Enter and the accessible activate action, then <c>clicked</c>; a pointer emits <c>clicked</c>
/// only, after a press. An <c>activate</c> that brought no click must not make a later pointer click count as the keyboard's,
/// so a pointer press, and the button going away, forget it.
/// </summary>
public sealed class ClickOrigin
{
    private bool _activated;

    /// <summary>
    /// The button's activate signal ran. Returns true when a press begins with it: a held key activates again and again before the click, which GTK sends
    /// 250 ms after the first.
    /// </summary>
    public bool Activated()
    {
        bool begins = !_activated;
        _activated = true;
        return begins;
    }

    /// <summary>A pointer pressed on the button (seen in the capture phase, before the button's own gesture).</summary>
    public void PointerPressed() => _activated = false;

    /// <summary>The button was unrealized or its handler disconnected.</summary>
    public void Forget() => _activated = false;

    /// <summary>The button's clicked signal ran. Returns true when it came from the keyboard; the activate is used up.</summary>
    public bool Clicked()
    {
        bool byKey = _activated;
        _activated = false;
        return byKey;
    }
}
