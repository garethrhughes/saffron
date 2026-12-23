using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// MAUI's <c>Label</c> has no text selection on any platform; GTK's label does. The head registers this
/// handler for the UI's selectable label type, and it turns native selection on. Not a backend bug: it stays
/// until MAUI has a selectable label. GTK selects a selectable label's whole text when Tab reaches it, and the time and memory that takes
/// grow with the square of its lines (2026-12-23, GTK 4.22: 2,000 lines 0.6 s and 0.1 GB; 8,000 lines 3.6 s and 1.9 GB, at each stop and
/// frame), so a label in the style class <c>no-selection</c> is not selectable, and no stop.
/// </summary>
public sealed class SelectableLabelHandler : LabelHandler
{
    /// <summary>Saffron.UI's <c>ControlClasses.NoSelection</c>; this project does not see Saffron.UI.</summary>
    public const string NoSelectionClass = "no-selection";

    public static void Register() => Mapper.AppendToMapping(nameof(Label.Text), (handler, label) =>
    {
        if (handler is SelectableLabelHandler)
        {
            handler.PlatformView?.SetSelectable(label is not Label { StyleClass: { } classes } || !classes.Contains(NoSelectionClass));
        }
    });

    protected override void ConnectHandler(Gtk.Label platformView)
    {
        base.ConnectHandler(platformView);
        platformView.SetSelectable(true);
    }
}
