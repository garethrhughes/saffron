using System.Globalization;
using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Tokens.Generator.Tests;

/// <summary>
/// Reads the generated files back and compares them with tokens.css as read by <see cref="DesignTokensCss"/>,
/// which shares no code with the generator.
/// </summary>
public sealed partial class GeneratedOutputTests
{
    private static readonly IReadOnlyDictionary<string, string> Files = TokenGenerator.Generate(File.ReadAllText(DesignTokensCss.FilePath));

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Css = DesignTokensCss.Read();

    // Plan section 5: each color-mix(in srgb, X n%, transparent) in the frames.
    private static readonly (string Role, string Base, int Percent)[] PlanDerivedRoles =
    [
        ("DiffAddBg", "ok", 16),
        ("DiffDelBg", "danger", 16),
        ("SelectionBg", "accent", 28),
        ("WarnWash", "warn", 14),
        ("WarnMark", "warn", 22),
        ("DangerHover", "danger", 12),
        ("DangerPress", "danger", 20),
        ("WindowEdge", "title-ink", 10),
        ("WarnTag", "warn", 16),
        ("TermBgClear", "term-bg", 0),
        ("SurfaceAltClear", "surface-alt", 0),
        ("ReplyLine", "text-secondary", 40),
    ];

    // Item 1 of the delta: "hover-wash over the fill" for a raised button, as one opaque colour.
    private static readonly (string Role, string Expected)[] DarkOverRoles =
    [
        ("RaisedHover", "#4a505dff"),
        ("RaisedPress", "#545966ff"),

        // Feature 0047: color-mix(in srgb, warn 55%, border-color), the border of a box that warns.
        ("WarnBorder", "#9a8868ff"),

        // DQ-401: a terminal's bright colours, each role at 80% over the title ink; worked out by hand.
        ("TermDangerBright", "#dd9099ff"),
        ("OkBright", "#a5c88fff"),
        ("WarnBright", "#e2c690ff"),
        ("AccentBright", "#79b8edff"),
        ("Tag3Bright", "#c98cdfff"),
        ("Tag1Bright", "#70bec9ff"),
    ];

    // DELTA-2026-11-30-top-bar.md sections 2 and 3, and the Linux window buttons' states in
    // DELTA-2026-12-01-design-answers.md item 1: literal on purpose, the same in every theme.
    private static readonly (string Role, string Rgba)[] FixedLiterals =
    [
        ("TopBarFieldBorder", "#ffffff29"),
        ("TopBarFieldFill", "#ffffff0f"),
        ("TopBarPillFill", "#ffffff1a"),
        ("TopBarControlFill", "#ffffff1f"),
        ("TopBarControlHover", "#ffffff33"),
        ("TopBarControlPress", "#ffffff47"),
    ];

