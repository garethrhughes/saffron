using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Backend gap 2: <c>BorderHandler</c> writes <c>Math.Max(1, (int)StrokeThickness)</c>, so a 1.5 px stroke is
/// drawn at 1 px, and its dash mapper is a no-op. This adds a per-widget CSS rule with the fractional
/// <c>border-width</c>, and <c>border-style: dashed</c> when a dash pattern is set (GTK's CSS ignores the
/// pattern itself: use a <c>Rectangle</c> with <c>StrokeDashArray</c> behind the content where the frame's
/// exact dashes matter). Delete when the backend keeps fractional strokes.
/// </summary>
public static class BorderStrokeIsWholePixels
{
    // Above the backend's own per-widget provider, so this rule wins.
    private const uint ProviderPriority = Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 10;

    private static readonly ConditionalWeakTable<Gtk.Widget, Gtk.CssProvider> Providers = [];

    public static void Register()
    {
        BorderHandler.Mapper.AppendToMapping(nameof(IBorderView.StrokeThickness), Apply);
        BorderHandler.Mapper.AppendToMapping(nameof(IBorderView.StrokeDashPattern), Apply);
    }

    /// <summary>The CSS that corrects the stroke, or null when the backend already draws it correctly.</summary>
    public static string? CssFor(double strokeThickness, bool dashed)
    {
        bool fractional = strokeThickness != Math.Floor(strokeThickness);
        if (!dashed && !fractional)
        {
            return null;
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"* {{ border-width: {strokeThickness}px; border-style: {(dashed ? "dashed" : "solid")}; }}");
    }

    private static void Apply(BorderHandler handler, IBorderView border)
    {
        if (handler.PlatformView is not Gtk.Widget native)
        {
            return;
        }

        if (Providers.TryGetValue(native, out Gtk.CssProvider? previous))
        {
            native.GetStyleContext().RemoveProvider(previous);
            Providers.Remove(native);
        }

        if (CssFor(border.StrokeThickness, border.StrokeDashPattern is { Length: > 0 }) is not { } css)
        {
            return;
        }

        Gtk.CssProvider provider = Gtk.CssProvider.New();
        provider.LoadFromString(css);
        native.GetStyleContext().AddProvider(provider, ProviderPriority);
        Providers.Add(native, provider);
    }
}
