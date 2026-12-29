using Saffron.Contracts.Changes;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Changes;

/// <summary>
/// What a key does in each of the Changes panel's three keyboard stops (feature 0005, section 10.4). Only bare keys:
/// a chord with a modifier is somebody else's.
/// </summary>
public static class ChangesKeys
{
    /// <summary>Feature 0050, AC-5: on the panel's edge, Left makes the panel wider and Right narrower, a step at a time; null for another key.</summary>
    public static double? EdgeStepOf(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        return chord switch
        {
            { Modifiers: KeyModifiers.None, Key: KeyboardStop.Left } => Metrics.DiffPanel.SplitterStep,
            { Modifiers: KeyModifiers.None, Key: KeyboardStop.Right } => -Metrics.DiffPanel.SplitterStep,
            _ => null,
        };
    }

    /// <summary>Escape, in any stop: focus goes back to the composer; the panel stays open unless it lies over the thread (DQ-91).</summary>
    public static bool IsLeave(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        return chord is { Modifiers: KeyModifiers.None, Key: KeyNames.Escape };
    }

    /// <summary>
    /// The scope group: Left is This round and Right is Whole thread, as they are drawn; Space or Enter presses the one
    /// that is not pressed. The group is one stop with two choices, so choosing follows the arrow (X2d-C3, DQ-83). A
    /// disabled group (DQ-7) takes no key.
    /// </summary>
    public static bool ForScope(ChangesViewModel changes, KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Modifiers != KeyModifiers.None || !changes.CanChooseScope)
        {
            return false;
        }

        ChangesScope? scope = chord.Key switch
        {
            KeyboardStop.Left => ChangesScope.ThisRound,
            KeyboardStop.Right => ChangesScope.WholeThread,
            KeyboardStop.Space or KeyNames.Enter => changes.IsThisRound ? ChangesScope.WholeThread : ChangesScope.ThisRound,
            _ => null,
        };
        if (scope is not { } chosen)
        {
            return false;
        }

        changes.SelectScope(chosen);
        return true;
    }

    /// <summary>The file list: Up and Down move the selection, Page Up and Page Down by a page, Home and End jump; the diff follows after a rest.</summary>
    /// <param name="rowsSeen">How many rows the list shows at once.</param>
    public static bool ForFiles(ChangesViewModel changes, KeyChord chord, int rowsSeen = ChangesViewModel.MostFileRowsShown)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (IsFold(chord))
        {
            return changes.ActOnMarked();
        }

        if (chord.Modifiers != KeyModifiers.None)
        {
            return false;
        }

        FileMove? move = chord.Key switch
        {
            KeyboardStop.Up => FileMove.Up,
            KeyboardStop.Down => FileMove.Down,
            KeyboardStop.PageUp => FileMove.PageUp,
            KeyboardStop.PageDown => FileMove.PageDown,
            KeyboardStop.Home => FileMove.Home,
            KeyboardStop.End => FileMove.End,
            _ => null,
        };
        return move is { } to && changes.MoveSelection(to, rowsSeen);
    }

    /// <summary>Feature 0050, AC-13: Space or Enter, in the file list and in the diff, folds the marked file or opens it; on one that couldn't be read it is Try again.</summary>
    public static bool IsFold(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        return chord is { Modifiers: KeyModifiers.None, Key: KeyboardStop.Space or KeyNames.Enter };
    }

    /// <summary>The diff: how the list moves for a key, or null for a key that is not the diff's.</summary>
    public static ListKey? ForDiff(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Modifiers != KeyModifiers.None)
        {
            return null;
        }

        return chord.Key switch
        {
            KeyboardStop.Up => ListKey.LineUp,
            KeyboardStop.Down => ListKey.LineDown,
            KeyboardStop.PageUp => ListKey.PageUp,
            KeyboardStop.PageDown => ListKey.PageDown,
            KeyboardStop.Home => ListKey.Home,
            KeyboardStop.End => ListKey.End,
            _ => null,
        };
    }

    /// <summary>DQ-70: the diff moves sideways a step for Left (-1) and Right (+1); null for every other key.</summary>
    public static int? SidewaysFor(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Modifiers != KeyModifiers.None)
        {
            return null;
        }

        return chord.Key switch
        {
            KeyboardStop.Left => -1,
            KeyboardStop.Right => 1,
            _ => null,
        };
    }
}