    // The roles tokens.css writes as color-mix, var or rgba (DELTA-2026-12-01-design-answers.md), worked out by
    // hand outside this code base (premultiplied sRGB, CSS Color 5) and written down: the naive reader skips them.
    public static TheoryData<string, string, string> ExpressionRoles => new()
    {
        { "dark", "HoverWash", "#d7dce514" },
        { "dark", "PressWash", "#d7dce524" },
        { "dark", "PrimaryHover", "#5c83ccff" },
        { "dark", "PrimaryPress", "#6d8fd0ff" },
        { "dark", "RailActionHover", "#74b7efff" },
        { "dark", "RailActionPress", "#5392c6ff" },
        { "dark", "FocusRing", "#61afefff" },
        { "dark", "BarHover", "#ffffff1a" },
        { "dark", "BarPress", "#ffffff29" },
        { "dark", "BarFocus", "#61afefff" },
        { "dark", "Link", "#61afefff" },
        { "dark", "LinkHover", "#7fbaedff" },
        { "dark", "ScrollThumb", "#9da5b466" },
        { "dark", "ScrollThumbHover", "#9da5b4a6" },
        { "dark", "Scrim", "#1b1e248c" },
        { "dark", "PopShadow", "#1b1e2480" },
        { "dark", "TermDanger", "#df7d86ff" },
        { "light", "TermDanger", "#841a1dff" },
        { "flexoki-dark", "TermDanger", "#d46458ff" },
        { "light", "HoverWash", "#0f172a14" },
        { "light", "PrimaryHover", "#2258d0ff" },
        { "light", "PrimaryPress", "#1f4fb9ff" },
        { "light", "RailActionHover", "#3b66ddff" },
        { "light", "RailActionPress", "#1a43b5ff" },
        { "light", "BarFocus", "#487ceeff" },
        { "light", "LinkHover", "#1a40adff" },
        { "light", "ScrollThumb", "#47556966" },
        { "light", "Scrim", "#0f172a8c" },
        { "flexoki-dark", "PressWash", "#e6e4d924" },
        { "flexoki-dark", "PrimaryHover", "#52b1a7ff" },
        { "flexoki-dark", "PrimaryPress", "#67b8aeff" },
        { "flexoki-dark", "RailActionHover", "#54b3a9ff" },
        { "flexoki-dark", "RailActionPress", "#328a82ff" },
        { "flexoki-dark", "FocusRing", "#3aa99fff" },
        { "flexoki-dark", "LinkHover", "#65b8aeff" },
        { "flexoki-dark", "ScrollThumbHover", "#b7b5aca6" },
        { "flexoki-dark", "PopShadow", "#100f0f80" },
    };

    private const int ExpressionRoleCount = 17;

    public static TheoryData<string, string> Themes => new()
    {
        { "dark", "Theme.Dark.g.cs" },
        { "light", "Theme.Light.g.cs" },
        { "flexoki-dark", "Theme.FlexokiDark.g.cs" },
    };

    [Fact]
    public void Emits_the_palette_and_one_dictionary_per_theme()
    {
        Files.Keys.Order(StringComparer.Ordinal).ShouldBe(
        [
            "SaffronPalette.g.cs",
            "Theme.Dark.g.cs",
            "Theme.FlexokiDark.g.cs",
            "Theme.Light.g.cs",
        ]);
    }

    [Fact]
    public void The_css_this_test_reads_has_three_themes_of_thirty_nine_hex_roles()
    {
        Css.Keys.ShouldBe(DesignTokensCss.ThemeNames);
        Css.Values.ShouldAllBe(roles => roles.Count == 39);
    }

