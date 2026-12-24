using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>Where the keyboard is, for a view about to take away what may have it.</summary>
public static class KeyboardFocus
{
    /// <summary>
    /// Whether the keyboard is on a view or in it, as the platform knows it. Set once by a head whose buttons don't say so themselves (GTK4's
    /// don't set <see cref="VisualElement.IsFocused"/>); without it MAUI is asked.
    /// </summary>
    public static Func<VisualElement, bool>? IsInPlatform { get; set; }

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

    public static bool IsIn(VisualElement view) =>
        IsInPlatform?.Invoke(view) ?? view.IsFocused || ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<VisualElement>().Any(part => part.IsFocused);
}
