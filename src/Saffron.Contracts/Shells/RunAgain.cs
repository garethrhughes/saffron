using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Shells;

/// <param name="CallSeq">The command's row (<see cref="ToolCallItem"/>), when its <see cref="ToolCallItem.CanRunAgain"/> says so. The engine takes the command from its own record, never from the page.</param>
/// <param name="Shown">The shell whose tab was shown last in the thread; null when there is none.</param>
/// <param name="Size">For a new shell.</param>
/// <param name="Text">The <see cref="RunAgainAsksText.Id"/> the user said yes to; null before.</param>
/// <param name="Folder">The answer to <see cref="RunAgainAsksFolder"/>; null before.</param>
public sealed record RunAgainRequest(ThreadId Thread, long CallSeq, ShellId? Shown, ShellSize Size, string? Text = null, ShellFolderAnswer? Folder = null);

/// <summary>What "Run again in my shell" came to.</summary>
public abstract record RunAgainResult;

/// <summary>The command is on that shell's prompt, not run. The page shows its tab and gives it the keys: the user pressed for it.</summary>
public sealed record RunAgainPlaced(ShellId Shell) : RunAgainResult;

/// <summary>Why the text is shown before it is put on a prompt (AC-16).</summary>
[Flags]
public enum RunAgainReasons
{
    None = 0,

    /// <summary>Cleaning changed it: it isn't exactly what the agent ran.</summary>
    Cleaned = 1,

    SeveralLines = 2,

    /// <summary>It has characters outside printable ASCII; <see cref="RunAgainAsksText.Drawn"/> names each.</summary>
    NotAscii = 4,

    /// <summary>It has <c>!</c>, and the shell isn't fish.</summary>
    HistoryExpansion = 8,

    /// <summary>It is longer than the prompt's row.</summary>
    LongerThanRow = 16,
}

/// <summary>Nothing was written: the user reads the text and says yes first. Every test of the shell is made again after it.</summary>
/// <param name="Id">Handed back in <see cref="RunAgainRequest.Text"/>; good for this text and this shell only.</param>
/// <param name="Drawn">Exactly what would be put on the prompt, whole, with each character outside printable ASCII followed by its code (<c>é\u{00E9}</c>). Shown wrapped, in Saffron's own colours. The user's (confidential).</param>
/// <param name="Shell">The shell it would go to; a new one's tab is already open.</param>
public sealed record RunAgainAsksText(string Id, string Drawn, RunAgainReasons Reasons, ShellId Shell) : RunAgainResult
{
    /// <summary>The places of the codes in <paramref name="Drawn"/>, in order: the command can hold the same letters itself.</summary>
    public IReadOnlyList<TextMark> Codes { get; init; } = [];

    /// <summary>The reasons alone: a log or an exception must never hold the command.</summary>
    public override string ToString() => $"RunAgainAsksText {Reasons}";
}

/// <summary>Nothing was started or written: a new shell is needed in the command's folder, which Saffron asks about first (AC-2a).</summary>
public sealed record RunAgainAsksFolder(ShellFolderQuestion Question) : RunAgainResult;

/// <summary>Nothing was written, and nothing will be. The page says why, and offers Copy when there is a text.</summary>
/// <param name="Copy">The cleaned command, for Copy; null when there is none to copy.</param>
/// <param name="NoShell">For <see cref="RunAgainRefusal.NoShell"/>: why no shell was started.</param>
/// <param name="Opened">A shell that was opened for it and stays open; null when none was.</param>
public sealed record RunAgainRefused(RunAgainRefusal Reason, string? Copy = null, ShellRefusal? NoShell = null, ShellId? Opened = null) : RunAgainResult
{
    /// <summary>The reason alone: a log or an exception must never hold the command.</summary>
    public override string ToString() => $"RunAgainRefused {Reason}";
}

/// <summary>Why a command wasn't put on a prompt. The page writes the sentence.</summary>
public enum RunAgainRefusal
{
    /// <summary>The command never ran: it was denied or refused, or waits (AC-15a). Or the thread has no such command.</summary>
    DidNotRun,

    /// <summary>Nothing is left of it once cleaned.</summary>
    NothingLeft,

    /// <summary>It is longer than <see cref="ShellLimits.MostPasteCharacters"/>.</summary>
    TooLong,

    /// <summary>The folder it ran in is gone, or is now another.</summary>
    CommandFolderGone,

    /// <summary>A new shell was needed, and none was started: see <see cref="RunAgainRefused.NoShell"/>.</summary>
    NoShell,

    /// <summary>The user's shell is one Saffron doesn't know how to do this with safely.</summary>
    ShellNotKnown,

    /// <summary>The new shell wasn't waiting at an empty prompt: its start-up runs a program, or the user had typed in it.</summary>
    NotAtPrompt,

    /// <summary>Its prompt doesn't take a paste as one text (bracketed paste is off).</summary>
    NoBracketedPaste,
}
