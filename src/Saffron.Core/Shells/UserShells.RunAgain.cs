using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Shells;

/// <summary>"Run again in my shell" (feature 0045, AC-15 to AC-16): the command from Saffron's own record, on a prompt that passed every test, and never a Return.</summary>
internal sealed partial class UserShells
{
    /// <summary>How long a new shell has to come to its prompt. Then the command is refused, and nothing is written later.</summary>
    internal static readonly TimeSpan LongestWaitForPrompt = TimeSpan.FromSeconds(10);

    public async Task<RunAgainResult> RunAgainAsync(RunAgainRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await ThreadsOf.ReadRanCommandAsync(request.Thread, request.CallSeq, cancellationToken).ConfigureAwait(false) is not { } ran)
        {
            return new RunAgainRefused(RunAgainRefusal.DidNotRun);
        }

        if (ran.Command is null)
        {
            return new RunAgainRefused(RunAgainRefusal.TooLong);
        }

        string cleaned = ShellText.CleanCommand(ran.Command);
        if (cleaned.Length is 0 or > ShellLimits.MostPasteCharacters)
        {
            return new RunAgainRefused(cleaned.Length == 0 ? RunAgainRefusal.NothingLeft : RunAgainRefusal.TooLong);
        }

        // Before anything is opened: a shell that could only refuse isn't started for this.
        if (parts.Host.ReadAccount() is { Shell.Length: > 0 } account && Path.GetFileName(account.Shell) is not ("bash" or "fish"))
        {
            return new RunAgainRefused(RunAgainRefusal.ShellNotKnown, cleaned);
        }

        ShellPlace place = await Task.Run(() => ThreadsOf.FindPlace(request.Thread, ran.Below), cancellationToken).ConfigureAwait(false);
        if (place.Refusal is not null)
        {
            return new RunAgainRefused(RunAgainRefusal.CommandFolderGone, cleaned);
        }

        RunAgainText text = new(ran.Command, cleaned, place.Id);
        if (TakeAnswer(request, cleaned) is ShellId agreed)
        {
            // Yes was said to this text in this shell: it goes there or nowhere.
            (ShellPlaceOutcome outcome, RunAgainResult? done) = Find(agreed) is { } held
                ? await PlaceAsync(held, text, hasAgreed: true, wait: null, cancellationToken).ConfigureAwait(false)
                : (ShellPlaceOutcome.NotAtPrompt, null);
            return done ?? new RunAgainRefused(RefusalOf(outcome), cleaned);
        }

        if (request.Shown is ShellId shown && Find(shown) is { } open && open.Of.Thread == request.Thread
            && (await PlaceAsync(open, text, hasAgreed: false, wait: null, cancellationToken).ConfigureAwait(false)).Done is { } there)
        {
            return there;
        }

        ShellOpenResult opening = await Task.Run(() => Open(new ShellOpenRequest(request.Thread, request.Size, request.Folder), ran.Below, offersHome: false), cancellationToken).ConfigureAwait(false);
        switch (opening)
        {
            case ShellFolderAsks asks:
                return new RunAgainAsksFolder(asks.Question);
            case ShellOpened opened:
                (ShellPlaceOutcome outcome, RunAgainResult? done) = Find(opened.Shell) is { } begun
                    ? await PlaceAsync(begun, text, hasAgreed: false, LongestWaitForPrompt, cancellationToken).ConfigureAwait(false)
                    : (ShellPlaceOutcome.NotAtPrompt, null);
                return done ?? new RunAgainRefused(RefusalOf(outcome), cleaned, Opened: opened.Shell);
            default:
                return ((ShellRefused)opening).Reason is ShellRefusal.FolderGone or ShellRefusal.FolderChanged
                    ? new RunAgainRefused(RunAgainRefusal.CommandFolderGone, cleaned)
                    : new RunAgainRefused(RunAgainRefusal.NoShell, cleaned, ((ShellRefused)opening).Reason);
        }
    }

    /// <summary>Tests the shell, asks about the text when there is a reason to, and else puts it on the prompt with the tests made again beside the write. Null: a test failed.</summary>
    private async Task<(ShellPlaceOutcome Outcome, RunAgainResult? Done)> PlaceAsync(Shell shell, RunAgainText text, bool hasAgreed, TimeSpan? wait, CancellationToken cancellationToken)
    {
        if (!hasAgreed)
        {
            ShellPlaced tested = await shell.Terminal.PlaceAsync(new ShellPlacing(Text: null, text.Folder, wait), cancellationToken).ConfigureAwait(false);
            if (tested.Outcome != ShellPlaceOutcome.Passed)
            {
                return (tested.Outcome, null);
            }

            RunAgainReasons reasons = ShellText.ReasonsToAsk(text.Command, text.Cleaned, shell.Process.Kind, tested.RoomInRow);
            if (reasons != RunAgainReasons.None)
            {
                string id = Guid.NewGuid().ToString("N");
                lock (_gate)
                {
                    shell.Of.Text = new TextQuestion(id, text.Cleaned, shell.Id);
                }

                List<TextMark> codes = [];
                return (tested.Outcome, new RunAgainAsksText(id, ShellText.Draw(text.Cleaned, codes), reasons, shell.Id) { Codes = codes });
            }
        }

        ShellPlaced placed = await shell.Terminal.PlaceAsync(new ShellPlacing(text.Cleaned, text.Folder, WaitsUpTo: null), cancellationToken).ConfigureAwait(false);
        return (placed.Outcome, placed.Outcome == ShellPlaceOutcome.Passed ? new RunAgainPlaced(shell.Id) : null);
    }

    /// <summary>The shell the user agreed to have this very text put in; null when they haven't. Good once.</summary>
    private ShellId? TakeAnswer(RunAgainRequest request, string cleaned)
    {
        lock (_gate)
        {
            if (request.Text is null || Of(request.Thread) is not { Text: { } asked } shells || asked.Id != request.Text)
            {
                return null;
            }

            shells.Text = null;
            return asked.Cleaned == cleaned ? asked.Shell : null;
        }
    }

    private static RunAgainRefusal RefusalOf(ShellPlaceOutcome outcome) => outcome switch
    {
        ShellPlaceOutcome.ShellNotKnown => RunAgainRefusal.ShellNotKnown,
        ShellPlaceOutcome.NoBracketedPaste => RunAgainRefusal.NoBracketedPaste,
        _ => RunAgainRefusal.NotAtPrompt,
    };

    /// <param name="Command">As the agent gave it.</param>
    /// <param name="Folder">The one it ran in.</param>
    private sealed record RunAgainText(string Command, string Cleaned, FolderId Folder)
    {
        public override string ToString() => nameof(RunAgainText);
    }

    private sealed record TextQuestion(string Id, string Cleaned, ShellId Shell)
    {
        public override string ToString() => nameof(TextQuestion);
    }
}
