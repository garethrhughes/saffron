namespace Saffron.Contracts.Threads;

/// <summary>
/// The colours a command's output is drawn in (ADR 0085, point 5), each of which the UI maps to a colour role; never a number from the program.
/// Black, white, bright black, and 256 and true colour are <see cref="Default"/>, the plain text colour.
/// </summary>
public enum OutputColor
{
    Default, Red, Green, Yellow, Blue, Magenta, Cyan, BrightRed, BrightGreen, BrightYellow, BrightBlue, BrightMagenta, BrightCyan, BrightWhite,
}

/// <summary>A part of a line that isn't plain: <paramref name="Length"/> characters of <see cref="StyledLine.Text"/> from <paramref name="Start"/>.</summary>
public readonly record struct StyledRun(int Start, int Length, OutputColor Color, bool Bold);

/// <summary>
/// One line of a command's output, ready to draw and to copy (feature 0044, AC-9 and AC-10): hidden characters are already codes, a long line is
/// cut with its marker, and nothing in it has to be parsed. A value with no number of its own: its place in its list says which line it is.
/// </summary>
/// <param name="Text">The whole line as it is shown, with no line end. The user's (confidential).</param>
/// <param name="Runs">The parts that aren't plain, in order and never overlapping; the text between them is plain. Empty for most lines.</param>
public readonly record struct StyledLine(string Text, IReadOnlyList<StyledRun> Runs)
{
    /// <summary>Its name alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(StyledLine);
}

/// <summary>
/// Where a command has got to, for its tab (feature 0044, AC-5 and AC-8). <see cref="NotStarted"/>: it waits for the user or for Saffron's checks,
/// or it ended without ever running (denied, refused, the sandbox didn't start), and has no tab. Every other value: it runs, or it ran.
/// </summary>
public enum CommandState
{
    NotStarted,
    Running,

    /// <summary>It ended by itself, with <see cref="CommandRun.ExitCode"/>.</summary>
    Exited,

    /// <summary>The user stopped or paused the thread, or Saffron closed, while it ran.</summary>
    Stopped,

    TimedOut,

    /// <summary>It ended, and Saffron couldn't tell how (ADR 0079).</summary>
    Unknown,
}

/// <summary>Who ran a command: the built-in assistant, an agent, or a workflow's <c>run</c> step.</summary>
public enum CommandActor { Assistant, Agent, RunStep }

/// <summary>What a command's tab needs besides its output (feature 0044): on the command's row, live and from the record alike.</summary>
/// <param name="Text">
/// The command, hidden characters drawn as codes; it may have line ends. Over 64 Ki characters as drawn it is cut, and ends as a cut line does, with how many
/// characters were left. The user's (confidential).
/// </param>
/// <param name="State">
/// A command's tab opens when this first isn't <see cref="CommandState.NotStarted"/>. A quick command may arrive already ended:
/// <see cref="CommandState.Running"/> can be missed, as only a row's newest state is sent.
/// </param>
/// <param name="ExitCode">For <see cref="CommandState.Exited"/> only.</param>
/// <param name="ActorName">The agent's name or the <c>run</c> step's id. Null for the assistant, and for an agent whose name the record doesn't say.</param>
public sealed record CommandRun(string Text, CommandState State, int? ExitCode, CommandActor Actor, string? ActorName)
{
    /// <summary>
    /// <see cref="Text"/> is all of the command (feature 0048, AC-4a.1): not cut, and read from the call's own input. False when that is missing, was cut or can't be read,
    /// and what the row shows stands in for it.
    /// </summary>
    public bool IsWhole { get; init; }

    /// <summary>A hidden character is drawn as its code, so <see cref="Text"/> isn't the command as it ran.</summary>
    public bool HoldsCodes { get; init; }

    /// <summary>It may be offered as the command: it runs or ran, and nothing of it is missing (feature 0048, AC-4a).</summary>
    public bool CanBeCopied => IsWhole && State != CommandState.NotStarted;

    /// <summary>Its name alone: a log or an exception must never hold the command.</summary>
    public override string ToString() => nameof(CommandRun);
}
