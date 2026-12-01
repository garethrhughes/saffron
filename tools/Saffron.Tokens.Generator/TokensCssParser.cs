using System.Text.RegularExpressions;

namespace Saffron.Tokens.Generator;

/// <summary>
/// Reads the theme blocks of docs/design/tokens.css. Deliberately strict: the file is the single source of
/// colour, so anything this does not understand stops the build instead of being skipped.
/// </summary>
/// <remarks>
/// The file follows the CSS cascade the frames use. Each theme's first block declares the same base roles.
/// Later <c>.dr</c> blocks add roles to every theme; a later themed block may restate one of those roles for
/// its theme only, and nothing else. A value is a colour (<see cref="CssColourExpression"/>), and a
/// <c>var()</c> in it reads the role as the theme being built has it, as the browser does.
/// </remarks>
public static partial class TokensCssParser
{
    private const string DarkSelector = ".dr";
    private const string DarkThemeName = "dark";

    public static IReadOnlyList<ThemeTokens> Parse(string css)
    {
        string withoutComments = Comment().Replace(css, string.Empty);
        List<string> order = [];
        Dictionary<string, List<List<Declaration>>> blocksByTheme = new(StringComparer.Ordinal);
        foreach (Match block in Block().Matches(withoutComments))
        {
            string name = ThemeName(block.Groups["selector"].Value.Trim());
            if (!blocksByTheme.TryGetValue(name, out List<List<Declaration>>? blocks))
            {
                if (order.Count == 0 && name != DarkThemeName)
                {
                    throw new TokensFormatException($"The first block is '{name}'; it must be '.dr', which every theme builds on.");
                }

                blocks = [];
                blocksByTheme.Add(name, blocks);
                order.Add(name);
            }

            blocks.Add(ParseDeclarations(name, block.Groups["body"].Value));
        }

        if (order.Count == 0)
        {
            throw new TokensFormatException("No theme block found.");
        }

        RequireSameBaseRoles(order, blocksByTheme);
        List<Declaration> dark = Merge(DarkThemeName, blocksByTheme[DarkThemeName], inherited: null);
        return [.. order.Select(name => Evaluate(name, name == DarkThemeName ? dark : Merge(name, blocksByTheme[name], dark)))];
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

    private static List<Declaration> ParseDeclarations(string theme, string body)
    {
        List<Declaration> declarations = [];
        foreach (string text in body.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Match match = DeclarationPattern().Match(text);
            if (!match.Success)
            {
                throw new TokensFormatException($"Theme '{theme}': '{text}' is not '--role:<colour>'.");
            }

            string role = match.Groups["role"].Value;
            if (declarations.Any(existing => existing.Role == role))
            {
                throw new TokensFormatException($"Theme '{theme}' declares '{role}' twice.");
            }

            declarations.Add(new Declaration(role, Whitespace().Replace(match.Groups["value"].Value.Trim(), " ")));
        }

        return declarations.Count > 0 ? declarations : throw new TokensFormatException($"Theme '{theme}' declares no roles.");
    }

    /// <summary>Every theme's first block names the same roles: a theme cannot lose a base role to the cascade.</summary>
    private static void RequireSameBaseRoles(List<string> order, Dictionary<string, List<List<Declaration>>> blocksByTheme)
    {
        string[] expected = [.. blocksByTheme[order[0]][0].Select(declaration => declaration.Role)];
        foreach (string theme in order.Skip(1))
        {
            string[] actual = [.. blocksByTheme[theme][0].Select(declaration => declaration.Role)];
            string[] missing = [.. expected.Except(actual)];
            string[] extra = [.. actual.Except(expected)];
            if (missing.Length > 0 || extra.Length > 0)
            {
                throw new TokensFormatException(
                    $"Theme '{theme}' differs from '{order[0]}': missing [{string.Join(", ", missing)}], extra [{string.Join(", ", extra)}].");
            }
        }
    }

    /// <summary>
    /// One theme's declarations in the order dark declares its roles. Dark's later blocks add roles; another
    /// theme's later blocks may only restate a role dark added.
    /// </summary>
    private static List<Declaration> Merge(string theme, List<List<Declaration>> blocks, List<Declaration>? inherited)
    {
        List<Declaration> own = [];
        foreach (Declaration declaration in blocks.SelectMany(block => block))
        {
            if (own.Any(existing => existing.Role == declaration.Role))
            {
                throw new TokensFormatException($"Theme '{theme}' declares '{declaration.Role}' twice.");
            }

            if (inherited is not null && inherited.All(existing => existing.Role != declaration.Role))
            {
                throw new TokensFormatException($"Theme '{theme}' declares '{declaration.Role}', which '.dr' does not.");
            }

            own.Add(declaration);
        }

        return inherited is null
            ? own
            : [.. inherited.Select(parent => own.FirstOrDefault(mine => mine.Role == parent.Role) ?? parent)];
    }

    private static ThemeTokens Evaluate(string theme, List<Declaration> declarations)
    {
        Dictionary<string, string> expressions = declarations.ToDictionary(declaration => declaration.Role, declaration => declaration.Value, StringComparer.Ordinal);
        Dictionary<string, Rgba> resolved = new(StringComparer.Ordinal);
        HashSet<string> resolving = new(StringComparer.Ordinal);

        Rgba Resolve(string role)
        {
            if (resolved.TryGetValue(role, out Rgba value))
            {
                return value;
            }

            if (!expressions.TryGetValue(role, out string? expression))
            {
                throw new TokensFormatException($"Theme '{theme}': var(--{role}) names a role that is not declared.");
            }

            if (!resolving.Add(role))
            {
                throw new TokensFormatException($"Theme '{theme}': '--{role}' refers to itself through var().");
            }

            value = CssColourExpression.Evaluate(expression, Resolve, $"Theme '{theme}', --{role}");
            resolving.Remove(role);
            resolved[role] = value;
            return value;
        }

        return new ThemeTokens(theme, [.. declarations.Select(declaration => new TokenRole(declaration.Role, Resolve(declaration.Role), Origin(declaration)))]);
    }

    private static string Origin(Declaration declaration) => declaration.Value.StartsWith('#')
        ? $"--{declaration.Role} in tokens.css"
        : $"--{declaration.Role} in tokens.css: {declaration.Value}";

    private sealed record Declaration(string Role, string Value);

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"(?<selector>[^{}]+)\{(?<body>[^{}]*)\}")]
    private static partial Regex Block();

    [GeneratedRegex("^\\.dr\\[data-theme=\"(?<name>[a-z0-9-]+)\"\\]$")]
    private static partial Regex ThemedSelector();

    [GeneratedRegex(@"^--(?<role>[a-z0-9-]+)\s*:\s*(?<value>\S.*)$", RegexOptions.Singleline)]
    private static partial Regex DeclarationPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
