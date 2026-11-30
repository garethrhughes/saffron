using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// MAUI's <c>Label</c> has no text selection on any platform; GTK's label does. The head registers this
/// handler for the UI's selectable label type, and it turns native selection on. Not a backend bug: it stays
/// until MAUI has a selectable label.
/// </summary>
public sealed class SelectableLabelHandler : LabelHandler
{
    protected override void ConnectHandler(Gtk.Label platformView)
    {
        base.ConnectHandler(platformView);
        platformView.SetSelectable(true);
    }
}
