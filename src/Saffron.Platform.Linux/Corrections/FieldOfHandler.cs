using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// The MAUI view of a handler, for what is attached to the handler's own native widget. A controller's closure lives as long as the widget, and a handler
/// holds its widget: were the handler held here, neither would ever be let go. Not a gap itself: it goes when the last correction that uses it does.
/// </summary>
internal static class FieldOfHandler
{
    /// <returns>Gives the view; null once the handler is gone.</returns>
    public static Func<BindableObject?> Of(IElementHandler handler)
    {
        WeakReference<IElementHandler> held = new(handler);
        return () => held.TryGetTarget(out IElementHandler? there) ? there.VirtualView as BindableObject : null;
    }
}
