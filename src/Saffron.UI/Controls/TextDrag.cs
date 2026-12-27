using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>What a press on a text means.</summary>
public enum TextPress
{
    /// <summary>Nothing for the selection: what was pressed does what it does.</summary>
    Passed,

    /// <summary>It may become a selection. Until it does, what was pressed has it as well.</summary>
    MayBecome,

    /// <summary>It is a selection: nothing else gets it.</summary>
    Selects,
}

/// <summary>
/// What a list does with a pointer that selects over its rows (feature 0048). It is told of each press before what is in the list, which gets it only while it isn't a
/// selection. Each head tells it (on Linux: Saffron.Platform.Linux, Input/APressOnTextIsTheWidgets.cs). Set before the page is shown.
/// </summary>
public sealed class TextDrag
{
    public static readonly BindableProperty DragProperty = BindableProperty.CreateAttached("Drag", typeof(TextDrag), typeof(TextDrag), null);

    /// <summary>The main button went down: where, and which press in a row it is.</summary>
    public required Func<PointerSpot, int, TextPress> Pressed { get; init; }

    /// <summary>The pointer moved with the button held, wherever it is. True once it is a selection.</summary>
    public required Func<PointerSpot, bool> Moved { get; init; }

    /// <summary>The button came up.</summary>
    public required Action Released { get; init; }

    /// <summary>It is over, and nobody saw the button come up.</summary>
    public required Action Broken { get; init; }

    public static TextDrag? GetDrag(BindableObject view) => (TextDrag?)view.GetValue(DragProperty);

    public static void SetDrag(BindableObject view, TextDrag? value) => view.SetValue(DragProperty, value);
}
