using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>What a part of the top bar does for the window when the app draws its own frame.</summary>
public enum WindowRegionKind
{
    None,

    /// <summary>Dragging here moves the window; a double-click maximises or restores it.</summary>
    Drag,

    /// <summary>A control inside a drag region that keeps its own clicks.</summary>
    Interactive,
}

/// <summary>
/// Marks elements for the platform's window-frame code. UI code only declares intent; the head hands the
/// marked elements to the platform (docs/design/DELTA-2026-11-30-top-bar.md, section 5: the whole bar moves
/// the window, except the buttons, the command field and the pill).
/// </summary>
public static class WindowRegion
{
    public static readonly BindableProperty KindProperty =
        BindableProperty.CreateAttached("Kind", typeof(WindowRegionKind), typeof(WindowRegion), WindowRegionKind.None);

    public static WindowRegionKind GetKind(BindableObject element) => (WindowRegionKind)element.GetValue(KindProperty);

    public static void SetKind(BindableObject element, WindowRegionKind value) => element.SetValue(KindProperty, value);
}
