using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>Why a file is opened (feature 0050, AC-11): whoever opens the file view says so, and nothing is taken for granted.</summary>
public enum FileViewReason
{
    /// <summary>To read it: it starts as it reads best, unless what it is or what waits for an answer says otherwise.</summary>
    ToRead,

    /// <summary>To judge it: an answer, a commit or a review hangs on it. It starts on its source, which leaves nothing for a drawing to change.</summary>
    ToJudge,
}

/// <summary>The file view's words (WorkflowCards; DQ-193, DQ-194) and how its text is cut into rows.</summary>
public static class FileViewSentences
{
    /// <summary>Beside the path in the file view's header (DQ-193).</summary>
    public const string ReadOnly = "Read-only";

    public const string Close = "Close";

    /// <summary>The switch at the right of the title of a Markdown file (DQ-544).</summary>
    public const string Formatted = "Formatted";

    public const string Source = "Source";

    /// <summary>The switch as a whole, for a screen reader.</summary>
    public static string SwitchName(bool isFormatted) => $"Show as: {(isFormatted ? Formatted : Source)}";

    /// <summary>AC-12: why a Markdown file is its source only.</summary>
    public static string WhyNotFormatted(FileNotFormatted reason) => reason switch
    {
        FileNotFormatted.TooManyBlocks => "This file has more than 5,000 parts, so only its source is shown.",
        FileNotFormatted.LongLine => "This file has a line of more than 2,000 characters, so only its source is shown.",
        FileNotFormatted.LargeBlock => "This file has a part of more than 30,000 characters, so only its source is shown.",
        _ => "Saffron couldn't read this file as Markdown, so only its source is shown.",
    };

    public const string OutsideThread = "This file is outside the thread's folder, so Saffron won't open it.";

    public const string Missing = "There's no file at this path any more.";

    public const string TooLarge = "This file is larger than 2 MiB, too large to open here.";

    public const string NotText = "This file isn't text, so Saffron can't show it.";

    /// <summary>DQ-199: permission denied.</summary>
    public const string NotAllowed = "Saffron isn't allowed to read this file.";

    /// <summary>DQ-199.</summary>
    public const string Folder = "This is a folder, not a file.";

    /// <summary>DQ-199: a device, a socket or a pipe.</summary>
    public const string NotRegular = "This isn't a regular file, so Saffron won't open it.";

    /// <summary>
    /// The most characters of one line drawn (infosec over 4c, M-3): the diff's bound (ADR 0033), so a 2 MiB line written by
    /// an agent never becomes one label on the UI thread. The rest is counted by the row's marker.
    /// </summary>
    public const int MaxLineCharacters = 2000;

    /// <summary>DQ-194's and DQ-199's sentence for a refusal: one each.</summary>
    public static string Refusal(FileViewRefusal reason) => reason switch
    {
        FileViewRefusal.OutsideThread => OutsideThread,
        FileViewRefusal.Missing => Missing,
        FileViewRefusal.TooLarge => TooLarge,
        FileViewRefusal.NotAllowed => NotAllowed,
        FileViewRefusal.Folder => Folder,
        FileViewRefusal.NotAFile => NotRegular,
        _ => NotText,
    };

    /// <summary>
    /// The file's rows: one per line, with no empty row after a final line end; a line over <see cref="MaxLineCharacters"/>
    /// cut there, never inside a surrogate pair, and ended with <see cref="CutMarker"/> (DQ-198). Run off the UI thread.
    /// </summary>
    public static IReadOnlyList<FileLine> LinesOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = text.Split('\n');
        int count = lines.Length > 1 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        FileLine[] rows = new FileLine[count];
        for (int index = 0; index < count; index++)
        {
            (string drawn, int left) = Cut(lines[index]);
            rows[index] = new FileLine(drawn, left);
        }

