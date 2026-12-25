using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>
/// What a stock <see cref="Button"/> tells when a press of it begins, which is before its <c>Clicked</c>: by as long as a pointer is held, and by GTK's 250 ms for a
/// key. On Linux, Saffron.Platform.Linux's ButtonPressBeginsUnseen; a head without it only tells of the click.
/// </summary>
public static class PressStart
{
    /// <summary>Called with true for a pointer, before the press gives the button the keyboard, and false for a key or an assistive technology.</summary>
    public static readonly BindableProperty BeganProperty = BindableProperty.CreateAttached("Began", typeof(Action<bool>), typeof(PressStart), null);

    public static Action<bool>? GetBegan(BindableObject button) => (Action<bool>?)button.GetValue(BeganProperty);

    public static void SetBegan(BindableObject button, Action<bool>? value) => button.SetValue(BeganProperty, value);
}
