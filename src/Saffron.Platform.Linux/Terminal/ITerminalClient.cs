using Microsoft.Maui.Graphics;
using Saffron.Contracts.Shells;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>What a terminal's widget shows now.</summary>
/// <param name="Thumb">The scroll bar's thumb, in the widget's space; null for none.</param>
public sealed record TerminalPicture(ShellFrame Frame, TerminalLook Look, Rect? Thumb)
{
    /// <summary>Its name alone: never what is on the screen.</summary>
    public override string ToString() => nameof(TerminalPicture);
}

/// <summary>The view behind a terminal's widget: told what the user does with it, on GTK's main thread. The head joins it to the UI's own, which this project never sees.</summary>
public interface ITerminalClient
{
    /// <summary>The widget is there, or, with null, gone.</summary>
    void Attach(ITerminalWidget? widget);

    /// <summary>What was last shown is on the screen.</summary>
    void Drawn();

    void Sized(double width, double height);

    /// <summary>The keyboard focus came to the widget or left it, with the window's.</summary>
    void SetKeys(bool here);

    void Pressed(ShellKey key);

    /// <summary>Text from an input method or a dead key.</summary>
    void Typed(string text);

    /// <summary>The key that opens a menu.</summary>
    void MenuPressed();

    void PressedAt(double x, double y, ShellMouseButton button, int presses, ShellModifiers modifiers);

    void MovedTo(double x, double y, ShellModifiers modifiers);

    void LetGoAt(double x, double y, ShellMouseButton button, ShellModifiers modifiers);

    /// <param name="lines">Down is positive; can be a part of one.</param>
    void Wheeled(double lines, double x, double y, ShellModifiers modifiers);

    void Dropped(string text);

    /// <summary>A screen reader asked what is in the widget.</summary>
    void Read();
}

/// <summary>A terminal's widget, for its view.</summary>
public interface ITerminalWidget
{
    void Show(TerminalPicture picture);

    void Speak(ShellSpoken spoken);

    bool TakeFocus();

    /// <param name="selected">The selection of the display (PRIMARY), not what was copied.</param>
    Task<string?> ReadAsync(bool selected);

    void Write(bool selected, string text);
}

/// <summary>How <see cref="TerminalHandler{TView}"/> talks to the UI's view, given by the head.</summary>
public sealed record TerminalAdapter<TView>(TerminalMetrics Metrics, Func<TView, ITerminalClient> ClientOf);
