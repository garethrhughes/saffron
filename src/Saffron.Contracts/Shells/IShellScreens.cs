namespace Saffron.Contracts.Shells;

/// <summary>
/// What a shell shows, and what the user gives it (feature 0045, stream B's side). The methods that return nothing never block and never throw for a shell that has ended or is gone:
/// they put the user's act in the shell's one queue, where keys, text, pastes and Run again keep the order they were called in, and the engine does it off the UI thread.
/// No key is ever dropped while the shell runs.
/// </summary>
public interface IShellScreens
{
    /// <summary>
    /// The screen now, then again when it changed. Each frame is whole, so one that is missed is never needed: the engine makes the next only when it is asked for, from what is there then. The view
    /// asks for one after it has drawn the last, which is what bounds the rate (AC-7), and an unwatched shell costs nothing to draw. Rows that didn't change are the same objects in both
    /// frames (<see cref="ShellFrame.IsRowChanged"/>). Goes on after the shell ended, as its text can still be scrolled and selected; ends when the tab is closed.
    /// </summary>
    IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, CancellationToken cancellationToken);

    /// <summary>For a screen reader (AC-12): the screen's text and caret, and what was printed, at most once in <see cref="ShellSpoken.LeastInterval"/>. Costs nothing when no one reads it.</summary>
    IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync(ShellId shell, CancellationToken cancellationToken);

    /// <summary>What the theme gives the 16 colours and the screen, now and when the theme changes. For the engine's answers to a program that asks for its colours, as an editor does to choose light or dark.</summary>
    void UseColours(ShellColours colours);

    /// <summary>The view's size in cells. Several in a row count as the last.</summary>
    void Resize(ShellId shell, ShellSize size);

    /// <summary>The view got or lost the keys. The program is told only if it asked.</summary>
    void SetFocus(ShellId shell, bool focused);

    /// <summary>A key, and the view goes to the end. Ctrl+Shift+letter and Ctrl+` are Saffron's and never come here (AC-10).</summary>
    void SendKey(ShellId shell, ShellKey key);

    /// <summary>Text an input method or a dead key made, whole: typed, not pasted. Control characters in it are dropped.</summary>
    void SendText(ShellId shell, string text);

    /// <summary>
    /// The mouse, when <see cref="ShellFrame.Mouse"/> says that the program wants it and the user isn't holding Shift, which selects instead. The engine drops what the program didn't ask for.
    /// </summary>
    void SendMouse(ShellId shell, ShellMouse mouse);

    /// <summary>
    /// The wheel, always sent here: the engine gives it to a program that wants the mouse, makes it arrow keys for a full-screen program that doesn't, and else scrolls the view.
    /// </summary>
    /// <param name="lines">Down is positive.</param>
    void SendWheel(ShellId shell, int lines, int column, int row, ShellModifiers modifiers);

    /// <summary>Every paste: keys, menu, middle press, drop (AC-14). The engine cleans it and knows whether the program takes it in brackets.</summary>
    Task<ShellPasteResult> PasteAsync(ShellId shell, string text, CancellationToken cancellationToken);

    /// <summary>The user said yes to <see cref="ShellPasteAsks"/>. Never asks again.</summary>
    Task<ShellPasteResult> ConfirmPasteAsync(ShellId shell, string question, CancellationToken cancellationToken);

    /// <summary>Scrolls the view, never the program. At the end it follows new output; anywhere else it stays on the same lines.</summary>
    /// <param name="lines">Down is positive.</param>
    void ScrollBy(ShellId shell, int lines);

    /// <summary>Puts that line at the top, for the scroll bar; kept within what there is.</summary>
    /// <param name="layout">The frame's <see cref="ShellFrame.Layout"/>; one that is over does nothing.</param>
    void ScrollToLine(ShellId shell, long layout, long line);

    void ScrollToEnd(ShellId shell);

    /// <summary>Begins a selection where the button went down; with <see cref="ShellSelectionUnit.Character"/> nothing is selected until it is extended.</summary>
    void BeginSelection(ShellId shell, ShellPoint at, ShellSelectionUnit unit);

    /// <summary>Takes the selection from where it began to here. The view also scrolls while the pointer is past its edge.</summary>
    void ExtendSelection(ShellId shell, ShellPoint until);

    void SelectAll(ShellId shell);

    void ClearSelection(ShellId shell);

    /// <summary>
    /// The text of the selection the user sees (<see cref="ShellFrame.Selection"/>), or null when it is no longer that one: its text changed, its lines are gone, or another was made. Never the raw
    /// output, and never a concealed cell (AC-18a).
    /// </summary>
    /// <param name="selection">The <see cref="ShellSelection.Id"/> of the frame that was drawn.</param>
    Task<ShellSelectionText?> ReadSelectionAsync(ShellId shell, long selection, ShellTextFor use, CancellationToken cancellationToken);
}

/// <summary>What the 16 colours and the screen are in the theme, each <c>0xRRGGBB</c>. Used for answers only: frames name roles (<see cref="ShellColour"/>).</summary>
/// <param name="Sixteen">Black to white, then the bright ones: 16 values.</param>
public sealed record ShellColours(IReadOnlyList<int> Sixteen, int Foreground, int Background, int Cursor);

/// <summary>What a selection's text is for.</summary>
public enum ShellTextFor
{
    /// <summary>As it is drawn; what draws as nothing is left out, but for the joiners that emoji and scripts need.</summary>
    Clipboard,

    /// <summary>To attach to a message (AC-18): cleaned as a command's lines are, every hidden character as <c>\u{XXXX}</c>.</summary>
    Message,
}

/// <param name="Text">Lines joined by <c>\n</c>, none after the last; a line the terminal wrapped is one line again, and blanks at a line's end are left out. The user's (confidential).</param>
public sealed record ShellSelectionText(string Text)
{
    public int LineCount => Text.AsSpan().Count('\n') + 1;

    /// <summary>Its name alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(ShellSelectionText);
}

/// <summary>What a screen reader is given of a shell (AC-12). Concealed cells are blanks in all of it.</summary>
/// <param name="Text">The screen's rows, joined by <c>\n</c>, blanks at a row's end left out but before the caret.</param>
/// <param name="Caret">Where the cursor is in <paramref name="Text"/>, in UTF-16 units and never inside a character.</param>
/// <param name="Printed">What was printed since the last, to announce; at most its last <see cref="MostPrinted"/> characters. Empty in the first, for a full-screen program, and when nothing was.</param>
/// <param name="PrintedCut">More was printed than <paramref name="Printed"/> has.</param>
public sealed record ShellSpoken(string Text, int Caret, string Printed, bool PrintedCut)
{
    public const int MostPrinted = 1_000;

    public static readonly TimeSpan LeastInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Its name alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(ShellSpoken);
}
