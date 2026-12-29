namespace Saffron.Platform.Linux.Input;

/// <summary>
/// MAUI says neither whether a field shows what is typed as the keyboard is in it, nor whether something in it is selected: whose Ctrl+C is depends on both (feature 0047, DQ-492).
/// Nothing here reads what is typed. Stays until MAUI says both of what has the keyboard.
/// </summary>
public static class WhatAFieldWouldCopy
{
    /// <summary>It is a field that draws marks in place of what is typed: GTK copies nothing from it.</summary>
    public static bool IsHidden(Gtk.Widget? widget) => widget is Gtk.Text text && !text.GetVisibility();

    /// <summary>Something in the field is selected.</summary>
    public static bool HasSelection(Gtk.Widget? widget) => widget switch
    {
        Gtk.Text text => text.GetSelectionBounds(out int start, out int end) && start != end,
        Gtk.TextView view => view.GetBuffer().GetHasSelection(),
        _ => false,
    };
}
