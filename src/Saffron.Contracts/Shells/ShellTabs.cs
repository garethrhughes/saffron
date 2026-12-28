using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Shells;

/// <summary>One of the user's own shells (feature 0045), for as long as its tab is there. Never used again for another, and never stored.</summary>
public readonly record struct ShellId(long Value);

/// <summary>A shell's size in cells. The engine keeps it within <see cref="ShellLimits"/>.</summary>
public readonly record struct ShellSize(int Columns, int Rows);

/// <summary>What the user's shells are held to (feature 0045, AC-4, AC-7a and AC-8).</summary>
public static class ShellLimits
{
    /// <summary>Tabs count until they are closed, ended ones too.</summary>
    public const int MostInThread = 8;

    public const int MostInAll = 24;

    /// <summary>Lines kept above the screen, a shell.</summary>
    public const int ScrollbackLines = 10_000;

    /// <summary>Of all shells' scrollback together; past it the oldest lines go (<see cref="ShellTab.ScrollbackCut"/>).</summary>
    public const long ScrollbackBytes = 512L * 1024 * 1024;

    public const int LeastColumns = 2;

    public const int MostColumns = 1_000;

    public const int MostRows = 500;

    /// <summary>The longest paste, in characters; a longer one is refused whole, never cut.</summary>
    public const int MostPasteCharacters = 1024 * 1024;

    /// <summary>Of all pastes that wait in one shell for its program to read them; past it another is refused whole (AC-7a).</summary>
    public const int MostWaitingPasteCharacters = 4 * MostPasteCharacters;

    /// <summary>The longest name a program is given by Saffron.</summary>
    public const int MostProgramCharacters = 32;
}

/// <summary>A thread's shells, whole at each change, in the order they were opened.</summary>
/// <param name="Shells">One for each tab, ended shells included until their tab is closed.</param>
/// <param name="EverOpened">A shell was opened in the thread since Saffron started, closed ones included: the Changes panel says once that the user's own changes show there too (AC-21).</param>
public sealed record ShellTabs(ThreadId Thread, IReadOnlyList<ShellTab> Shells, bool EverOpened);

/// <summary>A shell's tab and bar: only what Saffron itself knows of it. No title, folder or name from a program is ever here (AC-13, AC-13a).</summary>
/// <param name="Number">"Shell 1", "Shell 2": counted in the thread, never given twice while Saffron runs.</param>
/// <param name="Folder">The folder it was started in, as Saffron shows folders (<c>~</c> for home, hidden characters drawn as U+FFFD). It doesn't follow <c>cd</c>. The user's (confidential).</param>
/// <param name="End">How it ended; null while it runs.</param>
public sealed record ShellTab(ShellId Id, int Number, string Folder, ShellEnd? End = null)
{
    public bool IsRunning => End is null;

    /// <summary>The user chose their home folder when Saffron asked (AC-2a), so it isn't in the thread's folder.</summary>
    public bool InHomeFolder { get; init; }

    /// <summary>Its oldest lines were let go to keep all shells within <see cref="ShellLimits.ScrollbackBytes"/>; a notice over it says so, once. Not set by the ordinary limit of 10,000 lines.</summary>
    public bool ScrollbackCut { get; init; }

    /// <summary>An agent's command, of any thread, runs in the folder this shell was started in, or in one inside or around it (AC-21).</summary>
    public bool AgentWorking { get; init; }

    /// <summary>Its number alone: a log or an exception must never hold the folder.</summary>
    public override string ToString() => $"ShellTab {Number}";
}

public enum ShellEndKind
{
    /// <summary>It ended by itself: <see cref="ShellEnd.Code"/> is its exit code.</summary>
    Exited,

    /// <summary>A signal ended it: <see cref="ShellEnd.Code"/> is the signal's number.</summary>
    Signalled,

    /// <summary>It ended and the system didn't tell Saffron how.</summary>
    Unknown,

    /// <summary>Saffron's terminal couldn't go on reading it, and ended it (AC-7a).</summary>
    TerminalFailed,
}

/// <param name="Code">For <see cref="ShellEndKind.Exited"/> and <see cref="ShellEndKind.Signalled"/>; else null.</param>
public sealed record ShellEnd(ShellEndKind Kind, int? Code, DateTimeOffset At);

/// <summary>Programs other than the shells themselves that run in shells: for the question before they are ended, and for what couldn't be ended (AC-5, AC-5b).</summary>
/// <param name="Names">Distinct, cleaned, each at most <see cref="ShellLimits.MostProgramCharacters"/>, at most <see cref="MostNamed"/>. Shown only: never logged or stored.</param>
/// <param name="More">How many more there are than are named.</param>
public sealed record ShellPrograms(IReadOnlyList<string> Names, int More)
{
    public const int MostNamed = 3;

    public static ShellPrograms None { get; } = new([], 0);

    /// <summary>A shell of a thread that is deleted didn't start in time, and Saffron no longer waits for it. If it still comes it is ended, but until then nobody knows whether it works in the thread's folder.</summary>
    public bool HasStarting { get; init; }

    public bool Any => Names.Count + More > 0 || HasStarting;

    /// <summary>The count alone: a log or an exception must never hold a program's name.</summary>
    public override string ToString() => $"ShellPrograms {Names.Count + More}";
}

/// <summary>What would be ended with a thread's shells, or with all of them.</summary>
/// <param name="Shells">Shells that still run.</param>
/// <param name="Programs">What runs in them besides the shells. None: there is nothing to ask about.</param>
public sealed record ShellsRunning(int Shells, ShellPrograms Programs)
{
    public static ShellsRunning None { get; } = new(0, ShellPrograms.None);
}
