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
    public void Reads_all_twenty_seven_roles_of_every_theme()
    {
        foreach (ThemeTokens theme in TokensCssParser.Parse(RealCss))
        {
            theme.Roles.Count.ShouldBe(27, theme.CssName);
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
    public void Rejects_a_value_that_is_not_six_digit_hex(string css)
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(css));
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
    public void Rejects_the_same_theme_twice()
    {
        Should.Throw<TokensFormatException>(() => TokensCssParser.Parse(TwoRoleDark + " " + TwoRoleDark));
    }

    [Fact]
    public void Ignores_comments_including_one_that_mentions_a_selector()
    {
        string css = "/* set .dr { --ghost:#000000; } elsewhere */ " + TwoRoleDark;

        TokensCssParser.Parse(css).Single().Roles.Select(role => role.CssName).ShouldBe(["surface", "accent"]);
    }
}
