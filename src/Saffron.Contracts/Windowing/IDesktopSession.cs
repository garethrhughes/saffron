namespace Saffron.Contracts.Windowing;

/// <summary>What the desktop says of the user's session.</summary>
public interface IDesktopSession
{
    /// <summary>
    /// Whether the user is logging out, so that a window which is asked to close goes without a question (feature 0045, AC-5). Answers well under a second, and false when it can't tell.
    /// From any thread; never throws.
    /// </summary>
    Task<bool> IsEndingAsync();
}
