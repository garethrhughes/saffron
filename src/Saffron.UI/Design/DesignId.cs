using Microsoft.Maui.Controls;

namespace Saffron.UI.Design;

/// <summary>
/// The id an element carries so the fidelity check can compare its box with the same element in
/// docs/design/reference/&lt;Frame&gt;.geometry.json. Ids are "tag:label" as that file writes them.
/// </summary>
public static class DesignId
{
    public static readonly BindableProperty IdProperty =
        BindableProperty.CreateAttached("Id", typeof(string), typeof(DesignId), null);

    public static string? GetId(BindableObject element) => (string?)element.GetValue(IdProperty);

    public static void SetId(BindableObject element, string? value) => element.SetValue(IdProperty, value);
}
