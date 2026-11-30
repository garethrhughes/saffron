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
    /// The top bar's literal colours (docs/design/DELTA-2026-11-30-top-bar.md, sections 2 and 3). The delta
    /// keeps them literal on purpose: the bar is always on rail-bg, which is dark in all three themes, so they
    /// are the same value in every theme. If a light rail is ever added they need real tokens.
    /// top-bar-attention (the pill's amber diamond) is not white-with-alpha and has no role in tokens.css:
    /// it is carried here so the pill can be drawn, and is an open question for the designer.
    /// </summary>
    public static IReadOnlyList<(string CssName, Rgba Value, string Origin)> TopBarLiterals { get; } =
    [
        ("top-bar-field-border", White.WithAlphaPercent(16), "rgba(255, 255, 255, 0.16), command field border"),
        ("top-bar-field-fill", White.WithAlphaPercent(6), "rgba(255, 255, 255, 0.06), command field fill"),
        ("top-bar-pill-fill", White.WithAlphaPercent(10), "rgba(255, 255, 255, 0.1), status pill fill"),
        ("top-bar-control-fill", White.WithAlphaPercent(12), "rgba(255, 255, 255, 0.12), Linux window buttons"),
        ("top-bar-attention", Rgba.ParseHex("#fbbf24"), "#fbbf24, status pill diamond; needs a role from the designer"),
    ];

    public static ThemeTokens Extend(ThemeTokens theme)
    {
        IEnumerable<TokenRole> alpha = AlphaOfRole.Select(derived => new TokenRole(
            derived.CssName,
            theme.ValueOf(derived.BaseRole).WithAlphaPercent(derived.AlphaPercent),
            $"--{derived.BaseRole} at {derived.AlphaPercent}% alpha"));
        IEnumerable<TokenRole> topBar = TopBarLiterals.Select(literal => new TokenRole(literal.CssName, literal.Value, literal.Origin));

        return theme with { Roles = [.. theme.Roles, .. alpha, .. topBar] };
    }
}
