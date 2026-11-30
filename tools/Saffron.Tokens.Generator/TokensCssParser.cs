using System.Text.RegularExpressions;

namespace Saffron.Tokens.Generator;

/// <summary>
/// Reads the theme blocks of docs/design/tokens.css. Deliberately strict: the file is the single source of
/// colour, so anything this does not understand stops the build instead of being skipped.
/// </summary>
public static partial class TokensCssParser
{
    private const string DarkSelector = ".dr";
    private const string DarkThemeName = "dark";

    public static IReadOnlyList<ThemeTokens> Parse(string css)
    {
        string withoutComments = Comment().Replace(css, string.Empty);
        List<ThemeTokens> themes = [];
        foreach (Match block in Block().Matches(withoutComments))
        {
            string name = ThemeName(block.Groups["selector"].Value.Trim());
            if (themes.Any(theme => theme.CssName == name))
            {
                throw new TokensFormatException($"Theme '{name}' is declared twice.");
            }

            themes.Add(new ThemeTokens(name, ParseRoles(name, block.Groups["body"].Value)));
        }

        if (themes.Count == 0)
        {
            throw new TokensFormatException("No theme block found.");
        }

        RequireSameRoles(themes);
        return themes;
    }

    private static string ThemeName(string selector)
    {
        if (selector == DarkSelector)
        {
            return DarkThemeName;
        }

        Match themed = ThemedSelector().Match(selector);
        return themed.Success
            ? themed.Groups["name"].Value
            : throw new TokensFormatException($"Selector '{selector}' is not '.dr' or '.dr[data-theme=\"name\"]'.");
    }

    private static List<TokenRole> ParseRoles(string theme, string body)
    {
        List<TokenRole> roles = [];
        foreach (string declaration in body.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Match match = Declaration().Match(declaration);
            if (!match.Success)
            {
                throw new TokensFormatException($"Theme '{theme}': '{declaration}' is not '--role:#rrggbb'.");
            }

            string role = match.Groups["role"].Value;
            if (roles.Any(existing => existing.CssName == role))
            {
                throw new TokensFormatException($"Theme '{theme}' declares '{role}' twice.");
            }

            roles.Add(new TokenRole(role, Rgba.ParseHex(match.Groups["value"].Value), $"--{role} in tokens.css"));
        }

        return roles.Count > 0 ? roles : throw new TokensFormatException($"Theme '{theme}' declares no roles.");
    }

    private static void RequireSameRoles(List<ThemeTokens> themes)
    {
        string[] expected = [.. themes[0].Roles.Select(role => role.CssName)];
        foreach (ThemeTokens theme in themes.Skip(1))
        {
            string[] actual = [.. theme.Roles.Select(role => role.CssName)];
            string[] missing = [.. expected.Except(actual)];
            string[] extra = [.. actual.Except(expected)];
            if (missing.Length > 0 || extra.Length > 0)
            {
                throw new TokensFormatException(
                    $"Theme '{theme.CssName}' differs from '{themes[0].CssName}': missing [{string.Join(", ", missing)}], extra [{string.Join(", ", extra)}].");
            }
        }
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"(?<selector>[^{}]+)\{(?<body>[^{}]*)\}")]
    private static partial Regex Block();

    [GeneratedRegex("^\\.dr\\[data-theme=\"(?<name>[a-z0-9-]+)\"\\]$")]
    private static partial Regex ThemedSelector();

    [GeneratedRegex(@"^--(?<role>[a-z0-9-]+)\s*:\s*(?<value>\S.*)$")]
    private static partial Regex Declaration();
}
