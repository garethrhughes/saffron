using Microsoft.Maui.Graphics;
using Saffron.Contracts.Shells;

namespace Saffron.UI.Terminal;

public enum ShellClipboard
{
    /// <summary>What Copy fills and Paste reads.</summary>
    Copied,

    /// <summary>What is selected, on a system that keeps it apart, for the middle button. A system with none has nothing in it.</summary>
    Selected,
}

/// <summary>What a shell's view shows now.</summary>
/// <param name="Thumb">The scroll bar's thumb, in the view's own space; null for none.</param>
/// <param name="Top">The space over the first row.</param>
public sealed record ShellPicture(ShellFrame Frame, ShellLook Look, Rect? Thumb, double Top)
{
    /// <summary>Its name alone: a log or an exception must never hold what is on the screen.</summary>
    public override string ToString() => nameof(ShellPicture);
}

/// <summary>What a platform does for a <see cref="ShellTerminal"/> (on Linux: Saffron.Platform.Linux, Terminal). Called on the UI thread; the view tells it nothing else.</summary>
public interface IShellSurface
{
    /// <summary>Draws the picture at the next frame, only what differs from the last, then says <see cref="ShellTerminal.Drawn"/>. One that can't be seen is drawn, and said to be, once it can.</summary>
    void Show(ShellPicture picture);

    /// <summary>
    /// Another shell comes, or none: nothing of the one before stays drawn, readable or half typed. What the input method had is dropped, and a key still held from then is not the next shell's.
    /// </summary>
    void Clear();

    /// <summary>The screen for a screen reader, and what changed in it.</summary>
    void Speak(ShellSpoken spoken);

    /// <summary>The keys come here. Called only for the user's own press or key (AC-10a).</summary>
    bool TakeFocus();

    /// <summary>The text there, or null when there is none.</summary>
    Task<string?> ReadAsync(ShellClipboard clipboard, CancellationToken cancellationToken);

    void Write(ShellClipboard clipboard, string text);

    /// <summary>The engine's stream of the shell ended with an error: for the log.</summary>
    /// <param name="type">The error's type alone: its message could hold what is on the screen.</param>
    void WatchFailed(string type);

    /// <summary>In a debug build: the view was taken out of the window and not let go of (<see cref="ShellTerminal.Release"/>). For the log.</summary>
    void NotReleased();
}
