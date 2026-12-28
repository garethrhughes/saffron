namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Which part of a label's text the pointer is said to be over (<see cref="LabelPartsCannotBePressed"/>), from what GTK tells of it: none while a button is down, which
/// selects text, and none on a part that was pressed until the pointer has been elsewhere. -1 is none.
/// </summary>
internal sealed class HoverOnPart
{
    private int _pressed = -1;

    public int Press(int part)
    {
        _pressed = part;
        return -1;
    }

    /// <param name="isHeld">Whether the primary button is down.</param>
    public int Move(int part, bool isHeld)
    {
        if (isHeld || (part >= 0 && part == _pressed))
        {
            return -1;
        }

        _pressed = -1;
        return part;
    }

    public int Leave() => Press(-1);
}
