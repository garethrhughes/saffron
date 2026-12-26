using Saffron.Contracts.Input;
using Saffron.UI.Controls;

namespace Saffron.UI.Terminal;

/// <summary>What a key does in each of the drawer's keyboard stops (feature 0044, AC-2, AC-6, AC-12, AC-13).</summary>
public static class TerminalKeys
{
    /// <summary>Escape: focus goes to the composer, once there is no selection to let go of.</summary>
    public static bool IsLeave(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        return chord is { Modifiers: KeyModifiers.None, Key: KeyNames.Escape };
    }

    /// <summary>The tabs: Left, Right, Home and End show another; Delete closes the shown one.</summary>
    public static bool ForTabs(TerminalViewModel terminal, KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(terminal);
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Modifiers != KeyModifiers.None)
        {
            return false;
        }

        if (chord.Key == KeyNames.Delete && terminal.Selected is { } shown)
        {
            terminal.CloseTab(shown);
            return true;
        }

        return chord.Key switch
        {
            KeyboardStop.Left => Go(ListKey.LineUp),
            KeyboardStop.Right => Go(ListKey.LineDown),
            KeyboardStop.Home => Go(ListKey.Home),
            KeyboardStop.End => Go(ListKey.End),
            _ => false,
        };

        // At the first or the last tab the key has nothing to do, and is the strip's all the same.
        bool Go(ListKey key)
        {
            terminal.SelectTab(key);
            return true;
        }
    }

    /// <summary>The key that moves the text, or with Shift the selection's end; null for another.</summary>
    public static ListKey? MoveOf(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        return chord.Modifiers is not (KeyModifiers.None or KeyModifiers.Shift) ? null : chord.Key switch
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

    /// <summary>The splitter: Up makes the drawer higher, Down lower, a step at a time; null for another key.</summary>
    public static double? StepOf(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        return chord switch
        {
            { Modifiers: KeyModifiers.None, Key: KeyboardStop.Up } => Design.Metrics.Terminal.SplitterStep,
            { Modifiers: KeyModifiers.None, Key: KeyboardStop.Down } => -Design.Metrics.Terminal.SplitterStep,
            _ => null,
        };
    }
}
