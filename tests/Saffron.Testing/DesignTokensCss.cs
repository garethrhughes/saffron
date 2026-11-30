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

    /// <summary>Theme name to (role name without the leading dashes, lower-case #rrggbb).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Read()
    {
        Dictionary<string, IReadOnlyDictionary<string, string>> themes = [];
        string css = File.ReadAllText(FilePath);
        foreach (Match block in Block().Matches(css))
        {
            string selector = block.Groups["selector"].Value.Trim();
            string theme = selector == ".dr" ? "dark" : Theme().Match(selector).Groups["name"].Value;
            Dictionary<string, string> roles = [];
            foreach (Match declaration in Declaration().Matches(block.Groups["body"].Value))
            {
                roles.Add(declaration.Groups["role"].Value, declaration.Groups["hex"].Value.ToLowerInvariant());
            }

            themes.Add(theme, roles);
        }

        return themes;
    }

    [GeneratedRegex(@"(?<selector>\.dr[^{]*)\{(?<body>[^}]*)\}")]
    private static partial Regex Block();

    [GeneratedRegex("data-theme=\"(?<name>[^\"]+)\"")]
    private static partial Regex Theme();

    [GeneratedRegex(@"--(?<role>[a-z0-9-]+)\s*:\s*(?<hex>#[0-9a-fA-F]{6})\s*;")]
    private static partial Regex Declaration();
}
