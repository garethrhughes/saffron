using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>The file view's words (WorkflowCards; DQ-193, DQ-194).</summary>
public static class FileViewSentences
{
    /// <summary>Beside the path in the file view's header (DQ-193).</summary>
    public const string ReadOnly = "Read-only";

    public const string Close = "Close";

    public const string OutsideThread = "This file is outside the thread's folder, so Saffron won't open it.";

    public const string Missing = "There's no file at this path any more.";

    public const string TooLarge = "This file is larger than 2 MiB, too large to open here.";

    public const string NotText = "This file isn't text, so Saffron can't show it.";

    /// <summary>
    /// DQ-194's sentence for a refusal. A folder, a pipe or a device is not text to the reader, so it takes the not-text
    /// sentence: DQ-194 has four and the engine five reasons.
    /// </summary>
    public static string Refusal(FileViewRefusal reason) => reason switch
    {
        FileViewRefusal.OutsideThread => OutsideThread,
        FileViewRefusal.Missing => Missing,
        FileViewRefusal.TooLarge => TooLarge,
        _ => NotText,
    };

    /// <summary>The dialog for <paramref name="path"/>: its text read-only, or DQ-194's sentence under the path.</summary>
    public static DialogRequest DialogFor(string path, FileViewResult result) => result switch
    {
        FileViewText text => new DialogRequest(
            path, [], [], [new DialogButton(Close, DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0,
            DialogWidth.File, LiteralTitle: true, File: new DialogFile(text.Text, text.IsMarkdown), TitleMark: ReadOnly),
        FileViewRefused refused => Refused(path, refused.Reason),
        _ => Refused(path, FileViewRefusal.NotText),
    };

    private static DialogRequest Refused(string path, FileViewRefusal reason) => new(
        path, [new DialogRun(Refusal(reason))], [], [new DialogButton(Close, DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0,
        LiteralTitle: true);
}

/// <summary>
/// Opens a path a thread's step named, read-only, in the window's dialog (feature 0018, section 4; AC-7; DQ-193): the engine
/// reads it, off the UI thread, confined to the thread's folder and its project's reports; the UI never touches the file,
/// and nothing is handed to the OS to open. Closing it puts keyboard focus back where it was: the link.
/// </summary>
public sealed class FileViewer(ThreadServices services, ThreadId thread)
{
    /// <summary>Asks the engine for <paramref name="path"/> and shows what it gave; completes when the dialog closes.</summary>
    public async Task OpenAsync(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        FileViewResult result = await Task.Run(() => services.Files.ReadForViewAsync(thread, path, CancellationToken.None)).ConfigureAwait(false);
        await services.Dialogs.ShowFromAnyThreadAsync(services.Ui, FileViewSentences.DialogFor(path, result)).ConfigureAwait(false);
    }

    /// <summary><see cref="OpenAsync"/> for a link or a button: what it shows is its own; nothing waits on it.</summary>
    public void Open(string path) => _ = OpenAsync(path);
}
