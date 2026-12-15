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

    /// <summary>The stop's handler: offered each key pressed while the stop has focus; true when it used the key.</summary>
    public static readonly BindableProperty KeysProperty =
        BindableProperty.CreateAttached("Keys", typeof(Func<KeyChord, bool>), typeof(KeyboardStop), null);

    /// <summary>True for a stop whose focus ring is drawn outside its edge, as a button's is (the scope group, DQ-7); the lists' is inside.</summary>
    public static readonly BindableProperty RingOutsideProperty =
        BindableProperty.CreateAttached("RingOutside", typeof(bool), typeof(KeyboardStop), false);

    /// <summary>Every key a stop may be offered, without modifiers: what a head listens for.</summary>
    public static IReadOnlyList<string> KeyNamesOffered { get; } = [Up, Down, Left, Right, Home, End, PageUp, PageDown, Space, KeyNames.Enter, KeyNames.Escape];

    /// <summary>The stop that has keyboard focus, or null.</summary>
    public static View? Focused { get; private set; }

    /// <summary>How this platform moves keyboard focus onto a stop. Set once by the head; without it MAUI's own focus is asked.</summary>
    public static Func<View, bool>? FocusRequested { get; set; }

    public static Func<KeyChord, bool>? GetKeys(BindableObject view) => (Func<KeyChord, bool>?)view.GetValue(KeysProperty);

    public static void SetKeys(BindableObject view, Func<KeyChord, bool>? value) => view.SetValue(KeysProperty, value);

    public static bool GetRingOutside(BindableObject view) => (bool)view.GetValue(RingOutsideProperty);

    public static void SetRingOutside(BindableObject view, bool value) => view.SetValue(RingOutsideProperty, value);

    /// <summary>Raised when <see cref="Focused"/> changes: a stop that draws where its highlight is (the Stages list) follows it.</summary>
    public static event Action? FocusedChanged;

    /// <summary>
    /// The stop in focus when its focus is shown (GTK's focus-visible: reached with the keyboard, not a click); null otherwise
    /// (feature 0027, round 3).
    /// </summary>
    public static View? FocusedAndShown => ReferenceEquals(Focused, _shown) ? Focused : null;

    private static View? _shown;

    /// <summary>
    /// Called by the platform when <paramref name="stop"/>'s focus starts or stops being shown. Raises
    /// <see cref="FocusedChanged"/> when <see cref="FocusedAndShown"/> changes.
    /// </summary>
    public static void SetFocusVisible(View stop, bool visible)
    {
        ArgumentNullException.ThrowIfNull(stop);
        View? before = FocusedAndShown;
        if (visible)
        {
            _shown = stop;
        }
        else if (ReferenceEquals(_shown, stop))
        {
            _shown = null;
        }

        if (!ReferenceEquals(before, FocusedAndShown))
        {
            FocusedChanged?.Invoke();
        }
    }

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
        _shown = null;
        if (had)
        {
            FocusedChanged?.Invoke();
        }

        FocusRequested = null;
    }
}
