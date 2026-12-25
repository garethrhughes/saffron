namespace Saffron.Contracts.Input;

/// <summary>
/// What tells a press that was meant for what the user saw from one that was made before they could see it: when it was made, and when what it is aimed at was painted.
/// Used on the UI thread only.
/// </summary>
public interface IPressTiming
{
    /// <summary>
    /// How long ago the key, or the pointer's press or release, that is being handled now was made. It can be long before it is handled, when the window stood still
    /// meanwhile. Zero outside of one, and for what an assistive technology asks for; <see cref="TimeSpan.MaxValue"/> where that can't be known.
    /// </summary>
    TimeSpan PressAge { get; }

    /// <summary>
    /// Calls <paramref name="painted"/> once, when the window has painted a whole frame that began after this call, and so holds what was changed before it. While the
    /// window is hidden there is no frame: it is called after the first there is once the window is seen again. At once where the platform tells of no frames.
    /// </summary>
    void AfterPaint(Action painted);
}
