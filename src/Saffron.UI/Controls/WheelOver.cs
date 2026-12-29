using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>
/// The list that a wheel over this view moves, though the view isn't in it but drawn over it: the header that stays at the top of the diff (feature 0050, AC-13). On Linux,
/// Saffron.Platform.Linux's WhatLiesOverAListStopsTheWheel.
/// </summary>
public static class WheelOver
{
    public static readonly BindableProperty ListProperty = BindableProperty.CreateAttached("List", typeof(ScrollView), typeof(WheelOver), null);

    public static ScrollView? GetList(BindableObject view) => (ScrollView?)view.GetValue(ListProperty);

    public static void SetList(BindableObject view, ScrollView? value) => view.SetValue(ListProperty, value);
}