    [Theory]
    [MemberData(nameof(ExpressionRoles))]
    public void A_role_written_as_an_expression_has_its_worked_out_value(string theme, string role, string rgba)
    {
        ReadPalette(Pascal(theme))[role].ShouldBe(rgba, $"{theme} {role}");
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_css_role_is_in_the_palette_with_its_css_value(string theme, string fileName)
    {
        Dictionary<string, string> palette = ReadPalette(ClassSuffix(fileName));

        foreach ((string role, string hex) in Css[theme])
        {
            palette.ShouldContainKey(Pascal(role));
            palette[Pascal(role)].ShouldBe(hex + "ff", $"{theme} {role}");
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_css_role_is_in_the_theme_dictionary_under_its_resource_key(string theme, string fileName)
    {
        Dictionary<string, string> dictionary = ReadDictionary(fileName);

        foreach (string role in Css[theme].Keys)
        {
            dictionary.ShouldContainKey("Color." + Pascal(role));
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_dictionary_entry_is_the_same_named_role_of_its_own_theme_palette(string theme, string fileName)
    {
        string suffix = ClassSuffix(fileName);

        foreach ((string key, string value) in ReadDictionary(fileName))
        {
            value.ShouldBe($"SaffronPalette.{suffix}.{key["Color.".Length..]}", theme);
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_derived_role_is_its_base_role_at_the_plan_alpha(string theme, string fileName)
    {
        Dictionary<string, string> palette = ReadPalette(ClassSuffix(fileName));

        foreach ((string role, string baseRole, int percent) in PlanDerivedRoles)
        {
            string alpha = ((int)Math.Round(percent * 2.55, MidpointRounding.AwayFromZero)).ToString("x2", CultureInfo.InvariantCulture);

            palette[role].ShouldBe(Css[theme][baseRole] + alpha, $"{theme} {role}");
        }
    }

    [Fact]
    public void A_raised_buttons_hover_and_pressed_are_the_wash_composited_over_surface_raised()
    {
        Dictionary<string, string> palette = ReadPalette("Dark");

        foreach ((string role, string expected) in DarkOverRoles)
        {
            palette[role].ShouldBe(expected, role);
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void The_fixed_literals_are_the_same_in_every_theme(string theme, string fileName)
    {
        Dictionary<string, string> palette = ReadPalette(ClassSuffix(fileName));

        foreach ((string role, string rgba) in FixedLiterals)
        {
            palette[role].ShouldBe(rgba, $"{theme} {role}");
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void A_theme_holds_nothing_but_the_css_derived_and_top_bar_roles(string theme, string fileName)
    {
        int expected = Css[theme].Count + ExpressionRoleCount + PlanDerivedRoles.Length + DarkOverRoles.Length + FixedLiterals.Length;

        ReadDictionary(fileName).Count.ShouldBe(expected);
        ReadPalette(ClassSuffix(fileName)).Count.ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void The_dictionary_class_is_named_after_its_theme(string theme, string fileName)
    {
        Files[fileName].ShouldContain($"public sealed class Theme{ClassSuffix(fileName)} : ResourceDictionary", Case.Sensitive, theme);
    }

    [Fact]
    public void The_files_committed_under_Saffron_UI_are_what_tokens_css_generates_today()
    {
        string directory = RepositoryRoot.Combine("src", "Saffron.UI", "Design", "Generated");

        Directory.GetFiles(directory).Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .ShouldBe(Files.Keys.Order(StringComparer.Ordinal));
        foreach ((string name, string content) in Files)
        {
            File.ReadAllText(Path.Combine(directory, name)).ShouldBe(content, $"{name} is stale: build Saffron.UI to regenerate it.");
        }
    }

    private static string ClassSuffix(string fileName) => fileName.Split('.')[1];

    private static string Pascal(string cssName) =>
        string.Concat(cssName.Split('-').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    /// <summary>Resource key to the expression assigned to it, for one theme's dictionary.</summary>
    private static Dictionary<string, string> ReadDictionary(string fileName) =>
        DictionaryEntry().Matches(Files[fileName]).ToDictionary(match => match.Groups["key"].Value, match => match.Groups["value"].Value);

    /// <summary>Property name to "#rrggbbaa" for one theme's initialiser in SaffronPalette.g.cs.</summary>
    private static Dictionary<string, string> ReadPalette(string classSuffix)
    {
        Match block = Regex.Match(
            Files["SaffronPalette.g.cs"],
            $@"public static SaffronPalette {classSuffix} {{ get; }} = new\(\)\s*\{{(?<body>.*?)\}};",
            RegexOptions.Singleline);
        block.Success.ShouldBeTrue(classSuffix);

        return PaletteColour().Matches(block.Groups["body"].Value).ToDictionary(
            match => match.Groups["name"].Value,
            match => "#" + match.Groups["r"].Value + match.Groups["g"].Value + match.Groups["b"].Value + match.Groups["a"].Value);
    }

    [GeneratedRegex(@"this\[""(?<key>[^""]+)""\] = (?<value>[\w.]+);")]
    private static partial Regex DictionaryEntry();

    [GeneratedRegex(@"(?<name>\w+) = Color\.FromRgba\(0x(?<r>[0-9a-f]{2}), 0x(?<g>[0-9a-f]{2}), 0x(?<b>[0-9a-f]{2}), 0x(?<a>[0-9a-f]{2})\)")]
    private static partial Regex PaletteColour();
}
