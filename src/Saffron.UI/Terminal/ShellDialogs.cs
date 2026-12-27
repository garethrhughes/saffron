using Saffron.Contracts.Shells;
using Saffron.UI.Controls;

namespace Saffron.UI.Terminal;

/// <summary>
/// The questions about the user's shells (feature 0045). Each is asked for by the user's own press, and No has the focus and is what Escape gives.
/// </summary>
public static class ShellDialogs
{
    private const string Cancel = "Cancel";
    private const string No = "Don't paste";

    /// <summary>The button that goes on, in each but the folder's.</summary>
    public const int Yes = 1;

    /// <summary>AC-14: the text as it would be sent. It names the shell.</summary>
    public static DialogRequest Paste(string shell, ShellPasteAsks asks, bool droppedTyping)
    {
        ArgumentNullException.ThrowIfNull(asks);
        return Asked(
            ShellSentences.PasteTitle(shell),
            droppedTyping ? $"{ShellSentences.PasteText} {ShellSentences.TypingDropped}" : ShellSentences.PasteText,
            [new DialogButton(No, DialogButtonKind.Ghost), new DialogButton(ShellSentences.Paste, DialogButtonKind.Raised)],
            DialogText.Of(asks.Text));
    }

    /// <summary>AC-16: exactly what would be on the prompt, under each reason it is shown: one is a sentence, several are points (DQ-405).</summary>
    public static DialogRequest RunAgain(string shell, RunAgainAsksText asks)
    {
        ArgumentNullException.ThrowIfNull(asks);
        IReadOnlyList<string> reasons = ShellSentences.Reasons(asks.Reasons, asks.Drawn);
        return Asked(
            ShellSentences.RunAgainTitle(shell),
            reasons.Count == 1 ? reasons[0] : null,
            [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(ShellSentences.RunAgainPut, DialogButtonKind.Raised)],
            DialogText.Of(asks.Drawn, asks.Codes)) with
        {
            Points = reasons.Count > 1 ? reasons : [],
            Closing = ShellSentences.RunAgainText,
        };
    }

    /// <summary>AC-2a.</summary>
    public static DialogRequest Folder(ShellFolderQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        DialogButton cancel = new(Cancel, DialogButtonKind.Ghost), here = new(ShellSentences.OpenHere, DialogButtonKind.Raised);
        return Asked(
            ShellSentences.FolderTitle,
            ShellSentences.FolderText(question.Finding),
            question.OffersHome ? [cancel, here, new DialogButton(ShellSentences.OpenHome, DialogButtonKind.Raised)] : [cancel, here],
            DialogText.Of(question.Folder),
            DialogWidth.Wide);
    }

    /// <summary>What a button of <see cref="Folder"/> answers; null for Cancel.</summary>
    public static ShellFolderChoice? FolderChoice(ShellFolderQuestion question, int button)
    {
        ArgumentNullException.ThrowIfNull(question);
        return button switch
        {
            Yes => ShellFolderChoice.Here,
            2 when question.OffersHome => ShellFolderChoice.Home,
            _ => null,
        };
    }

    /// <summary>AC-5.</summary>
    public static DialogRequest Close(string shell, ShellPrograms programs) => Asked(
        ShellSentences.CloseTitle(shell),
        ShellSentences.CloseText(programs),
        [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(ShellSentences.CloseAnyway, DialogButtonKind.Danger)]);

    /// <summary>AC-5: once for all shells.</summary>
    /// <param name="text">What runs in them, or that nobody can tell.</param>
    public static DialogRequest Quit(string text) => Asked(
        ShellSentences.QuitTitle,
        text,
        [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(ShellSentences.QuitAnyway, DialogButtonKind.Danger)]);

    /// <summary>Lines of the user's shell, to look through before they are sent or after (DQ-407).</summary>
    /// <param name="reminder">Where they go when they are sent; null once they were.</param>
    public static DialogRequest Lines(string text, int count, string? from, string? reminder) => new(
        ShellSentences.AttachmentTitle, [], [], [new DialogButton(Threads.FileViewSentences.Close, DialogButtonKind.Raised)], FocusedButton: 0, CancelButton: 0, DialogWidth.Wide, Text: DialogText.Of(text))
    {
        Caption = from is null ? TerminalSentences.LineCount(count) : $"{from} \u00b7 {TerminalSentences.LineCount(count)}",
        Reminder = reminder,
    };

    /// <summary>AC-5: the window waits for what is ended. Closing this changes nothing of that.</summary>
    public static DialogRequest Ending() => new(
        ShellSentences.EndingTitle, [new DialogRun(ShellSentences.EndingText)], [], [new DialogButton(ShellSentences.EndingHide, DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0)
    {
        IsWorking = true,
    };

    /// <summary>AC-5b, where there is no drawer to say it in: Saffron opens it by itself.</summary>
    public static DialogRequest StillRunning(string sentence, string title = ShellSentences.StillRunningTitle) => new(
        title, [new DialogRun(sentence)], [], [new DialogButton(Threads.FileViewSentences.Close, DialogButtonKind.Raised)], FocusedButton: 0, CancelButton: 0);

    private static DialogRequest Asked(string title, string? body, IReadOnlyList<DialogButton> buttons, DialogText? text = null, DialogWidth width = DialogWidth.Standard) => new(
        title, body is null ? [] : [new DialogRun(body)], [], buttons, FocusedButton: 0, CancelButton: 0, text is null ? width : DialogWidth.Wide, Text: text)
    {
        IsAskedFor = true,
    };
}
