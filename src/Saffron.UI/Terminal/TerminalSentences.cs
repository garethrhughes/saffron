using System.Globalization;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Terminal;

/// <summary>The terminal drawer's words (feature 0044; frame WsTerminal). TerminalDrawer and TerminalMessages have those it lacks.</summary>
public static class TerminalSentences
{
    /// <summary>A tab's command is cut to this many characters, the ellipsis one of them (AC-6).</summary>
    public const int LabelCharacters = 32;

    /// <summary>A tooltip has at most this much of a command.</summary>
    public const int TooltipLines = 6;

    public const int TooltipCharacters = 400;

    /// <summary>Beside the composer or on a card, when the engine couldn't take what was sent.</summary>
    public const string NotSent = "Your message wasn't sent. It is still here, with its lines.";

    public const string Terminal = "Terminal";
    public const string Maximise = "Maximise";
    public const string Restore = "Restore";
    public const string CloseDrawer = "Close terminal";
    public const string Tabs = "Commands";
    public const string Splitter = "Terminal height";
    public const string Empty = "Commands that agents run in this thread show here.";
    public const string Waiting = "Waiting for you";
    public const string ReadOnly = "read only";
    public const string AgentTab = "Run by an agent, read only";
    public const string SendSelection = "Send selection to thread";
    public const string JumpToEnd = "Jump to the end";
    public const string OpenInTerminal = "open in terminal";
    public const string Reading = "Reading the output.";
    public const string NoOutputYet = "No output yet.";
    public const string NoOutput = "No output.";
    public const string NoOutputKept = "No output kept.";
    public const string StartCut = "Earlier output isn't shown.";
    public const string EndCut = Threads.RunSentences.OutputCut;
    public const string TooManyAttachments = "A message takes at most 5 selections. Send this one first, or remove a selection.";
    public const string TooLongAttachments = "That is more text than one message takes. Select fewer lines.";
    public const string UnreadableAttachment = "An attachment that can't be read";

    public const string UnreadableText = "This attachment can't be read.";

    /// <summary>
    /// The command on one line, cut at its end to <see cref="LabelCharacters"/>; never between the two halves of one character. One of several lines is its
    /// first and how many more there are, so it is never taken for its first alone.
    /// </summary>
    public static string Label(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string[] lines = command.ReplaceLineEndings("\n").Trim().Split('\n');
        string more = lines.Length switch
        {
            1 => string.Empty,
            2 => " … 1 more line",
            _ => string.Create(CultureInfo.InvariantCulture, $" … {lines.Length - 1} more lines"),
        };
        string first = lines[0].TrimEnd();
        if (first.Length + more.Length <= LabelCharacters)
        {
            return first + more;
        }

        string end = more.Length > 0 ? more : "…";
        int kept = LabelCharacters - end.Length;
        if (char.IsHighSurrogate(first[kept - 1]))
        {
            kept--;
        }

        return first[..kept].TrimEnd() + end;
    }

    /// <summary>
    /// A command on a tooltip: whole when it is short; else its first lines and how much is left out, as a tooltip grows with its text and a command can be
    /// 64 Ki characters long.
    /// </summary>
    public static string Tooltip(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string[] lines = command.ReplaceLineEndings("\n").Split('\n');
        string shown = string.Join('\n', lines.Take(TooltipLines));
        if (shown.Length > TooltipCharacters)
        {
            shown = shown[..(char.IsHighSurrogate(shown[TooltipCharacters - 1]) ? TooltipCharacters - 1 : TooltipCharacters)];
        }

        int left = command.ReplaceLineEndings("\n").Length - shown.Length;
        return left > 0 ? shown + Threads.FileViewSentences.CutMarker(left) : command;
    }

    /// <summary>A command as one line: its line ends drawn as spaces.</summary>
    public static string OneLine(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.ReplaceLineEndings(" ").Trim();
    }

    /// <summary>Who ran it (AC-8). The assistant has no name; nor has an agent the record doesn't name.</summary>
    public static string RunBy(CommandRun run) => run switch
    {
        { Actor: CommandActor.RunStep, ActorName: { } step } => $"Run by step {step}",
        { Actor: CommandActor.RunStep } => "Run by the workflow",
        { Actor: CommandActor.Agent, ActorName: { } agent } => $"Run by {agent}",
        { Actor: CommandActor.Agent } => "Run by an agent",
        _ => "Run by the assistant",
    };

    /// <summary>How it ended, in words (AC-8); null while it runs.</summary>
    public static string? End(CommandRun run) => run.State switch
    {
        CommandState.Exited when run.ExitCode is int code => string.Create(CultureInfo.InvariantCulture, $"exited with code {code}"),
        CommandState.Stopped => "stopped",
        CommandState.TimedOut => "timed out",
        CommandState.Exited or CommandState.Unknown => "Saffron couldn't tell how it ended",
        _ => null,
    };

    /// <summary>A tab's name (AC-19): its state first, as a command can hold words that look like one, then the whole command.</summary>
    public static string TabName(CommandRun run) => $"{End(run) ?? "running"}, {OneLine(run.Text)}, {AgentTab}";

    public static string CloseTab(CommandRun run) => $"Close {OneLine(run.Text)}";

    public static string LinesSelected(long count) => count == 1 ? "1 line selected" : string.Create(CultureInfo.InvariantCulture, $"{count} lines selected");

    /// <summary>A chip's second half (AC-14).</summary>
    public static string LinesFromTerminal(int count) => count == 1 ? "1 line from the terminal" : string.Create(CultureInfo.InvariantCulture, $"{count} lines from the terminal");

    public static string LineCount(int count) => string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "line" : "lines")}");

    /// <summary>A chip's second word: the user's own shell is named, as a command isn't.</summary>
    public static string LinesFrom(AttachmentSource source, int count) => source == AttachmentSource.Shell ? ShellSentences.LinesFromShell(count) : LinesFromTerminal(count);

    public static string AttachmentName(string command, int lines, AttachmentSource source = AttachmentSource.Command) =>
        source == AttachmentSource.Shell ? LinesFrom(source, lines) : $"{OneLine(command)}, {LinesFromTerminal(lines)}";

    public static string RemoveAttachment(string command, int lines, AttachmentSource source = AttachmentSource.Command) => $"Remove {AttachmentName(command, lines, source)}";

    /// <summary>The text's name in the accessible tree.</summary>
    public static string OutputOf(CommandRun run) => $"Output of {OneLine(run.Text)}";

    /// <summary>The drawer's foot: the thread's place, then its branch (AC-8).</summary>
    public static string Foot(ThreadLocation location) => location.Workspace switch
    {
        WorkspaceKind.Worktree => $"worktree: {location.Branch}",
        WorkspaceKind.Checkout => location.Branch is { } branch ? $"my checkout: {branch}" : "my checkout",
        _ => location.Label,
    };

    /// <summary>A printed line, for a screen reader: named as output, so that no printed words pass for Saffron's own.</summary>
    public static string OutputLine(string text) => $"Output: {text}";

    /// <summary>A line of the command itself, for a screen reader.</summary>
    public static string CommandLine(string text) => $"Command: {text}";

    /// <summary>Saffron's own words beside a program's, for a screen reader: a program can print the same.</summary>
    public static string OwnWords(string words) => $"Saffron: {words}";

    public static string? Refusal(AttachmentRefusal refusal) => refusal switch
    {
        AttachmentRefusal.TooMany => TooManyAttachments,
        AttachmentRefusal.TooLong => TooLongAttachments,
        _ => null,
    };
}
