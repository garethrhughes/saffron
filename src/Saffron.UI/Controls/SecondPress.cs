using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>
/// A press of the second button, which opens a menu (feature 0048, AC-6c). The view is told before what is in it, which gets the press only when the view doesn't want it.
/// Each head tells it (on Linux: Saffron.Platform.Linux, Input/ASecondPressIsTheWidgets.cs). Set before the page is shown.
/// </summary>
public static class SecondPress
{
    /// <summary>Told where; true when the press is the view's, and nothing else is to have it.</summary>
    public static readonly BindableProperty PressedProperty = BindableProperty.CreateAttached("Pressed", typeof(Func<PointerSpot, bool>), typeof(SecondPress), null);

    public static Func<PointerSpot, bool>? GetPressed(BindableObject view) => (Func<PointerSpot, bool>?)view.GetValue(PressedProperty);

    public static void SetPressed(BindableObject view, Func<PointerSpot, bool>? value) => view.SetValue(PressedProperty, value);
}
