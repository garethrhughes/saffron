using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Spike.UI;

/// <summary>Colour roles copied by hand from docs/design/tokens.css (spike only; the plan generates these).</summary>
public static class Palette
{
    static readonly string[] Roles =
    [
        "surface", "surface-alt", "panel-bg", "surface-raised", "surface-active", "border-color", "border-light",
        "title-ink", "text-primary", "text-secondary", "rail-bg", "rail-active-bg", "rail-icon-rest",
        "rail-icon-active", "rail-indicator", "rail-action", "rail-action-ink", "primary", "primary-fg", "accent",
        "ok", "warn", "danger", "kbd-border", "kbd-bg", "kbd-ink", "term-bg",
    ];

    static readonly Dictionary<string, string[]> Themes = new()
    {
        ["dark"] =
        [
            "#282c34", "#21252b", "#2c313a", "#3e4451", "#3e4451", "#3e4451", "#333842", "#d7dce5", "#abb2bf",
            "#9da5b4", "#1b1e24", "#2d3036", "#6e7177", "#e6e9ef", "#61afef", "#61afef", "#1b1e24", "#4874c8",
            "#ffffff", "#61afef", "#98c379", "#e5c07b", "#e06c75", "#4b5263", "#2c313a", "#abb2bf", "#21252b",
        ],
        ["light"] =
        [
            "#ffffff", "#f8fafc", "#f6f9fe", "#e2e8f0", "#dbeafe", "#e2e8f0", "#f1f5f9", "#0f172a", "#1e293b",
            "#475569", "#0f172a", "#242b3d", "#676d7b", "#f6f9fe", "#487cee", "#1d4ed8", "#ffffff", "#2563eb",
            "#ffffff", "#1d4ed8", "#15803d", "#92400e", "#991b1b", "#cbd5e1", "#f8fafc", "#334155", "#f8fafc",
        ],
        ["flexoki-dark"] =
        [
            "#100f0f", "#1c1b1a", "#1c1b1a", "#343331", "#122f2c", "#282726", "#1c1b1a", "#e6e4d9", "#cecdc3",
            "#b7b5ac", "#100f0f", "#282726", "#6f6e69", "#f2f0e5", "#3aa99f", "#3aa99f", "#100f0f", "#3aa99f",
            "#100f0f", "#3aa99f", "#879a39", "#d0a215", "#d14d41", "#403e3c", "#1c1b1a", "#b7b5ac", "#1c1b1a",
        ],
    };

    public static string Key(string role) =>
        "Color." + string.Concat(role.Split('-').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

    public static Color Get(string role) => Color.FromArgb(Themes[SpikeOptions.Theme][Array.IndexOf(Roles, role)]);

    public static void AddTo(ResourceDictionary resources)
    {
        foreach (var role in Roles)
            resources[Key(role)] = Get(role);
    }
}
