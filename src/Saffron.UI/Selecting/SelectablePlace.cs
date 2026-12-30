using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Selecting;

/// <summary>What a selection needs of the desktop, whichever place it is in (feature 0048).</summary>
/// <param name="Clipboard">Null: nothing can be copied.</param>
/// <param name="Primary">Null where the desktop has none.</param>
/// <param name="Markdown">Null: a copy as Markdown isn't offered.</param>
/// <param name="Failed">Told the type's name of an exception, and nothing else of it.</param>
public sealed record SelectionServices(
    IUiDispatcher Ui, TimeProvider Time, IClipboardWriter? Clipboard, IPrimarySelection? Primary, IReplyMarkdown? Markdown, Action<string>? Failed);

/// <summary>
/// The places of a window whose text can be selected: a thread, its Changes, a stage's detail, a dialog. One at a time has a selection (AC-19), and the keys that go to no
/// place in particular are for the one that was pressed last. UI thread only.
/// </summary>
internal sealed class SelectionPlaces
{
    private ThreadSelection? _selection;

    // The copy that was asked for last in the window, and whose it is (AC-4e).
    private int _copies;
    private ThreadSelection? _copier;

    /// <summary>Where the user pressed last, while it is shown; null: the thread has such keys.</summary>
    public SelectablePlace? Pressed { get; set; }

    /// <summary>A selection begins: what is selected elsewhere in the window isn't any more.</summary>
    public void Begins(ThreadSelection selection)
    {
        ThreadSelection? before = _selection;
        _selection = selection;
        if (!ReferenceEquals(before, selection))
        {
            before?.LetGo();
        }
    }

    /// <summary>A copy is asked for: the number to ask <see cref="IsLast"/> with, once it is made.</summary>
    public int Copies(ThreadSelection selection)
    {
        _copier = selection;
        return ++_copies;
    }

    /// <summary>Nobody has asked for another copy since, and the place it is from still shows.</summary>
    public bool IsLast(int copy) => copy == _copies;

    /// <summary>The place is hidden, or shows something else: a copy that is still being made from it is dropped (AC-19), one of another place isn't.</summary>
    public void DropCopyOf(ThreadSelection selection)
    {
        if (ReferenceEquals(_copier, selection))
        {
            _copies++;
        }
    }

    /// <summary>It is gone, with its place.</summary>
    public void Leaves(ThreadSelection selection)
    {
        DropCopyOf(selection);
        if (ReferenceEquals(_selection, selection))
        {
            _selection = null;
        }
    }

    /// <summary>The place isn't shown any more.</summary>
    public void Leaves(SelectablePlace place)
    {
        DropCopyOf(place.Selection);
        if (ReferenceEquals(Pressed, place))
        {
            Pressed = null;
        }
    }
}

/// <summary>What <see cref="ThreadSelector"/> has to know of a place whose text can be selected: its selection, its menu, and what lies over it.</summary>
internal sealed class SelectablePlace(ThreadSelection selection, ThreadTextMenu menu, IKeyboardService keyboard, SelectionPlaces places)
{
    public ThreadSelection Selection { get; } = selection;

    /// <summary>It may be another place's too: it is open for one at a time.</summary>
    public ThreadTextMenu Menu { get; } = menu;

    public IKeyboardService Keyboard { get; } = keyboard;

    public SelectionPlaces Places { get; } = places;

    public required TimeProvider Time { get; init; }

    /// <summary>Writes a copy as Markdown; null: it isn't offered.</summary>
    public IReplyMarkdown? Markdown { get; init; }

    /// <summary>What the menu copies of a row when nothing is selected; null: it has nothing of a row's own, and opens on a selection alone.</summary>
    public ThreadCopies? Copies { get; init; }

    /// <summary>Something is on top of it that has the keys (AC-20): a dialog, a menu, a list.</summary>
    public required Func<bool> IsUnderAnother { get; init; }

    /// <summary>The window's dialogs, which take the keyboard and close the menu as one opens; null in a dialog.</summary>
    public DialogPresenter? Dialogs { get; init; }

    /// <summary>It is a dialog (AC-22): the keyboard stays on the button or field it is on, whatever is pressed.</summary>
    public bool IsDialog => Dialogs is null;

    /// <summary>It has the keys that go to no place in particular, until another is pressed.</summary>
    public bool IsMain { get; init; }

    /// <summary>A selection is being made in it, or its menu is open; and that it isn't any more. What it says then can't be answered (AC-22).</summary>
    public Action<bool>? Held { get; init; }

    /// <summary>In a dialog: Tab, or Shift+Tab, from a text of it that was pressed (DQ-539). False when nothing came of it.</summary>
    public Func<SelectableLabel, bool, bool>? TabFrom { get; init; }

    /// <summary>Gives the keyboard back as the menu closes, where that is known better than where it was; false when it didn't.</summary>
    public Func<bool>? GivesKeysBack { get; init; }
}