        return rows;
    }

    /// <summary>
    /// <paramref name="line"/> as one row draws it: whole when it is at most <see cref="MaxLineCharacters"/>, else cut there,
    /// never inside a surrogate pair, and ended with <see cref="CutMarker"/>; with how many characters were cut.
    /// </summary>
    public static (string Text, int CutCharacters) Cut(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Length <= MaxLineCharacters)
        {
            return (line, 0);
        }

        int cut = char.IsHighSurrogate(line[MaxLineCharacters - 1]) ? MaxLineCharacters - 1 : MaxLineCharacters;
        return (line[..cut] + CutMarker(line.Length - cut), line.Length - cut);
    }

    /// <summary>DQ-198: what ends a cut line, on the line itself: "…1,046,575 more characters".</summary>
    public static string CutMarker(int left) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"…{left:N0} more characters");

    /// <summary>The dialog for <paramref name="path"/>: its text read-only, or DQ-194's sentence under the path.</summary>
    /// <param name="startsFormatted">Whether a Markdown file starts on Formatted (AC-11a); nothing for any other.</param>
    /// <param name="openLink">What a press on a link of a formatted file does; null: links are text with their address.</param>
    public static DialogRequest DialogFor(string path, FileViewResult result, bool startsFormatted, Action<TextLink, string>? openLink = null) => result switch
    {
        FileViewText text => new DialogRequest(
            path, [], [], [new DialogButton(Close, DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0,
            DialogWidth.File, LiteralTitle: true, TitleMark: ReadOnly,
            Check: text.Blocks.Count > 0 ? new DialogCheck(Formatted, Source, startsFormatted) : null,
            File: new DialogFile(LinesOf(text.Text))
            {
                Blocks = text.Blocks,
                WhyNotFormatted = text.NotFormatted is { } why ? WhyNotFormatted(why) : null,
                OpenLink = openLink,
            }),
        FileViewRefused refused => Refused(path, refused.Reason),
        _ => Refused(path, FileViewRefusal.NotText),
    };

    /// <summary>A refusal with DQ-194's sentence under the path.</summary>
    public static DialogRequest Refused(string path, FileViewRefusal reason) => new(
        path, [new DialogRun(Refusal(reason))], [], [new DialogButton(Close, DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0,
        LiteralTitle: true);
}

/// <summary>
/// Opens a path a thread's step named, read-only, in the window's dialog (feature 0018, section 4; AC-7; DQ-193): the engine
/// reads it, confined to the thread's folder and its project's reports; the UI never touches the file, and nothing is
/// handed to the OS to open. Closing it puts keyboard focus back where it was: the link. One open at a time: another asked
/// for while one is being read or shown is ignored (infosec over 4c, L-4).
/// </summary>
/// <param name="isOnWaitingCard">Whether a card that waits for an answer shows a path (feature 0050, AC-11a, 3): then it is opened to be judged, wherever it is opened from. Asked on the UI thread.</param>
/// <param name="copy">Puts a link's address on the clipboard, in the thread's one way; null without a clipboard.</param>
/// <param name="stopped">Cancelled when the thread's view goes: a read still running is stopped.</param>
public sealed class FileViewer(ThreadServices services, ThreadId thread, Func<string, bool> isOnWaitingCard, Action<string>? copy, CancellationToken stopped)
{
    private readonly ReplyLinkDialog _links = new(services, copy) { IsOfFile = true };
    private int _open;

    // The link that was pressed in the file, which gives way to the question about it.
    private (TextLink Link, string Text)? _pressed;

    /// <summary>Asks the engine for <paramref name="path"/> and shows what it gave, unless one is already open.</summary>
    /// <param name="reason">Said by whoever opens it: there is no default (AC-11).</param>
    public void Open(string path, FileViewReason reason)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Interlocked.Exchange(ref _open, 1) == 0)
        {
            _ = ShowAsync(() => RequestAsync(path, reason));
        }
    }

    /// <summary>The text of an attachment of a message that was sent (feature 0044, AC-16), under its command, unless something is already open.</summary>
    public void OpenAttachment(long messageSeq, int index, SentAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (Interlocked.Exchange(ref _open, 1) == 0)
        {
            string title = attachment.Source == AttachmentSource.Shell ? Terminal.ShellSentences.AttachmentTitle : Terminal.TerminalSentences.Label(attachment.Command);
            _ = ShowAsync(() => AttachmentRequestAsync(messageSeq, index, title, attachment.Source == AttachmentSource.Shell));
        }
    }

    /// <summary>Lines of the user's shell on a message that isn't sent yet (feature 0045, AC-18a): the exact text, in Saffron's own colours, to look through before it goes; what can't be seen in it is its code.</summary>
    /// <param name="reminder">Where it goes, said there too (DQ-407).</param>
    public void OpenUnsent(MessageAttachment attachment, string reminder)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (Interlocked.Exchange(ref _open, 1) == 0)
        {
            _ = ShowAsync(() => Task.FromResult(Terminal.ShellDialogs.Lines(attachment.Text, attachment.LineCount, attachment.ShownAs, reminder)));
        }
    }

    private async Task<DialogRequest> AttachmentRequestAsync(long messageSeq, int index, string title, bool isFromShell)
    {
        IReadOnlyList<string>? lines = null;
        try
        {
            lines = await services.Threads.ReadAttachmentAsync(thread, messageSeq, index, stopped).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !stopped.IsCancellationRequested)
        {
            // Said as an attachment that can't be read.
        }

        return lines is null
            ? new DialogRequest(title, [new DialogRun(Terminal.TerminalSentences.UnreadableText)], [], [new DialogButton(FileViewSentences.Close, DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0, LiteralTitle: true)
            : isFromShell ? Terminal.ShellDialogs.Lines(string.Join('\n', lines), lines.Count, from: null, reminder: null)
            : FileViewSentences.DialogFor(title, new FileViewText(string.Join('\n', lines), IsMarkdown: false), startsFormatted: false);
    }

    private async Task ShowAsync(Func<Task<DialogRequest>> ask)
    {
        try
        {
            // Off the UI thread: the read, and cutting up to 2 MiB into rows.
            DialogRequest request = await Task.Run(ask, stopped).ConfigureAwait(false);
            while (true)
            {
                _pressed = null;
                DialogAnswer answer = await services.Dialogs.AskFromAnyThreadAsync(services.Ui, request).ConfigureAwait(false);
                if (_pressed is not { } pressed || stopped.IsCancellationRequested)
                {
                    return;
                }

                // There is one dialog at a time: the file gives way to the question, and comes back as it was left.
                await AskAboutAsync(pressed.Link, pressed.Text).ConfigureAwait(false);
                request = request with { Check = request.Check! with { IsChecked = answer.Checked } };
            }
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            // The thread's view went while the file was read: nothing to show it in.
        }
        finally
        {
            Volatile.Write(ref _open, 0);
        }
    }

    private Task AskAboutAsync(TextLink link, string text)
    {
        TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        services.Ui.Post(() => _ = RelayAsync());
        return answered.Task;

        async Task RelayAsync()
        {
            await _links.OpenAsync(link, text).ConfigureAwait(false);
            answered.TrySetResult();
        }
    }

    // A link of the file, on the UI thread.
    private void OnLink(TextLink link, string text)
    {
        if (services.Dialogs.Current?.File is not null)
        {
            _pressed = (link, text);
            services.Dialogs.Cancel();
        }
    }

    // A symbolic link has two names, and a card can show either (AC-11a, 3).
    private Task<bool> IsOnWaitingCardAsync(string path, string? opened)
    {
        TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        services.Ui.Post(() => answer.TrySetResult(isOnWaitingCard(path) || (opened is not null && isOnWaitingCard(opened))));
        return answer.Task.WaitAsync(stopped);
    }

    // The engine logs whether a path was shown or refused, and why, never the path; the UI has no log of its own. A read
    // that failed some other way is said as the not-text refusal, the nearest of DQ-194's four: the user is never left
    // with nothing.
    private async Task<DialogRequest> RequestAsync(string path, FileViewReason reason)
    {
        try
        {
            FileViewResult result = await services.Files.ReadForViewAsync(thread, path, stopped).ConfigureAwait(false);
            // Once it is read: a card may have come meanwhile, and only now is it known which file was opened.
            bool startsFormatted = reason == FileViewReason.ToRead && result is FileViewText { IsMarkdown: true, InstructsAgents: false } text && !await IsOnWaitingCardAsync(path, text.OpenedName).ConfigureAwait(false);
            return FileViewSentences.DialogFor(path, result, startsFormatted, _links.CanOpen ? OnLink : null);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !stopped.IsCancellationRequested)
        {
            return FileViewSentences.Refused(path, FileViewRefusal.NotText);
        }
    }
}
