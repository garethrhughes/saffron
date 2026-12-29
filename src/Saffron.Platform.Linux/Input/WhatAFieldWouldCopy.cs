namespace Saffron.Platform.Linux.Input;

/// <summary>Whether a widget is a field, and what of it Ctrl+C would take.</summary>
public enum FieldText
{
    None,
    NothingSelected,
    Selected,
    Hidden,
}

/// <summary>
/// MAUI says neither whether a field shows what is typed as the keyboard is in it, nor whether something in it is selected: whose Ctrl+C is depends on both (feature 0047, DQ-492).
/// Nothing here reads what is typed. Stays until MAUI says both of what has the keyboard.
/// </summary>
public static class WhatAFieldWouldCopy
{
    /// <summary>What has the keyboard, for whose Ctrl+C it is. A hidden field is hidden first, whatever is selected in it.</summary>
    public static FieldText Of(Gtk.Widget? widget) =>
        IsHidden(widget) ? FieldText.Hidden
        : HasSelection(widget) ? FieldText.Selected
        : widget is Gtk.Text or Gtk.TextView ? FieldText.NothingSelected
        : FieldText.None;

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
