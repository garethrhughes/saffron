using System.Reflection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Testing;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The compiled palette and dictionaries against tokens.css as read by <see cref="DesignTokensCss"/>, which
/// shares no code with the generator: what the app actually loads equals the CSS.
/// </summary>
public sealed class GeneratedPaletteTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Css = DesignTokensCss.Read();

    public static TheoryData<string> ThemeNames => [.. DesignTokensCss.ThemeNames];

    [Fact]
    public void There_is_one_palette_per_css_theme()
    {
        SaffronPalette.All.Select(palette => palette.Name).ShouldBe(DesignTokensCss.ThemeNames);
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Every_css_role_has_its_css_value_in_the_compiled_palette(string theme)
    {
        SaffronPalette palette = Themes.Find(theme)!;

        Css[theme].Count.ShouldBe(39);
        foreach ((string role, string hex) in Css[theme])
        {
            PropertyInfo? property = typeof(SaffronPalette).GetProperty(Pascal(role));
            property.ShouldNotBeNull($"{theme} {role}");
            Hex((Color)property.GetValue(palette)!).ShouldBe(hex + "ff", $"{theme} {role}");
        }
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Every_css_role_is_a_resource_with_its_css_value(string theme)
    {
        ResourceDictionary dictionary = Themes.DictionaryFor(Themes.Find(theme)!);

        foreach ((string role, string hex) in Css[theme])
        {
            dictionary.TryGetValue("Color." + Pascal(role), out object value).ShouldBeTrue($"{theme} {role}");
            Hex((Color)value).ShouldBe(hex + "ff", $"{theme} {role}");
        }
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void The_derived_alpha_roles_keep_their_base_colour(string theme)
    {
        SaffronPalette palette = Themes.Find(theme)!;

        Hex(palette.DiffAddBg).ShouldBe(Css[theme]["ok"] + "29");
        Hex(palette.DiffDelBg).ShouldBe(Css[theme]["danger"] + "29");
        Hex(palette.SelectionBg).ShouldBe(Css[theme]["accent"] + "47");
        Hex(palette.FocusRing).ShouldBe(Css[theme]["accent"] + "ff");
        Hex(palette.WarnWash).ShouldBe(Css[theme]["warn"] + "24");
        Hex(palette.WarnMark).ShouldBe(Css[theme]["warn"] + "38");
        Hex(palette.WarnTag).ShouldBe(Css[theme]["warn"] + "29");
        Hex(palette.TermBgClear).ShouldBe(Css[theme]["term-bg"] + "00");
        Hex(palette.MarkPetalCentre).ShouldBe("#a78bfaff");
        Hex(palette.MarkPetalSide).ShouldBe("#8b5cf6ff");
        Hex(palette.SaffronGold).ShouldBe("#fbbf24ff");
    }

    [Fact]
    public void Applying_a_theme_replaces_the_previous_theme_dictionary()
    {
        ResourceDictionary resources = [];

        Themes.Apply(resources, SaffronPalette.Dark);
        Themes.Apply(resources, SaffronPalette.Light);

        resources.MergedDictionaries.ShouldHaveSingleItem().ShouldBeOfType<ThemeLight>();
        resources.TryGetValue("Color.Surface", out object surface).ShouldBeTrue();
        Hex((Color)surface).ShouldBe("#ffffffff");
    }

    [Fact]
    public void An_unknown_theme_name_finds_nothing()
    {
        Themes.Find("solarized").ShouldBeNull();
    }

    private static string Pascal(string cssName) =>
        string.Concat(cssName.Split('-').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    private static string Hex(Color color) => color.ToRgbaHex(includeAlpha: true).ToLowerInvariant();
}
