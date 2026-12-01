using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Tokens.Generator.Tests;

public sealed class TokensCssParserTests
{
    private const string TwoRoleDark = ".dr { --surface:#282c34; --accent:#61afef; }";

    private static readonly string RealCss = File.ReadAllText(DesignTokensCss.FilePath);

    [Fact]
    public void Reads_the_three_themes_in_file_order()
    {
        TokensCssParser.Parse(RealCss).Select(theme => theme.CssName).ShouldBe(["dark", "light", "flexoki-dark"]);
    }

    [Fact]
    public void Reads_all_fifty_five_roles_of_every_theme()
    {
        foreach (ThemeTokens theme in TokensCssParser.Parse(RealCss))
        {
            theme.Roles.Count.ShouldBe(55, theme.CssName);
        }
    }

    [Theory]
    [InlineData("dark", "surface", 0x28, 0x2c, 0x34)]
    [InlineData("dark", "term-bg", 0x21, 0x25, 0x2b)]
    [InlineData("light", "accent", 0x1d, 0x4e, 0xd8)]
    [InlineData("flexoki-dark", "warn", 0xd0, 0xa2, 0x15)]
    public void Reads_a_role_value_exactly(string theme, string role, int red, int green, int blue)
    {
        ThemeTokens tokens = TokensCssParser.Parse(RealCss).Single(candidate => candidate.CssName == theme);

        tokens.ValueOf(role).ShouldBe(new Rgba((byte)red, (byte)green, (byte)blue, 255));
    }

    [Fact]
    public void Keeps_roles_in_the_order_the_file_declares_them()
    {
        ThemeTokens dark = TokensCssParser.Parse(RealCss)[0];

        dark.Roles.Take(3).Select(role => role.CssName).ShouldBe(["surface", "surface-alt", "panel-bg"]);
    }

