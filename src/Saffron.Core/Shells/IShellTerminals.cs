using Saffron.Contracts.Shells;

namespace Saffron.Core.Shells;

/// <summary>Makes the terminal of a shell that was started (feature 0045, AC-6): implemented by <c>Saffron.Terminal</c>, the only place its engine is known.</summary>
public interface IShellTerminals
{
    /// <summary>Begins to read <paramref name="process"/>, which is the terminal's from now on: it lets it go with itself.</summary>
    IShellTerminal Start(IShellProcess process, ShellTerminalStart start);
}

/// <param name="ScrollbackLines">What is kept above the screen (<see cref="IShellTerminal.LimitScrollback"/>).</param>
/// <param name="Colours">The theme's; null until the view has said.</param>
/// <param name="Changed">Called on the shell's own thread when it has ended or its <see cref="IShellTerminal.IsScrollbackCut"/> has changed. Must return at once.</param>
public sealed record ShellTerminalStart(ShellSize Size, int ScrollbackLines, ShellColours? Colours, Action Changed);

/// <summary>
/// One shell's terminal, for as long as its tab is there: what <see cref="IShellScreens"/> says of one shell, and the test and the write of "Run again" (AC-15). Callable from any thread; what the
/// user does is put in one queue in the order it was called, and nothing blocks. Disposing it ends its thread and lets the process's terminal go; the session is ended before.
/// </summary>
public interface IShellTerminal : IAsyncDisposable
{
    /// <summary>How the shell ended; null while it runs. <see cref="ShellEndKind.TerminalFailed"/> when it is the terminal that couldn't go on.</summary>
    ShellExit? HowEnded { get; }

    /// <inheritdoc cref="ShellTab.ScrollbackCut"/>
    bool IsScrollbackCut { get; }

    /// <summary>The width asked for last.</summary>
    int Columns { get; }

    void LimitScrollback(int lines);

    IAsyncEnumerable<ShellFrame> ObserveAsync(CancellationToken cancellationToken);

    IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync(CancellationToken cancellationToken);

    void UseColours(ShellColours colours);

    void Resize(ShellSize size);

    void SetFocus(bool focused);

    void SendKey(ShellKey key);

    void SendText(string text);

    void SendMouse(ShellMouse mouse);

    void SendWheel(int lines, int column, int row, ShellModifiers modifiers);

    Task<ShellPasteResult> PasteAsync(string text, CancellationToken cancellationToken);

    Task<ShellPasteResult> ConfirmPasteAsync(string question, CancellationToken cancellationToken);

    void ScrollBy(int lines);

    void ScrollToLine(long layout, long line);

    void ScrollToEnd();

    void BeginSelection(ShellPoint at, ShellSelectionUnit unit);

    void ExtendSelection(ShellPoint until);

    void SelectAll();

    void ClearSelection();

    Task<ShellSelectionText?> ReadSelectionAsync(long selection, ShellTextFor use, CancellationToken cancellationToken);

    /// <summary>
    /// Makes every test of AC-15 on this shell, together, after all output received so far is read and in the same queue as the user's keys; and when they all pass and there is a
    /// <see cref="ShellPlacing.Text"/>, writes it on the prompt, in the marks of a paste and without a Return. When it is cancelled first, nothing is written.
    /// </summary>
    Task<ShellPlaced> PlaceAsync(ShellPlacing placing, CancellationToken cancellationToken);
}

/// <param name="Text">Cleaned (<see cref="ShellText.CleanCommand"/>); null only makes the tests.</param>
/// <param name="Folder">(e) The folder the shell has to be in.</param>
/// <param name="WaitsUpTo">For a shell that was just started: it is waited for, by what it prints and does, for so long at most; null decides at once.</param>
public sealed record ShellPlacing(string? Text, FolderId Folder, TimeSpan? WaitsUpTo)
{
    /// <summary>Its name alone: a log or an exception must never hold the command.</summary>
    public override string ToString() => nameof(ShellPlacing);
}

public enum ShellPlaceOutcome
{
    /// <summary>Every test passed, and the text, when there is one, is on the prompt.</summary>
    Passed,

    /// <summary>It isn't a shell Saffron knows how to do this with.</summary>
    ShellNotKnown,

    NoBracketedPaste,

    /// <summary>Any other test failed.</summary>
    NotAtPrompt,
}

/// <param name="RoomInRow">For <see cref="ShellPlaceOutcome.Passed"/>: the cells left in the prompt's row.</param>
public readonly record struct ShellPlaced(ShellPlaceOutcome Outcome, int RoomInRow);
