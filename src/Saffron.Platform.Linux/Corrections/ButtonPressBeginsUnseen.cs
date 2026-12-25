using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// A stock <c>Button</c> tells of its click alone, which comes when a pointer is let go, and 250 ms after a key (GTK's activate). Feature 0041's dialog must know
/// when the press began. This watches the press in the capture phase, before the button's own gesture gives it the keyboard, and the activate signal, and tells the
/// UI, for a button that asks for it. It stays: MAUI's <c>Pressed</c> says neither how nor before what.
/// </summary>
public static class ButtonPressBeginsUnseen
{
    private static readonly OncePerInstance<Gtk.Button> Watched = new();

    /// <param name="beganOf">What a button wants called, with true for a pointer; null for one that asks nothing.</param>
    /// <param name="property">The name of the UI property that holds it.</param>
    public static void Register(Func<BindableObject, Action<bool>?> beganOf, string property) =>
        ButtonHandler.Mapper.AppendToMapping(property, (handler, view) =>
        {
            if (view is BindableObject button && beganOf(button) is not null && handler.PlatformView is Gtk.Button native && Watched.TryClaim(native))
            {
                Watch(native, isPointer => beganOf(button)?.Invoke(isPointer));
            }
        });

    internal static void Watch(Gtk.Button native, Action<bool> began)
    {
        ClickOrigin origin = new();

        // Watches presses only: it claims nothing, so the button's own gesture still handles the click.
        Gtk.GestureClick pointer = Gtk.GestureClick.New();
        pointer.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        pointer.OnPressed += (_, _) =>
        {
            origin.PointerPressed();
            began(true);
        };
        native.AddController(pointer);
        native.OnActivate += (_, _) =>
        {
            if (origin.Activated())
            {
                began(false);
            }
        };
        native.OnClicked += (_, _) => origin.Clicked();
        native.OnUnrealize += (_, _) => origin.Forget();
    }
}