    [Fact]
    public void Rejects_a_theme_that_lacks_a_role_another_theme_has()
    {
        string css = TwoRoleDark + " .dr[data-theme=\"light\"] { --surface:#ffffff; }";

        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(css)).Message.ShouldContain("accent");
    }

    [Fact]
    public void Rejects_a_role_declared_twice_in_one_theme()
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(".dr { --surface:#282c34; --surface:#000000; }"));
    }

    [Theory]
    [InlineData(".dr { --surface:#fff; }")]
    [InlineData(".dr { --surface:rgb(1, 2, 3); }")]
    [InlineData(".dr { --surface:#282c34ff; }")]
    [InlineData(".dr { --surface:red; }")]
    [InlineData(".dr { --surface:rgba(256, 0, 0, 0.5); }")]
    [InlineData(".dr { --surface:rgba(0, 0, 0, 1.5); }")]
    [InlineData(".dr { --surface:var(--surface); }")]
    [InlineData(".dr { --surface:var(--nowhere); }")]
    [InlineData(".dr { --surface:var(--a, #000000); --a:#000000; }")]
    [InlineData(".dr { --a:#000000; --surface:color-mix(in oklch, var(--a) 50%, transparent); }")]
    [InlineData(".dr { --a:#000000; --surface:color-mix(in srgb, var(--a) 60%, transparent 60%); }")]
    [InlineData(".dr { --a:#000000; --surface:color-mix(in srgb, var(--a) 120%, transparent); }")]
    [InlineData(".dr { --surface:hsl(0, 0%, 0%); }")]
    public void Rejects_a_value_it_cannot_evaluate(string css)
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(css));
    }

    [Theory]
    [InlineData("rgba(255, 255, 255, 0.10)", 0xff, 0xff, 0xff, 0x1a)]
    [InlineData("var(--accent)", 0x61, 0xaf, 0xef, 0xff)]
    [InlineData("transparent", 0, 0, 0, 0)]
    [InlineData("color-mix(in srgb, var(--accent) 35%, transparent)", 0x61, 0xaf, 0xef, 0x59)]
    [InlineData("color-mix(in srgb, transparent, var(--accent) 35%)", 0x61, 0xaf, 0xef, 0x59)]
    [InlineData("color-mix(in srgb, #000000 50%, #ffffff)", 0x80, 0x80, 0x80, 0xff)]
    [InlineData("color-mix(in srgb, #000000, #ffffff)", 0x80, 0x80, 0x80, 0xff)]
    [InlineData("color-mix(in srgb, color-mix(in srgb, var(--accent) 50%, transparent) 50%, transparent)", 0x61, 0xaf, 0xef, 0x40)]
    public void Evaluates_the_colour_expressions_the_file_may_use(string value, int red, int green, int blue, int alpha)
    {
        ThemeTokens dark = TokensCssParser.Parse($".dr {{ --accent:#61afef; --x:{value}; }}").Single();

        dark.ValueOf("x").ShouldBe(new Rgba((byte)red, (byte)green, (byte)blue, (byte)alpha));
    }

    [Fact]
    public void A_later_dr_block_adds_roles_and_a_var_in_it_reads_each_theme_s_own_value()
    {
        string css = TwoRoleDark + " .dr[data-theme=\"light\"] { --surface:#ffffff; --accent:#1d4ed8; } .dr { --link:var(--accent); --thumb:#ffffff; }";

        IReadOnlyList<ThemeTokens> themes = TokensCssParser.Parse(css);

        themes[0].ValueOf("link").ShouldBe(new Rgba(0x61, 0xaf, 0xef, 0xff));
        themes[1].ValueOf("link").ShouldBe(new Rgba(0x1d, 0x4e, 0xd8, 0xff));
        themes[1].ValueOf("thumb").ShouldBe(new Rgba(0xff, 0xff, 0xff, 0xff));
        themes[1].Roles.Select(role => role.CssName).ShouldBe(["surface", "accent", "link", "thumb"]);
    }

    [Fact]
    public void A_later_themed_block_may_restate_a_role_dark_added()
    {
        string css = TwoRoleDark + " .dr[data-theme=\"light\"] { --surface:#ffffff; --accent:#1d4ed8; } .dr { --thumb:#ffffff; } .dr[data-theme=\"light\"] { --thumb:#000000; }";

        TokensCssParser.Parse(css)[1].ValueOf("thumb").ShouldBe(new Rgba(0, 0, 0, 0xff));
    }

    [Fact]
    public void Rejects_a_later_themed_block_that_adds_a_role_dark_does_not_have()
    {
        string css = TwoRoleDark + " .dr[data-theme=\"light\"] { --surface:#ffffff; --accent:#1d4ed8; } .dr[data-theme=\"light\"] { --thumb:#000000; }";

        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(css)).Message.ShouldContain("thumb");
    }

    [Fact]
    public void Rejects_a_role_declared_again_in_a_later_block_of_the_same_theme()
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(TwoRoleDark + " .dr { --accent:#000000; }")).Message.ShouldContain("accent");
    }

    [Fact]
    public void Rejects_a_file_whose_first_block_is_not_dark()
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(".dr[data-theme=\"light\"] { --surface:#ffffff; }"));
    }

    [Fact]
    public void Rejects_a_block_with_no_declarations()
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(".dr { }"));
    }

    [Fact]
    public void Rejects_a_file_with_no_theme_block()
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse("/* nothing here */"));
    }

    [Fact]
    public void Rejects_a_selector_it_does_not_know()
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(TwoRoleDark + " .other { --surface:#000000; --accent:#000000; }"));
    }

    [Fact]
    public void Ignores_comments_including_one_that_mentions_a_selector()
    {
        string css = "/* set .dr { --ghost:#000000; } elsewhere */ " + TwoRoleDark;

        TokensCssParser.Parse(css).Single().Roles.Select(role => role.CssName).ShouldBe(["surface", "accent"]);
    }
}
