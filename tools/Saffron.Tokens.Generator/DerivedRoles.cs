namespace Saffron.Tokens.Generator;

/// <summary>
/// Roles that are not custom properties in tokens.css but are still colour the frames use. They are generated
/// beside the CSS roles so that no component ever holds a colour literal.
/// </summary>
public static class DerivedRoles
{
    private static readonly Rgba White = new(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue);

    /// <summary>
    /// Each <c>color-mix(in srgb, X n%, transparent)</c> in the frames: the role's RGB at that alpha
    /// (proposal 0001, section 5).
    /// </summary>
    public static IReadOnlyList<(string CssName, string BaseRole, int AlphaPercent)> AlphaOfRole { get; } =
    [
        ("diff-add-bg", "ok", 16),
        ("diff-del-bg", "danger", 16),
        ("selection-bg", "accent", 28),
        ("focus-ring", "accent", 35),
        ("warn-wash", "warn", 14),
        ("warn-mark", "warn", 22),
    ];

    /// <summary>
    /// Colours the design fixes as literals, the same value in every theme, with no custom property in
    /// tokens.css. The top bar's white washes are literal on purpose (DELTA-2026-11-30-top-bar.md, section 2:
    /// the bar is always on rail-bg, which is dark in all three themes; a light rail would need real tokens).
    /// The app mark's colours (section 8, the "Small mark" column) are fixed too. saffron-gold is one value
    /// for two uses, as the delta directs: the mark's threads and the status pill's diamond.
    /// All of these still need roles from the designer if they are ever to differ by theme.
    /// </summary>
    public static IReadOnlyList<(string CssName, Rgba Value, string Origin)> FixedLiterals { get; } =
    [
        ("top-bar-field-border", White.WithAlphaPercent(16), "rgba(255, 255, 255, 0.16), command field border"),
        ("top-bar-field-fill", White.WithAlphaPercent(6), "rgba(255, 255, 255, 0.06), command field fill"),
        ("top-bar-pill-fill", White.WithAlphaPercent(10), "rgba(255, 255, 255, 0.1), status pill fill"),
        ("top-bar-control-fill", White.WithAlphaPercent(12), "rgba(255, 255, 255, 0.12), Linux window buttons"),
        ("mark-petal-centre", Rgba.ParseHex("#a78bfa"), "#a78bfa, the app mark's centre petal at small sizes"),
        ("mark-petal-side", Rgba.ParseHex("#8b5cf6"), "#8b5cf6, the app mark's side petals at small sizes"),
        ("saffron-gold", Rgba.ParseHex("#fbbf24"), "#fbbf24, the app mark's threads and the status pill's diamond"),
    ];

    public static ThemeTokens Extend(ThemeTokens theme)
    {
        IEnumerable<TokenRole> alpha = AlphaOfRole.Select(derived => new TokenRole(
            derived.CssName,
            theme.ValueOf(derived.BaseRole).WithAlphaPercent(derived.AlphaPercent),
            $"--{derived.BaseRole} at {derived.AlphaPercent}% alpha"));
        IEnumerable<TokenRole> topBar = FixedLiterals.Select(literal => new TokenRole(literal.CssName, literal.Value, literal.Origin));

        return theme with { Roles = [.. theme.Roles, .. alpha, .. topBar] };
    }
}
