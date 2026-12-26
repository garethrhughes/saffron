namespace Saffron.Platform.Linux.Terminal;

internal enum AfterPaint
{
    /// <summary>The terminal wasn't drawn in that frame.</summary>
    Nothing,

    /// <summary>The view may ask for the next frame.</summary>
    Drawn,

    /// <summary>Only a part of the picture was made: the rest needs another frame.</summary>
    Again,
}

/// <summary>What became of a picture, from its drawing until the window's frame is painted.</summary>
internal sealed class PaintedPicture
{
    private AfterPaint _next;

    /// <param name="draw">False when it made only a part.</param>
    /// <param name="failed">Told the type of what <paramref name="draw"/> threw: GTK can't take an exception.</param>
    public void Draw(Func<bool> draw, Action<string> failed)
    {
        // Also when it throws: the view waits for this before it asks for the next frame.
        _next = AfterPaint.Drawn;
        try
        {
            _next = draw() ? AfterPaint.Drawn : AfterPaint.Again;
        }
        catch (Exception error)
        {
            failed(error.GetType().Name);
        }
    }

    /// <summary>Once for each drawing.</summary>
    public AfterPaint Take()
    {
        AfterPaint next = _next;
        _next = AfterPaint.Nothing;
        return next;
    }

    /// <summary>What was drawn is another shell's now.</summary>
    public void Forget() => _next = AfterPaint.Nothing;
}
