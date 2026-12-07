using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Changes;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

public sealed partial class EventsView : ContentView
{
    public EventsView()
    {
        InitializeComponent();

        // The list is one stop, as the Changes panel's diff is: the arrows and the page keys scroll it.
        KeyboardStop.SetKeys(ListStop, chord => Leaves(chord) || (ChangesKeys.ForDiff(chord) is { } move && List.HandleKey(move)));
    }

    /// <summary>
    /// Raised when Escape was pressed in the list: focus belongs in the composer; the docked panel stays open, the one
    /// over the thread closes (DQ-91).
    /// </summary>
    public event Action? LeaveRequested;

    /// <summary>True while keyboard focus is in the list.</summary>
    public bool HasKeyboardFocus => ReferenceEquals(KeyboardStop.Focused, ListStop) || Filter.IsFocused;

    private bool Leaves(KeyChord chord)
    {
        if (!ChangesKeys.IsLeave(chord))
        {
            return false;
        }

        LeaveRequested?.Invoke();
        return true;
    }
}
