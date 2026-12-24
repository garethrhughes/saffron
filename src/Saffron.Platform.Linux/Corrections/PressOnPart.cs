using Saffron.Contracts.Windowing;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// One press of the primary button on a label's text, from where it began to its end (<see cref="LabelPartsCannotBePressed"/>). It is a part's press when it begins
/// and ends on that part of the same text, without having moved as far as a selection does.
/// </summary>
internal sealed class PressOnPart
{
    /// <summary>GTK's own threshold for a drag: a press that went further is a selection.</summary>
    private const double MostMoved = 8;

    // What it began on, until it ends: the parts as they were then, as a label can be given another text meanwhile.
    private IPressableParts? _parts;
    private int _part;
    private (double X, double Y) _start;

    /// <summary>Where the pointer was last.</summary>
    public (double X, double Y) At { get; private set; }

    /// <param name="parts">Null when no part is there.</param>
    public void Begin(IPressableParts? parts, int part, (double X, double Y) at) => (_parts, _part, _start, At) = (parts, part, at, at);

    /// <param name="isHeld">Whether the primary button is down. When it isn't, the press ended where the label wasn't told.</param>
    public void Move((double X, double Y) at, bool isHeld)
    {
        At = at;
        if (!isHeld)
        {
            Lose();
        }
    }

    /// <summary>The pointer was taken away, or another button was pressed: what comes now is no end of it.</summary>
    public void Lose() => _parts = null;

    /// <summary>The button came up over <paramref name="part"/>. True when that was a press of it, which ends here either way.</summary>
    public bool End(IPressableParts? parts, int part)
    {
        bool isPress = _parts is not null && ReferenceEquals(parts, _parts) && part == _part && Math.Abs(At.X - _start.X) <= MostMoved && Math.Abs(At.Y - _start.Y) <= MostMoved;
        Lose();
        return isPress;
    }
}
