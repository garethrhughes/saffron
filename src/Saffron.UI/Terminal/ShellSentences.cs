using System.Globalization;
using Saffron.Contracts.Shells;
using Saffron.UI.Threads;

namespace Saffron.UI.Terminal;

/// <summary>
/// The words about the user's own shell (feature 0045). Those the feature brief writes are the brief's; the rest are PLACEHOLDERS for the designer. A program's name and a folder in
/// them come cleaned from the engine.
/// </summary>
public static class ShellSentences
{
    /// <summary>The terminal's bar, outside what a program can draw on (AC-13a).</summary>
    public const string YourShell = "Your shell";

    public const string OpenShell = "Open a shell";

    /// <summary>The frame's, at the heading's right, after the folder.</summary>
    public const string TypeHere = "you type here";

    /// <summary>"+", for a screen reader and its tooltip (the frame's).</summary>
    public const string NewShell = "New shell";

    /// <summary>The frame's; the button beside the drawer's Maximise.</summary>
    public const string Split = "Split";

    /// <summary>The tooltip of a Split that can't be pressed (DQ-403).</summary>
    public const string SplitNeedsShell = "Open a shell to split";

    /// <summary>For a screen reader, while two are shown: the button reads "Split" then too, as in the frame.</summary>
    public const string SplitOn = "Split, selected";

    /// <summary>The frame's, on a command's bar.</summary>
    public const string RunAgain = "Run again in my shell";

    /// <summary>The frame's (WsRounds), on the rounds card.</summary>
    public const string TakeOver = "Take over in the terminal";

    /// <summary>On the rounds card after that press, while a shell of the thread runs in the open drawer (DQ-411); with the drawer closed, <see cref="TakenOverClosed"/>.</summary>
    public const string TakenOver = "Your shell is open below. The workflow waits for your choice here.";

    public const string TakenOverClosed = "Your shell is open.";

    /// <summary>In a drawer with no tab (AC-1).</summary>
    public const string Empty = "Commands that agents run in this thread show here. You can open a shell of your own too.";

    public const string Copy = "Copy";

    public const string SelectAll = "Select all";

    /// <summary>A notice's × (TerminalDrawer).</summary>
    public const string CloseNotice = "Close this notice";

    /// <summary>The composer's chip and a sent message's (AC-18).</summary>
    public const string FromYourShell = "from your shell";

    /// <summary>Over the text of lines from the user's shell.</summary>
    public const string AttachmentTitle = "From your shell";

    /// <summary>After a paste that was asked about or refused, when the user went on typing.</summary>
    public const string TypingDropped = "What you typed after it wasn't sent.";

    public const string ClipboardSilent = "The program that has the clipboard didn't answer, so nothing was pasted.";

    public const string PasteOverQuestion = "Another question is open. Answer it first, then paste again.";

    public const string OverQuestion = "Another question is open. Answer it first, then try again.";

    public const string SelectionGone = "What you selected has changed. Select it again.";

    public static string SelectedIn(string shell) => $"Selected in {shell}";

    public const string Failed = "That didn't work. Try again.";

    /// <summary>AC-21, in the heading, before the folder.</summary>
    public const string AgentWorking = "An agent is working in this folder";

    /// <summary>AC-21, once in the Changes panel.</summary>
    public const string ChangesToo = "Changes you make in your shell are shown here too.";

    /// <summary>A row under the heading, with no ×; the shell hasn't ended.</summary>
    public const string Lost = "Saffron can't show this shell any more. Close the tab to end it.";

    /// <summary>AC-7a: all shells together keep at most 512 MiB.</summary>
    public const string ScrollbackCut = "The oldest lines were let go: your shells together hold as much as Saffron keeps.";

    // AC-2a: the question before a shell opens on a repository an agent may have made.
    public const string FolderTitle = "Open the shell here?";
    public const string OpenHere = "Open here";
    public const string OpenHome = "Open in my home folder";

    // AC-14: a paste a program would run.
    public const string PasteText = "It has a line end, which works like Return here: what comes before it runs at once.";
    public const string Paste = "Paste";

    /// <summary>It names the shell.</summary>
    public static string PasteTitle(string shell) => $"Paste this text into {shell}?";

    // AC-16: the command before it goes on the prompt.
    public const string RunAgainPut = "Put on my prompt";

    /// <summary>It is put there, and not run.</summary>
    public const string RunAgainText = "It runs only when you press Return there.";

    /// <summary>Bash's other way into its history.</summary>
    public const string CaretHistory = "Your shell may read a line that starts with ^ as a change to your last command.";

    public static string RunAgainTitle(string shell) => $"Put this on the prompt of {shell}?";

    // AC-5: before programs are ended.
    public const string CloseAnyway = "End and close";
    public const string StillRunningTitle = "Still running";
    public const string NotStartedTitle = "A shell didn't start";

