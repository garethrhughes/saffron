using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Feature 0050, AC-4 (issue #21): <c>BorderHandler.ApplyBorderCss</c> knows a solid background only and paints nothing for a gradient, and
/// <c>BoxViewHandler.OnDraw</c> paints <c>BoxView.Color</c>, or a grey of its own when there is none. So of the app's fades the diff's was a solid grey and
/// those of the workflow strip and the terminal's tabs were never there. This gives a <c>Border</c> with a linear gradient the CSS for it, in a provider of
/// its own. A <c>BoxView</c> stays as it is: draw a fade with a <c>Border</c>. Delete when the backend paints a border's gradient.
/// </summary>
public static class ABorderPaintsNoGradient
{
    // Above the backend's own per-widget provider, which may say that there is no image.
    private const uint ProviderPriority = Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 10;
    private const double HalfTurn = 180;

    // CSS counts from "to top", MAUI's points from the left to the right.
    private const double CssOffset = 90;
    private const double Percent = 100;

    private static readonly ConditionalWeakTable<Gtk.Widget, Gtk.CssProvider> Providers = [];

    public static void Register() => BorderHandler.Mapper.AppendToMapping(nameof(IView.Background), Apply);

    /// <summary>The CSS for a linear gradient, or null for any other background, which the backend paints.</summary>
    public static string? CssFor(Paint? background)
    {
        if (background is not LinearGradientPaint { GradientStops.Length: > 0 } gradient)
        {
            return null;
        }

        double angle = (Math.Atan2(gradient.EndPoint.Y - gradient.StartPoint.Y, gradient.EndPoint.X - gradient.StartPoint.X) * HalfTurn / Math.PI) + CssOffset;
        IEnumerable<string> stops = gradient.GradientStops.OrderBy(static stop => stop.Offset).Select(static stop =>
            string.Create(CultureInfo.InvariantCulture, $"{stop.Color.ToRgbaString()} {stop.Offset * Percent:0.##}%"));
        return string.Create(CultureInfo.InvariantCulture, $"* {{ background-image: linear-gradient({angle:0.##}deg, {string.Join(", ", stops)}); }}");
    }

    private static string ToRgbaString(this Color color)
    {
        color.ToRgba(out byte red, out byte green, out byte blue, out _);
        return string.Create(CultureInfo.InvariantCulture, $"rgba({red}, {green}, {blue}, {color.Alpha:0.###})");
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

        if (CssFor(border.Background) is not { } css)
        {
            return;
        }

        Gtk.CssProvider provider = Gtk.CssProvider.New();
        provider.LoadFromString(css);
        native.GetStyleContext().AddProvider(provider, ProviderPriority);
        Providers.Add(native, provider);
    }
}
