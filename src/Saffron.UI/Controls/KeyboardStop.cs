using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;

namespace Saffron.UI.Controls;

/// <summary>
/// A group or a list that is one stop in the Tab order and takes the keys pressed while it has focus: the scope
/// group, the file list and the diff of the Changes panel (feature 0005, section 10.4). MAUI has no such thing: a
/// layout and a scroll view take no focus, and their children are each a stop. A view names its key handler here;
/// each head makes the view's native widget focusable, tells this class when focus enters and leaves it, and offers
/// it the keys (on Linux: Saffron.Platform.Linux, Input/ContainersAreNotKeyboardStops.cs). Used on the UI thread only.
/// </summary>
public static class KeyboardStop
{
    /// <summary>Key names Saffron.Contracts has no constant for: the keys that move within a stop.</summary>
    public const string Up = "Up";
    public const string Down = "Down";
    public const string Left = "Left";
    public const string Right = "Right";
    public const string Home = "Home";
    public const string End = "End";
    public const string PageUp = "PageUp";
    public const string PageDown = "PageDown";
    public const string Space = "Space";

    /// <summary>Copies what a stop holds, where it has something to copy.</summary>
    public static readonly KeyChord Copy = new(KeyModifiers.Primary, "C");

    /// <summary>Copies too, as a terminal's own key does (feature 0044, AC-13).</summary>
    public static readonly KeyChord CopyAsTerminal = new(KeyModifiers.Primary | KeyModifiers.Shift, "C");

    /// <summary>What opens the menu of what the keyboard is on: the key made for it, and the one for a keyboard without.</summary>
    public static readonly KeyChord Menu = new(KeyModifiers.None, KeyNames.Menu);
    public static readonly KeyChord MenuAsKeys = new(KeyModifiers.Shift, KeyNames.F10);

    public static readonly KeyChord SelectAll = new(KeyModifiers.Primary, "A");

    /// <summary>
    /// The keys with modifiers a stop may be offered beside <see cref="KeyNamesOffered"/>: copying, and what takes lines (feature 0044, AC-12). Only a stop that
    /// uses one takes it; anywhere else it goes on to what has the focus.
    /// </summary>
    public static IReadOnlyList<KeyChord> ChordsOffered { get; } =
    [
        Copy, CopyAsTerminal, SelectAll, new(KeyModifiers.Primary, Home), new(KeyModifiers.Primary, End),
        .. new[] { Up, Down, Home, End, PageUp, PageDown }.Select(key => new KeyChord(KeyModifiers.Shift, key)),
    ];

    /// <summary>The stop's handler: offered each key pressed while the stop has focus; true when it used the key.</summary>
    public static readonly BindableProperty KeysProperty =
        BindableProperty.CreateAttached("Keys", typeof(Func<KeyChord, bool>), typeof(KeyboardStop), null);

    /// <summary>True for a stop whose focus ring is drawn outside its edge, as a button's is (the scope group, DQ-7); the lists' is inside.</summary>
    public static readonly BindableProperty RingOutsideProperty =
        BindableProperty.CreateAttached("RingOutside", typeof(bool), typeof(KeyboardStop), false);

    /// <summary>
    /// True for a border that takes the keyboard itself, before what is in it, which stays reachable: a part read and answered with the buttons in it, which
    /// comes up by a press of its own, so that a second press doesn't answer it; or a reply's table. It does nothing with a key unless it has
    /// <see cref="KeysProperty"/>, and those only while it has the focus itself. Set before the part is shown.
    /// </summary>
    public static readonly BindableProperty IsReadProperty =
        BindableProperty.CreateAttached("IsRead", typeof(bool), typeof(KeyboardStop), false);

    public static bool GetIsRead(BindableObject view) => (bool)view.GetValue(IsReadProperty);

    public static void SetIsRead(BindableObject view, bool value) => view.SetValue(IsReadProperty, value);

    /// <summary>Every key a stop may be offered, without modifiers: what a head listens for.</summary>
    public static IReadOnlyList<string> KeyNamesOffered { get; } = [Up, Down, Left, Right, Home, End, PageUp, PageDown, Space, KeyNames.Enter, KeyNames.Escape];

    /// <summary>The stop that has keyboard focus, or null.</summary>
    public static View? Focused { get; private set; }

    /// <summary>How this platform moves keyboard focus onto a stop. Set once by the head; without it MAUI's own focus is asked.</summary>
    public static Func<View, bool>? FocusRequested { get; set; }

    /// <summary>Whether a key or a pointer press of the user's is moving the keyboard at this moment. Set once by the head; without it every move is taken for the user's.</summary>
    public static Func<bool>? IsMovedByUser { get; set; }

    public static Func<KeyChord, bool>? GetKeys(BindableObject view) => (Func<KeyChord, bool>?)view.GetValue(KeysProperty);

    public static void SetKeys(BindableObject view, Func<KeyChord, bool>? value) => view.SetValue(KeysProperty, value);

    public static bool GetRingOutside(BindableObject view) => (bool)view.GetValue(RingOutsideProperty);

    public static void SetRingOutside(BindableObject view, bool value) => view.SetValue(RingOutsideProperty, value);

    /// <summary>Raised when <see cref="Focused"/> changes: a stop that draws where its highlight is (the Stages list) follows it.</summary>
    public static event Action? FocusedChanged;

    /// <summary>Called by the platform when keyboard focus enters or leaves <paramref name="stop"/> or anything inside it.</summary>
    public static void SetFocused(View stop, bool focused)
    {
        ArgumentNullException.ThrowIfNull(stop);
        View? before = Focused;
        if (focused)
        {
            Focused = GetKeys(stop) is null ? Focused : stop;
        }
        else if (ReferenceEquals(Focused, stop))
        {
            Focused = null;
        }

        if (!ReferenceEquals(before, Focused))
        {
            FocusedChanged?.Invoke();
        }
    }

    /// <summary>Offers a key to the stop in focus. Returns true when it used the key, so nothing else must act on it.</summary>
    public static bool Offer(KeyChord chord) =>
        Focused is { IsVisible: true } stop && GetKeys(stop) is { } keys && keys(chord);

    /// <summary>Moves keyboard focus onto <paramref name="stop"/>.</summary>
    public static bool Focus(View stop)
    {
        ArgumentNullException.ThrowIfNull(stop);
        return FocusRequested?.Invoke(stop) ?? stop.Focus();
    }

    /// <summary>Forgets the stop in focus and the platform's way to focus one: for a test, and for a window that closed.</summary>
    public static void Reset()
    {
        bool had = Focused is not null;
        Focused = null;
        if (had)
        {
            FocusedChanged?.Invoke();
        }

        FocusRequested = null;
        IsMovedByUser = null;
    }
}
