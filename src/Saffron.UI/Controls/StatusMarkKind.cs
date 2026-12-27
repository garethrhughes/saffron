namespace Saffron.UI.Controls;

/// <summary>
/// Every status mark in the app (docs/design/WsStates.dc.html, "G Reference: thread states and data").
/// Shapes, never images.
/// </summary>
public enum StatusMarkKind
{
    None,

    /// <summary>Draft, or anything waiting: an 8 px ring, 1.5 px of secondary text colour.</summary>
    Waiting,

    /// <summary>Queued: an 8 by 2 px bar.</summary>
    Queued,

    /// <summary>Working: an 8 px dot in the warn colour.</summary>
    Working,

    /// <summary>Needs you, whatever the reason: a 7 px square turned 45 degrees, in the warn colour.</summary>
    NeedsYou,

    /// <summary>Done: a 12 px tick, stroke 3, in the ok colour.</summary>
    Done,

    /// <summary>Failed or stopped: a 12 px cross, stroke 3, in the danger colour.</summary>
    Stopped,

    /// <summary>A thread the user stopped, on All threads: a hollow square of 8 px in secondary text colour (DQ-261).</summary>
    StoppedByUser,

    /// <summary>A connected provider: an 8 px dot in the ok colour.</summary>
    Connected,

    /// <summary>A solid danger dot: the provider cannot run (the footer, token rejected or the runtime missing).</summary>
    Broken,

    /// <summary>A 12 px warn triangle at stroke 2.2: runs only if the user says so (ProvidersCard, "Git older than 2.35.2").</summary>
    Caution,
}
