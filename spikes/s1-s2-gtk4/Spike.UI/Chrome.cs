using Microsoft.Maui.Controls;

namespace Spike.UI;

/// <summary>
/// S6: which design chrome a stock control wears. The Linux head turns it into GTK CSS classes.
/// Button: raised | ghost | chip | primary.  Entry: field.  Editor: composer.
/// </summary>
public static class Chrome
{
    public static readonly BindableProperty KindProperty =
        BindableProperty.CreateAttached("Kind", typeof(string), typeof(Chrome), null);

    public static string? GetKind(BindableObject b) => (string?)b.GetValue(KindProperty);
    public static void SetKind(BindableObject b, string? value) => b.SetValue(KindProperty, value);
}

/// <summary>
/// A button whose face is MAUI content (icon, label + key cap, label + chevron). Stock MAUI <see cref="Button"/> has
/// text and an image only, and the GTK4 handler does not wire the image. The head maps this to a native Gtk.Button.
/// </summary>
public sealed class ContentButton : ContentView
{
    public event EventHandler? Clicked;

    public void RaiseClicked() => Clicked?.Invoke(this, EventArgs.Empty);
}
