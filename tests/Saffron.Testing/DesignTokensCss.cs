using System.Text.RegularExpressions;

namespace Saffron.Testing;

/// <summary>
/// A second, deliberately naive reader of docs/design/tokens.css for tests. It shares no code with the
/// generator's parser, so a test that compares generated output with what this reads can fail when the
/// generator is wrong (corrections log, pattern 3 and 7).
/// </summary>
public static partial class DesignTokensCss
{
    public static readonly IReadOnlyList<string> ThemeNames = ["dark", "light", "flexoki-dark"];

    public static string FilePath { get; } = RepositoryRoot.Combine("docs", "design", "tokens.css");

    /// <summary>
    /// Theme name to (role name without the leading dashes, lower-case #rrggbb), for the roles whose value is
    /// written as a hex colour. Every <c>.dr</c> block is dark's; another theme starts from dark's roles and
    /// overwrites the ones it declares, as the cascade does. Roles written as color-mix, var or rgba are left out.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Read()
    {
        Dictionary<string, Dictionary<string, string>> own = [];
        string css = Comment().Replace(File.ReadAllText(FilePath), string.Empty);
        foreach (Match block in Block().Matches(css))
        {
            string selector = block.Groups["selector"].Value.Trim();
            string theme = selector == ".dr" ? "dark" : Theme().Match(selector).Groups["name"].Value;
            if (!own.TryGetValue(theme, out Dictionary<string, string>? roles))
            {
                roles = [];
                own.Add(theme, roles);
            }

            foreach (Match declaration in Declaration().Matches(block.Groups["body"].Value))
            {
                roles.Add(declaration.Groups["role"].Value, declaration.Groups["hex"].Value.ToLowerInvariant());
            }
        }

        Dictionary<string, IReadOnlyDictionary<string, string>> themes = [];
        foreach ((string theme, Dictionary<string, string> roles) in own)
        {
            Dictionary<string, string> merged = theme == "dark" ? roles : new Dictionary<string, string>(own["dark"]);
            foreach ((string role, string hex) in roles)
            {
                merged[role] = hex;
            }

            themes.Add(theme, merged);
        }

        return themes;
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"(?<selector>\.dr[^{]*)\{(?<body>[^}]*)\}")]
    private static partial Regex Block();

    [GeneratedRegex("data-theme=\"(?<name>[^\"]+)\"")]
    private static partial Regex Theme();

    [GeneratedRegex(@"--(?<role>[a-z0-9-]+)\s*:\s*(?<hex>#[0-9a-fA-F]{6})\s*;")]
    private static partial Regex Declaration();
}
