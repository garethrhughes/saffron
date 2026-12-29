using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>What is said before a reply's link is opened (feature 0041, AC-11 and AC-12). The words are the designer's (DQ-369 to DQ-371).</summary>
internal static class ReplyLinkSentences
{
    public const string Title = "Open this link?";

    /// <summary>Always there: an address can carry what the agent read (R-096).</summary>
    public const string WhatTheSiteGets = "The agent wrote this link. The site gets everything in this address, which can include text from this thread.";

    /// <summary>The same of a link in a file (feature 0050, AC-11b): who wrote it isn't known.</summary>
    public const string WhatTheSiteGetsOfFile = "This link is in the file. The site gets everything in this address, which can include text from your files or this thread.";

    /// <summary>Of a file's link whose title isn't all there (AC-11b): Formatted leaves nothing out without saying so.</summary>
    public const string TitleIsCut = "The title is cut. Source shows all of it.";

    public const string NotEncrypted = "This connection isn't encrypted.";
    public const string Local = "This address is on this computer or the local network.";
    public const string OtherHost = "The link's text names another site: ";
    public const string NotOpened = "Your browser couldn't be opened. You can copy the address instead.";
    public const string Open = "Open in browser";
    public const string Copy = "Copy address";
    public const string Cancel = "Cancel";

    /// <summary>The most characters shown of the link's text, its title and another host its text names: the agent's words, beside the address that counts.</summary>
    public const int LongestWords = 100;

    /// <summary>What is shown of the other site's name: one line of the dialog.</summary>
    public const int LongestName = 70;

    public const int CancelButton = 0;
    public const int CopyButton = 1;
    public const int OpenButton = 2;

    /// <param name="failed">The browser couldn't be opened just now.</param>
    /// <param name="isOfFile">The link is in a file, not in a reply.</param>
    public static DialogRequest DialogFor(TextLink link, string text, bool failed = false, bool isOfFile = false)
    {
        List<IReadOnlyList<DialogRun>> warnings = [];
        if (link.OtherHost is { } other)
        {
            // At the end of its row: a name in another script can run from right to left.
            warnings.Add([new DialogRun(OtherHost), new DialogRun(Cut(other, LongestName), DialogRunStyle.Mono)]);
        }

        if (!link.IsEncrypted)
        {
            warnings.Add([new DialogRun(NotEncrypted)]);
        }

        string? title = link.Title is null || link.Title == link.Address ? null : Cut(link.Title);
        DialogLink shown = new(
            link.Address,
            link.Site,
            link.ReadableHost,
            text == link.Address ? null : Cut(text),
            title,
            link.IsLocal ? Local : null)
        {
            WhenTitleIsCut = isOfFile && title is not null ? TitleIsCut : null,
            IsTitleCut = link.Title?.Length > LongestWords,
        };
        // The button with the focus tells a screen reader what there is to know. After a failure that is Copy address, what is left to do (DQ-371); no other key of the
        // press that failed reaches it, as the dialog is another one (DialogPresenter).
        string said = Said(shown, failed ? NotOpened : null, warnings);
        return new DialogRequest(
            Title,
            [new DialogRun(isOfFile ? WhatTheSiteGetsOfFile : WhatTheSiteGets)],
            warnings,
            [new DialogButton(Cancel, DialogButtonKind.Ghost, failed ? null : said), new DialogButton(Copy, DialogButtonKind.Raised, failed ? said : null), new DialogButton(Open, DialogButtonKind.Raised)],
            FocusedButton: failed ? CopyButton : CancelButton,
            CancelButton,
            DialogWidth.Link,
            Link: shown)
        {
            Problem = failed ? NotOpened : null,
        };
    }

    /// <summary>What a screen reader hears with the button that has the focus: where the link goes and what to beware of. The address isn't in it.</summary>
    private static string Said(DialogLink link, string? problem, IEnumerable<IReadOnlyList<DialogRun>> warnings)
    {
        string?[] said =
        [
            $"Site: {link.Host}",
            link.ReadableHost is null ? null : $"Reads as {link.ReadableHost}",
            link.Note,
            problem,
            .. warnings.Select(warning => string.Concat(warning.Select(run => run.Text))),
        ];
        return string.Join(' ', said.OfType<string>().Select(sentence => sentence.EndsWith('.') ? sentence : sentence + "."));
    }

    /// <summary>On one line's worth of words: a line break in them would make the dialog longer, and is no part of a name.</summary>
    private static string Cut(string words, int longest = LongestWords)
    {
        string line = words.ReplaceLineEndings(" ");
        if (line.Length <= longest)
        {
            return line;
        }

        int end = longest - 1;
        return string.Concat(line.AsSpan(0, char.IsHighSurrogate(line[end - 1]) ? end - 1 : end), "…");
    }
}

/// <summary>
/// Opens a link of a reply, after the user has seen where it goes (feature 0041, AC-11 to AC-13b; R-096). The link is the one that was pressed: whatever the
/// reply streams after that, its one address is shown, copied and opened. This is the only place that asks the opener.
/// </summary>
/// <param name="copy">Puts a text on the clipboard, in the thread's one way (feature 0048, AC-4e); null without a clipboard.</param>
internal sealed class ReplyLinkDialog(ThreadServices services, Action<string>? copy)
{
    /// <summary>Its links are a file's.</summary>
    public bool IsOfFile { get; init; }

    /// <summary>Without a browser to open or a clipboard to copy to, a link is its text and its address, and nothing presses.</summary>
    public bool CanOpen => services.LinkOpener is not null && copy is not null;

    /// <summary>Shows the dialog and does what is answered. Call on the UI thread; one asked for while another dialog shows is not shown.</summary>
    /// <param name="text">The link's words, as they are shown.</param>
    public async Task OpenAsync(TextLink link, string text)
    {
        if (services.LinkOpener is not { } opener || copy is null)
        {
            return;
        }

        bool failed = false;
        while (true)
        {
            Task<int> answer = failed
                ? services.Dialogs.ShowFromAnyThreadAsync(services.Ui, ReplyLinkSentences.DialogFor(link, text, failed, IsOfFile))
                : services.Dialogs.ShowAsync(ReplyLinkSentences.DialogFor(link, text, isOfFile: IsOfFile));
            switch (await answer.ConfigureAwait(false))
            {
                case ReplyLinkSentences.CopyButton:
                    services.Ui.Post(() => copy(link.Address));
                    return;
                case ReplyLinkSentences.OpenButton when !await opener.OpenAsync(link.Address, CancellationToken.None).ConfigureAwait(false):
                    failed = true;
                    break;
                default:
                    return;
            }
        }
    }
}
