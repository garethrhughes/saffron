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
    /// (proposal 0001, section 5). The danger washes are DELTA-2026-12-01-design-answers.md, item 1. The plan's
    /// focus-ring (accent at 35%) went when the delta made focus-ring a role in tokens.css: solid accent.
    /// </summary>
    public static IReadOnlyList<(string CssName, string BaseRole, int AlphaPercent)> AlphaOfRole { get; } =
    [
        ("diff-add-bg", "ok", 16),
        ("diff-del-bg", "danger", 16),
        ("selection-bg", "accent", 28),
        ("warn-wash", "warn", 14),
        ("warn-mark", "warn", 22),
        ("danger-hover", "danger", 12),
        ("danger-press", "danger", 20),
        ("window-edge", "title-ink", 10),

        // DQ-74: a hidden character's tag. DQ-70: where the diff's right-edge fade starts, term-bg with nothing of it showing.
        ("warn-tag", "warn", 16),
        ("term-bg-clear", "term-bg", 0),

        // DQ-189: where the workflow strip's edge fades start, surface-alt with nothing of it showing.
        ("surface-alt-clear", "surface-alt", 0),

        // DQ-361, DQ-364, DQ-366: in a reply, a quote's bar, a rule and the line under a table's header.
        ("reply-line", "text-secondary", 40),
    ];

    /// <summary>
    /// A wash composited over an opaque fill: the raised button's hover and pressed ("hover-wash over the fill",
    /// DELTA-2026-12-01-design-answers.md, item 1). A button's content draws its own fill, so it needs the result
    /// as one colour.
    /// </summary>
    public static IReadOnlyList<(string CssName, string TopRole, string BottomRole)> Over { get; } =
    [
        ("raised-hover", "hover-wash", "surface-raised"),
        ("raised-press", "press-wash", "surface-raised"),
    ];

    /// <summary>
    /// A role mixed with another at a share the frames use.
    /// </summary>
    public static IReadOnlyList<(string CssName, string BaseRole, int Percent, string InkRole)> Inked { get; } =
    [
        // The border of a box that warns (WsApproval, ThreadCards, the connections' sheets): color-mix(in srgb, warn 55%, border-color).
        ("warn-border", "warn", 55, "border-color"),

        // DQ-401 (TerminalDrawer): a terminal's bright colour, 80% of its plain role over the title ink.
        ("term-danger-bright", "term-danger", 80, "title-ink"),
        ("ok-bright", "ok", 80, "title-ink"),
        ("warn-bright", "warn", 80, "title-ink"),
        ("accent-bright", "accent", 80, "title-ink"),
        ("tag-3-bright", "tag-3", 80, "title-ink"),
        ("tag-1-bright", "tag-1", 80, "title-ink"),
    ];

    /// <summary>
    /// Colours the design fixes as literals, the same value in every theme, with no custom property in
    /// tokens.css. The top bar's white washes are literal on purpose (DELTA-2026-11-30-top-bar.md, section 2:
    /// the bar is always on rail-bg, which is dark in all three themes; a light rail would need real tokens).
    /// The Linux window buttons' hover and pressed fills are the states table of DELTA-2026-12-01-design-answers.md
    /// (item 1), which gives them as literals beside the resting .12. The app mark's colours, once here, are
    /// roles in tokens.css since that delta.
    /// </summary>
    public static IReadOnlyList<(string CssName, Rgba Value, string Origin)> FixedLiterals { get; } =
    [
        ("top-bar-field-border", White.WithAlphaPercent(16), "rgba(255, 255, 255, 0.16), command field border"),
        ("top-bar-field-fill", White.WithAlphaPercent(6), "rgba(255, 255, 255, 0.06), command field fill"),
        ("top-bar-pill-fill", White.WithAlphaPercent(10), "rgba(255, 255, 255, 0.1), status pill fill"),
        ("top-bar-control-fill", White.WithAlphaPercent(12), "rgba(255, 255, 255, 0.12), Linux window buttons"),
        ("top-bar-control-hover", White.WithAlphaPercent(20), "rgba(255, 255, 255, 0.20), Linux window buttons, hovered"),
        ("top-bar-control-press", White.WithAlphaPercent(28), "rgba(255, 255, 255, 0.28), Linux window buttons, pressed"),
    ];

    public static ThemeTokens Extend(ThemeTokens theme)
    {
        IEnumerable<TokenRole> alpha = AlphaOfRole.Select(derived => new TokenRole(
            derived.CssName,
            theme.ValueOf(derived.BaseRole).WithAlphaPercent(derived.AlphaPercent),
            $"--{derived.BaseRole} at {derived.AlphaPercent}% alpha"));
        IEnumerable<TokenRole> topBar = FixedLiterals.Select(literal => new TokenRole(literal.CssName, literal.Value, literal.Origin));
        IEnumerable<TokenRole> over = Over.Select(derived => new TokenRole(
            derived.CssName,
            theme.ValueOf(derived.TopRole).Over(theme.ValueOf(derived.BottomRole)),
            $"--{derived.TopRole} over --{derived.BottomRole}"));
        IEnumerable<TokenRole> inked = Inked.Select(derived => new TokenRole(
            derived.CssName,
            theme.ValueOf(derived.BaseRole).WithAlphaPercent(derived.Percent).Over(theme.ValueOf(derived.InkRole)),
            $"--{derived.BaseRole} at {derived.Percent}% over --{derived.InkRole}"));
        string[] clash = [.. AlphaOfRole.Select(derived => derived.CssName).Concat(Inked.Select(derived => derived.CssName)).Concat(FixedLiterals.Select(literal => literal.CssName)).Concat(Over.Select(derived => derived.CssName)).Where(name => theme.Roles.Any(role => role.CssName == name))];
        if (clash.Length > 0)
        {
            throw new TokensFormatException($"tokens.css now declares [{string.Join(", ", clash)}]; take it out of the generator's derived roles.");
        }

        return theme with { Roles = [.. theme.Roles, .. alpha, .. over, .. inked, .. topBar] };
    }
}
