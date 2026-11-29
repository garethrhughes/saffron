using Microsoft.Maui.Controls;

namespace Spike.UI;

/// <summary>The design id an element carries; the head's debug dump writes one box per id.</summary>
public static class Design
{
    public static readonly BindableProperty IdProperty =
        BindableProperty.CreateAttached("Id", typeof(string), typeof(Design), null);

    public static string? GetId(BindableObject b) => (string?)b.GetValue(IdProperty);
    public static void SetId(BindableObject b, string? value) => b.SetValue(IdProperty, value);
}
