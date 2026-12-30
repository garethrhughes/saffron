using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>What a field that has the keyboard would copy (DQ-492).</summary>
public enum FieldWithKeys
{
    /// <summary>No field has it.</summary>
    None,

    NothingSelected,

    Selected,

    /// <summary>It doesn't show what is typed, and copies nothing: neither that nor anything else while the user is in it.</summary>
    Password,
}

/// <summary>Where the keyboard is, for a view about to take away what may have it.</summary>
public static class KeyboardFocus
{
    /// <summary>
    /// Whether the keyboard is on a view or in it, as the platform knows it. Set once by a head whose buttons don't say so themselves (GTK4's
    /// don't set <see cref="VisualElement.IsFocused"/>); without it MAUI is asked.
    /// </summary>
    public static Func<VisualElement, bool>? IsInPlatform { get; set; }

    /// <summary>
    /// What has the keyboard, whatever it is: equal to what this gave before only while it is still there; null when nothing has it. Set once by a head; without it only a stop, a
    /// <see cref="ContentButton"/> and what a page asks about itself are known.
    /// </summary>
    public static Func<object?>? HolderInPlatform { get; set; }

    /// <summary>Whether what has the keyboard is a text the user can select in by itself: a field, or a label. Set once by a head; without it none is.</summary>
    public static Func<bool>? IsInTextInPlatform { get; set; }

    /// <summary>The field that has the keyboard, as far as a copy goes. Set once by a head; without it a dialog's field keeps Ctrl+C for itself.</summary>
    public static Func<FieldWithKeys>? FieldInPlatform { get; set; }

    /// <summary>Takes the keyboard from what has it and gives it to nothing, so that a key goes to the window. Set once by a head.</summary>
    public static Action? LeaveInPlatform { get; set; }

    /// <summary>
    /// Gives a field the keyboard and selects nothing in it; false when it doesn't take it. A platform selects all of a field it gives the keyboard to, which lets go of what is
    /// selected elsewhere in the window (feature 0048). Set once by a head.
    /// </summary>
    public static Func<VisualElement, bool>? GiveToFieldInPlatform { get; set; }

    /// <summary>
    /// Keeps the keyboard out of a view and all that is in it, or lets it in again; what has it there loses it. A dialog asks it for all that is behind it: a platform moves the
    /// keyboard by itself, to whatever is in an arrow's direction. Set once by a head.
    /// </summary>
    public static Action<VisualElement, bool>? KeepOutInPlatform { get; set; }

    /// <summary>Whether the user sees where the keyboard is: the ring. A platform draws none after a press. Set once by a head; without it none is.</summary>
    public static Func<bool>? IsShownInPlatform { get; set; }

    /// <summary>Draws the ring on what has the keyboard, wherever Saffron moves it, and keeps it drawn until it is told not to. Set once by a head.</summary>
    public static Action<bool>? KeepShownInPlatform { get; set; }

    /// <summary>
    /// Gives the keyboard to the first stop after a view, or before it, as Tab does from what has the keyboard, and shows where it is; false when there is none, or the view isn't
    /// there. The view itself is passed over. Set once by a head; without it Tab begins where the platform has it begin.
    /// </summary>
    public static Func<VisualElement, bool, bool>? MoveFromInPlatform { get; set; }

    /// <summary>What a view that is used for one thing after another shows now, when its <c>BindingContext</c> doesn't say it all: a stop or a text, its link.</summary>
    public static readonly BindableProperty ShowsProperty = BindableProperty.CreateAttached("Shows", typeof(object), typeof(KeyboardFocus), null);

    public static object? GetShows(BindableObject view) => view.GetValue(ShowsProperty);

    public static void SetShows(BindableObject view, object? value) => view.SetValue(ShowsProperty, value);

    /// <summary>What a field wants done once the keyboard has left it. GTK4's backend raises no <see cref="VisualElement.Unfocused"/>: its head calls <see cref="HasLeft"/>.</summary>
    public static readonly BindableProperty LeftProperty = BindableProperty.CreateAttached("Left", typeof(Action), typeof(KeyboardFocus), null, propertyChanged: (field, before, now) =>
    {
        VisualElement view = (VisualElement)field;
        if (before is null && now is not null)
        {
            view.Unfocused += OnUnfocused;
        }
        else if (now is null)
        {
            view.Unfocused -= OnUnfocused;
        }
    });

    public static Action? GetLeft(BindableObject field) => (Action?)field.GetValue(LeftProperty);

    public static void SetLeft(BindableObject field, Action? value) => field.SetValue(LeftProperty, value);

    /// <summary>The platform says the keyboard has left <paramref name="field"/>.</summary>
    public static void HasLeft(BindableObject field) => GetLeft(field)?.Invoke();

    private static void OnUnfocused(object? sender, FocusEventArgs left) => HasLeft((BindableObject)sender!);

    /// <summary>The keyboard went from one place in the window to another, or to nothing. Told by a head, in the midst of the move: what it does about it waits for a turn of its own.</summary>
    public static event Action? Moved;

    /// <summary>The platform says the keyboard has moved.</summary>
    public static void HasMoved() => Moved?.Invoke();

    public static bool IsIn(VisualElement view) =>
        IsInPlatform?.Invoke(view) ?? view.IsFocused || ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<VisualElement>().Any(part => part.IsFocused);
}
