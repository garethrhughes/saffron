using Microsoft.Maui.Controls;
using Saffron.UI.Design.Generated;

namespace Saffron.UI.Design;

/// <summary>
/// The three named themes. They are not the OS light/dark switch, so <c>AppThemeBinding</c> is not used:
/// applying a theme swaps one merged dictionary and every <c>DynamicResource</c> follows.
/// </summary>
public static class Themes
{
    public static SaffronPalette Default => SaffronPalette.Dark;

    /// <summary>The palette whose tokens.css name is <paramref name="name"/>, or null when there is none.</summary>
    public static SaffronPalette? Find(string name) =>
        SaffronPalette.All.FirstOrDefault(palette => string.Equals(palette.Name, name, StringComparison.Ordinal));

    public static ResourceDictionary DictionaryFor(SaffronPalette palette)
    {
        if (ReferenceEquals(palette, SaffronPalette.Light))
        {
            return new ThemeLight();
        }

        return ReferenceEquals(palette, SaffronPalette.FlexokiDark) ? new ThemeFlexokiDark() : new ThemeDark();
    }

    /// <summary>Replaces whichever theme dictionary <paramref name="resources"/> holds with <paramref name="palette"/>'s.</summary>
    public static void Apply(ResourceDictionary resources, SaffronPalette palette)
    {
        foreach (ResourceDictionary current in resources.MergedDictionaries.Where(IsTheme).ToArray())
        {
            resources.MergedDictionaries.Remove(current);
        }

        resources.MergedDictionaries.Add(DictionaryFor(palette));
    }

    private static bool IsTheme(ResourceDictionary dictionary) => dictionary is ThemeDark or ThemeLight or ThemeFlexokiDark;
}
