using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>
/// The menu of the thread's text (feature 0048, part 2; AC-4e to AC-4g, AC-6b to AC-6e, AC-8b and AC-17): what opens it, what is in it, and where the keyboard goes when it
/// closes. While it is open the list counts as covered. It opens on what is selected, and on a message, a reply's block or a call; a card has nothing of its own in it.
/// </summary>
internal sealed partial class ThreadSelector
{
    private static readonly RowSelection AllOfIt = new(TextPlace.Start, TextPlace.End);

    // Where the keyboard was as the menu opened, as a dialog keeps it.
    private Func<bool>? _giveKeysBack;
    private KeyboardPlace? _keysWere;

    /// <summary>The second button went down. True: nothing else has the press.</summary>
    private bool PressSecond(PointerSpot spot)
    {
        if (_thread is not { } thread || Selection is not { } selection)
        {
            return false;
        }

        // Beside its menu: that press only closes it (AC-6b).
        if (thread.TextMenu.IsOpen)
        {
            thread.TextMenu.Close();
            return true;
        }

        // The other button is down: that press goes on, and this one is nobody's (AC-6c).
        if (_pressed is not null)
        {
            return true;
        }

        Point at = new(spot.X, spot.Y);
        TranscriptRow? row = _screen.RowAt(at.Y) is { } on && on.Row.HasText && on.View is IDrawsSelection
            && at.Y >= on.View.Y - _list.ScrollY && at.Y <= on.View.Y + on.View.Height - _list.ScrollY ? on.Row : null;
        if (selection.Exists && (row is null || !IsSelectedAt(selection, row, at)))
        {
            LetGo();
        }

        if (row is null || (!selection.Exists && HasEntries(row) != true))
        {
            return false;
        }

        Open(thread, selection, row, at);
        return true;
    }

    // The nearest letter is a selected one, or the place right after the last.
    private bool IsSelectedAt(ThreadSelection selection, TranscriptRow row, Point at) =>
        row.Selected is { } selected && _screen.At(at, selection) is { } hit && ReferenceEquals(hit.End.Row, row) && selection.TextOf(row)?.Find(hit.End.Place.Part) is { } part
        && (selected.Passes(part.Id) || (selected.In(part.Id, part.Text.Length) is { } letters && hit.On >= letters.Start && hit.End.Place.Letter <= letters.Start + letters.Length));

    private bool OnMenuKey()
    {
        if (_thread is { TextMenu.IsOpen: true })
        {
            return true;
        }

        if (_thread is not { } thread || Selection is not { } selection || _pressed is not null || !IsForThread(thread) || HasKeysElsewhere())
        {
            return false;
        }

        if (selection.Exists)
        {
            Open(thread, selection, row: null, PlaceOfEnd(selection));
            return true;
        }

        if (RowForKeys() is not { } on)
        {
            return false;
        }

        double under = Math.Clamp(on.View.Y + on.View.Height - _list.ScrollY, 0, _list.Height);
        Open(thread, selection, on.Row, new Point(on.View.X + Metrics.Transcript.PaddingHorizontal, under));
        return true;
    }

    private bool HasKeysElsewhere() => !KeyboardFocus.IsIn(_list) && (KeyboardFocus.HolderInPlatform is { } holder ? holder() is not null : ContentButton.KeyboardFocused is not null);

    /// <summary>The row the keyboard is in; with it nowhere, the newest one with text on the screen, as a reply is no stop of its own. None when it is on a card.</summary>
    private (TranscriptRow Row, View View)? RowForKeys()
    {
        (TranscriptRow Row, View View)[] shown = [.. _list.RealisedRows.Select(one => one.View).Where(view => view.BindingContext is TranscriptRow
            && view.Y + view.Height > _list.ScrollY && view.Y < _list.ScrollY + _list.Height).Select(view => ((TranscriptRow)view.BindingContext, view))];
        (TranscriptRow Row, View View)[] on = KeyboardFocus.IsIn(_list) ? [.. shown.Where(one => KeyboardFocus.IsIn(one.View))] : shown;
        return on.Where(one => one.Row.HasText && HasEntries(one.Row) == true && one.View is IDrawsSelection).Select(one => ((TranscriptRow, View)?)one).LastOrDefault();
    }

    // Under the end that was moved last; in the middle where it isn't on the screen.
    private Point PlaceOfEnd(ThreadSelection selection)
    {
        if (selection.Moving is { } end && Settled(selection, end) is { } settled)
        {
            foreach (ShownText text in Shown(end.Row).Where(text => text.Text.Part == settled.Text.Parts[settled.Index].Id))
            {
                if (TextOnScreen.PlaceOf(text, settled.Letter) is { } place && place.Bottom >= 0 && place.Bottom <= _list.Height)
                {
                    return new Point(place.Left, place.Bottom);
                }
            }
        }

        return new Point(_list.Width / 2, _list.Height / 2);
    }

    // ---- What is in it ----

    /// <summary>
    /// Whether the menu has something of its own for a row when nothing is selected (AC-17). Each kind is named: one that isn't has nothing, so that what a new card says is never
    /// offered as a message or a command.
    /// </summary>
    internal static bool? HasEntries(TranscriptRow row) => row switch
    {
        UserMessageRow or AgentBlockRow or ToolCallRow => true,
        ApprovalCardRow or GateCardRow or RoundsCardRow or FailureCardRow => false,
        RunErrorRow or InterruptedRow or RetriedRow or AskedAgainRow or ConnectionLeftOutRow or ChangesNotRecordedRow => false,
        CommitRow or PushRow or PullRequestRow or MergeOutcomeRow => false,
        StepHeaderRow or ReturnedRow or RoundsFoldRow or ModelLineRow or WritingRow => false,
        _ => null,
    };