    public static string CloseTitle(string shell) => $"Close {shell}?";

    public const string QuitTitle = "Quit Saffron?";
    public const string QuitUnknownText = "Saffron can't tell what runs in your shells. Quit anyway?";
    public const string QuitAnyway = "End and quit";

    // While it takes longer than a moment.
    public const string EndingTitle = "Quitting Saffron";
    public const string EndingText = "Ending what runs in your shells\u2026";
    public const string EndingHide = "Hide";

    /// <summary>AC-18a, under a chip of the user's shell.</summary>
    public static string GoesTo(string provider) => $"This goes to {provider} when you send. Check it for passwords and keys.";

    /// <summary>A chip's words: "3 lines from your shell".</summary>
    public static string LinesFromShell(int count) => string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "line" : "lines")} {FromYourShell}");

    /// <summary>"Shell 1": never named by a program (AC-13a).</summary>
    public static string Tab(int number) => string.Create(CultureInfo.InvariantCulture, $"Shell {number}");

    /// <summary>The question's text; the first is the brief's own.</summary>
    public static string FolderText(ShellFolderFinding finding) => finding switch
    {
        ShellFolderFinding.Repository => "An agent may have made the git repository in this folder. Your shell's prompt can run programs that its settings name, as you. Open the shell here?",
        _ => "Saffron couldn't tell whether an agent has made a git repository in this folder. Your shell's prompt can run programs that a repository's settings name, as you. Open the shell here?",
    };

    /// <summary>How it ended, in its tab: "Ended with code 1 at 14:32."</summary>
    public static string Ended(ShellEnd end, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(end);
        string at = RunSentences.ClockTime(end.At, zone);
        return end.Kind switch
        {
            ShellEndKind.Exited when end.Code is { } code => string.Create(CultureInfo.InvariantCulture, $"Ended with code {code} at {at}."),
            ShellEndKind.Signalled when end.Code is { } signal => string.Create(CultureInfo.InvariantCulture, $"Ended by signal {signal} at {at}."),
            ShellEndKind.TerminalFailed => $"Saffron's terminal couldn't show what a program printed, and ended this shell at {at}.",
            _ => $"Ended at {at}. Saffron couldn't tell how.",
        };
    }

    /// <summary>Why no shell was started.</summary>
    public static string Refused(ShellRefusal reason) => reason switch
    {
        ShellRefusal.NotSupported => "Saffron can't open a shell on this system yet.",
        ShellRefusal.ThreadNotFound => "This thread is gone.",
        ShellRefusal.ThreadEnding => "This thread's folder is being removed, so no new shell can start in it.",
        ShellRefusal.SaffronClosing => "Saffron is closing.",
        ShellRefusal.TooManyInThread => string.Create(CultureInfo.InvariantCulture, $"A thread has at most {ShellLimits.MostInThread} shells. Close one first."),
        ShellRefusal.TooManyInAll => string.Create(CultureInfo.InvariantCulture, $"Saffron has at most {ShellLimits.MostInAll} shells open. Close one first, here or in another thread."),
        ShellRefusal.FolderGone => "This thread's folder is gone, or can't be opened.",
        ShellRefusal.FolderChanged => "This thread's folder isn't the one it was: it is a link now, or another folder. No shell was opened in it.",
        ShellRefusal.HomeGone => "Your home folder can't be opened.",
        ShellRefusal.NoShellInAccount => "Your account on this computer doesn't name a shell.",
        ShellRefusal.ShellMissing => "The shell your account names isn't there, or can't be run.",
        ShellRefusal.ShellNotAllowed => "Your account is set to have no shell.",
        ShellRefusal.EnvironmentUnreadable => "Saffron couldn't read the environment it was started with, which your shell needs.",
        _ => "The shell couldn't be started.",
    };

    /// <summary>A shell can't be started where the user expects one; otherwise it is a limit, or Saffron or the thread is ending.</summary>
    public static bool Warns(ShellRefusal reason) => reason is not (ShellRefusal.NotSupported or ShellRefusal.ThreadNotFound or ShellRefusal.ThreadEnding or ShellRefusal.SaffronClosing
        or ShellRefusal.TooManyInThread or ShellRefusal.TooManyInAll);

    /// <summary>Why a command isn't on the prompt; Copy stands beside it when there is a text.</summary>
    public static string Refused(RunAgainRefused refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            RunAgainRefusal.DidNotRun => "This command didn't run, so it can't be run again.",
            RunAgainRefusal.NothingLeft => "There is nothing in this command that can be put on a prompt.",
            RunAgainRefusal.TooLong => "This command is too long to put on a prompt.",
            RunAgainRefusal.CommandFolderGone => "The folder this command ran in is gone, or is another one now.",
            RunAgainRefusal.NoShell => Refused(refused.NoShell ?? ShellRefusal.StartFailed),
            RunAgainRefusal.ShellNotKnown => "Saffron can put a command on the prompt of bash and fish only. Nothing was written.",
            RunAgainRefusal.NotAtPrompt => "The new shell wasn't waiting at an empty prompt, so nothing was written.",
            _ => "Your shell's prompt doesn't take pasted text safely, so nothing was written.",
        };
    }

    /// <summary>Why the text is shown first: a sentence for each reason.</summary>
    public static IReadOnlyList<string> Reasons(RunAgainReasons reasons, string drawn)
    {
        List<string> sentences = [];
        Add(RunAgainReasons.Cleaned, "Saffron took out characters that can't be seen or that a prompt would act on, so this isn't exactly what the agent ran.");
        Add(RunAgainReasons.SeveralLines, "It has several lines.");
        Add(RunAgainReasons.NotAscii, "It has characters that can look like others. Each is shown with its code.");
        Add(RunAgainReasons.HistoryExpansion, drawn.Contains('!', StringComparison.Ordinal) ? "Your shell may replace ! with a command from its history." : CaretHistory);
        Add(RunAgainReasons.LongerThanRow, "It is longer than one row of your prompt.");
        return sentences;

        void Add(RunAgainReasons reason, string sentence)
        {
            if (reasons.HasFlag(reason))
            {
                sentences.Add(sentence);
            }
        }
    }

    /// <summary>Why nothing was pasted; empty when there is nothing to say.</summary>
    public static string Refused(ShellPasteRefusal reason) => reason switch
    {
        ShellPasteRefusal.Empty => string.Empty,
        ShellPasteRefusal.TooLong => "That is more text than Saffron pastes at once.",
        ShellPasteRefusal.TooMuchWaiting => "The program in this shell hasn't read what you pasted before, so nothing more was pasted.",
        ShellPasteRefusal.Ended => "This shell has ended.",
        _ => "Another program is running in the shell now, so nothing was pasted.",
    };

    public static string CloseText(ShellPrograms programs) => $"{Running(programs)} in it, and will be ended.";

    /// <summary>One question for every shell (AC-5).</summary>
    public static string QuitText(ShellsRunning running)
    {
        ArgumentNullException.ThrowIfNull(running);
        return $"{Running(running.Programs)} in your {(running.Shells == 1 ? "shell" : "shells")}, and will be ended.";
    }

    /// <summary>In the question before a thread is deleted; empty when nothing runs in its shells.</summary>
    public static string DeleteText(ShellsRunning running)
    {
        ArgumentNullException.ThrowIfNull(running);
        return !running.Programs.Any ? string.Empty : $"{Running(running.Programs)} in this thread's {(running.Shells == 1 ? "shell" : "shells")}, and will be ended.";
    }

    /// <summary>The title over <see cref="StillRunning"/>.</summary>
    public static string LeftTitle(ShellPrograms left)
    {
        ArgumentNullException.ThrowIfNull(left);
        return left.Names.Count + left.More > 0 ? StillRunningTitle : NotStartedTitle;
    }

    /// <summary>What Saffron may not end, such as a <c>sudo</c> (AC-5b), and that a shell didn't start in time; empty when there is neither.</summary>
    public static string StillRunning(ShellPrograms left)
    {
        ArgumentNullException.ThrowIfNull(left);
        int count = left.Names.Count + left.More;
        string running = count == 0 ? string.Empty : $"{Running(left)} still: Saffron isn't allowed to end {(count == 1 ? "it" : "them")}. The terminal is closed.";
        return !left.HasStarting ? running : $"{running} A shell of this thread didn't start in time. Saffron ends it if it still does.".TrimStart();
    }

    /// <summary>As <see cref="StillRunning"/>, after a thread was deleted: its folder is kept until Saffron next starts, and longer while the program still works in it (AC-5a).</summary>
    public static string KeptFolder(ShellPrograms left) => StillRunning(left) is { Length: > 0 } sentence ? sentence + " The thread's folder is kept for now. Saffron removes it when it next starts." : string.Empty;

    /// <summary>"vim is running", "vim and top are running", "vim, top and 2 more are running".</summary>
    private static string Running(ShellPrograms programs)
    {
        ArgumentNullException.ThrowIfNull(programs);
        List<string> named = [.. programs.Names];
        if (programs.More > 0)
        {
            string more = programs.More.ToString(CultureInfo.InvariantCulture);
            named.Add(named.Count > 0 ? $"{more} more" : programs.More == 1 ? "1 program" : $"{more} programs");
        }

        string list = named.Count > 1 ? string.Join(", ", named[..^1]) + " and " + named[^1] : named.Count == 1 ? named[0] : "A program";
        return $"{list} {(programs.Names.Count + programs.More > 1 ? "are" : "is")} running";
    }
}
