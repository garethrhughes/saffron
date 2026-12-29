using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>Where the pointer is: from the view's own corner, and from the window's top, which doesn't move as the view does.</summary>
public readonly record struct PointerSpot(double X, double Y, double WindowY, bool Shift)
{
    /// <summary>From the window's left; only a <see cref="PointerDrag"/> is told it.</summary>
    public double WindowX { get; init; }
}

/// <summary>
/// What a view does while the main button is held on it (feature 0044: a terminal's lines, and the splitter). MAUI's gestures say neither where a held pointer
/// goes beyond the view nor whether Shift is held, so each head tells this (on Linux: Saffron.Platform.Linux, Input/PointerDragsAreNotTold.cs). Set before the
/// page is shown.
/// </summary>
public sealed class PointerDrag
{
    public static readonly BindableProperty DragProperty =
        BindableProperty.CreateAttached("Drag", typeof(PointerDrag), typeof(PointerDrag), null);

    /// <summary>The button went down.</summary>
    public required Action<PointerSpot> Began { get; init; }

    /// <summary>The pointer moved with the button held; it may be outside the view.</summary>
    public required Action<PointerSpot> Moved { get; init; }

    /// <summary>The button came up, or the platform gave the pointer to something else.</summary>
    public required Action Ended { get; init; }

    public Action? DoublePressed { get; init; }

    /// <summary>The pointer over the view is the one that resizes rows.</summary>
    public bool ResizesRows { get; init; }

    /// <summary>The pointer over the view is the one that resizes columns.</summary>
    public bool ResizesColumns { get; init; }

    public static PointerDrag? GetDrag(BindableObject view) => (PointerDrag?)view.GetValue(DragProperty);

    public static void SetDrag(BindableObject view, PointerDrag? value) => view.SetValue(DragProperty, value);
}