    /// <param name="row">What the menu is for when nothing is selected.</param>
    private void Open(ThreadViewModel thread, ThreadSelection selection, TranscriptRow? row, Point at)
    {
        PopupMenuItem all = Entry(SelectionSentences.SelectAll, SelectAll) with { KeyCap = thread.Keyboard.Describe(KeyboardStop.SelectAll), StartsGroup = true };
        IReadOnlyList<PopupMenuItem> items = selection.Exists ? [.. OfSelection(thread, selection), all]
            : row is null ? [all]
            : [.. OfRow(thread.Copies, row), all];

        // Where the keyboard is, before the menu takes it; and nothing of the list is seen from before the menu is drawn until after it has gone.
        _giveKeysBack = DialogHost.CaptureFocus?.Invoke();
        _keysWere = KeyboardPlace.Around(_list);
        _list.HasMenu = true;
        thread.TextMenu.Open(items, at);
    }

    private static PopupMenuItem Entry(string words, Action act, string? dimmed = null) => new(words, new RelayCommand(act)) { DimmedBecause = dimmed };

    private IEnumerable<PopupMenuItem> OfSelection(ThreadViewModel thread, ThreadSelection selection)
    {
        (int, int) version = selection.Version;
        yield return Entry(SelectionSentences.Copy, () => Copy(markdown: null)) with { KeyCap = thread.Keyboard.Describe(KeyboardStop.Copy) };
        if (thread.Copies.Markdown is { } markdown)
        {
            yield return Entry(SelectionSentences.CopyAsMarkdown, () => Copy(markdown));
        }

        // What the menu was opened on, and not what may be selected by now (AC-4f).
        void Copy(Contracts.Threads.IReplyMarkdown? markdown) =>
            _ = selection.Exists && selection.Version == version ? selection.CopyAsync(IsMoreThanShown(selection), markdown) : thread.Copies.SayChangedAsync();
    }

    private IEnumerable<PopupMenuItem> OfRow(ThreadCopies copies, TranscriptRow row)
    {
        long item = row.Seq;
        switch (row)
        {
            case ToolCallRow { Kind: Contracts.Threads.ToolKind.Command } call:
                string command = call.Run?.Text ?? string.Empty;
                bool began = call.Run is not { State: Contracts.Threads.CommandState.NotStarted };
                yield return Entry(SelectionSentences.CopyCommand, () => _ = copies.CommandAsync(item, command),
                    !began ? SelectionSentences.CommandDidNotRun : call.Run is { CanBeCopied: true } ? null : SelectionSentences.CommandIsNotWhole);
                yield return Entry(SelectionSentences.CopyOutput, () => _ = copies.OutputAsync(item, AreLinesShown), call.CanOpen && (began || call.HasReason) ? null : SelectionSentences.CommandDidNotRun);
                break;
            case ToolCallRow:
                yield return Entry(SelectionSentences.CopyCall, () => _ = copies.ItemAsync(item, asMarkdown: false, AreShown));
                break;
            case AgentBlockRow:
                yield return Entry(SelectionSentences.CopyReply, () => _ = copies.ItemAsync(item, asMarkdown: false, AreShown));
                if (copies.Markdown is not null)
                {
                    yield return Entry(SelectionSentences.CopyReplyAsMarkdown, () => _ = copies.ItemAsync(item, asMarkdown: true, AreShown));
                }

                break;
            case UserMessageRow:
                yield return Entry(SelectionSentences.CopyMessage, () => _ = copies.ItemAsync(item, asMarkdown: false, AreShown));
                break;
        }
    }

    private bool AreShown(IReadOnlyList<TranscriptRow> rows) => Selection is { } selection
        && !IsMoreThanShown((selection.IndexOf(rows[0]), selection.IndexOf(rows[^1])), row => rows.Contains(row) ? AllOfIt : null);

    private bool AreLinesShown(ToolCallRow call) => Selection is { } selection && selection.IndexOf(call) is >= 0 and int index
        && !IsMoreThanShown((index, index), row => AllOfIt with { From = new TextPlace(((ToolCallRow)row).FirstLinePart, 0) });

    // ---- As it closes ----

    private void OnDialog(object? sender, PropertyChangedEventArgs args)
    {
        // It takes the keyboard itself, and gives it back to what had it.
        if (_thread is { Dialogs.Current: not null } thread)
        {
            thread.TextMenu.Close(givesKeysBack: false);
        }
    }

    // Before the menu goes: GTK gives the keyboard of what is hidden to the next that takes it, which may be a card's button (AC-6c).
    private void OnMenuCloses(bool givesKeysBack)
    {
        _list.HasMenu = false;
        _wasInMenu = true;
        (Func<bool>? restore, KeyboardPlace? place) = (_giveKeysBack, _keysWere);
        (_giveKeysBack, _keysWere) = (null, null);

        // The user has gone elsewhere with it, as to another thread in the side panel.
        if (_thread?.TextMenu.HasKeys?.Invoke() == false)
        {
            return;
        }

        if (givesKeysBack && ((restore is not null && place is not { IsStill: false } && restore()) || place?.Again()?.Focus() == true))
        {
            return;
        }

        KeyboardFocus.LeaveInPlatform?.Invoke();
    }
}
