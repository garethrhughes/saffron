namespace Saffron.Tokens.Generator;

public static class Naming
{
    public const string GeneratedNamespace = "Saffron.UI.Design.Generated";

    private const string ResourceKeyPrefix = "Color.";

    /// <summary>"surface-alt" becomes "SurfaceAlt"; "flexoki-dark" becomes "FlexokiDark".</summary>
    public static string Pascal(string cssName) =>
        string.Concat(cssName.Split('-').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    /// <summary>"surface-alt" becomes "Color.SurfaceAlt", the key a component binds with DynamicResource.</summary>
    public static string ResourceKey(string cssName) => ResourceKeyPrefix + Pascal(cssName);

    public static string ThemeClass(ThemeTokens theme) => "Theme" + Pascal(theme.CssName);

    public static string ThemeFileStem(ThemeTokens theme) => "Theme." + Pascal(theme.CssName);
}
