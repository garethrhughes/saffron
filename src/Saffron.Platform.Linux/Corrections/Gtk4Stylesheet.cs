using System.Globalization;
using System.Text;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>One button variant: its stylesheet class, its corner radius and the ink its state washes use.</summary>
public sealed record Gtk4ButtonStyle(string CssClass, double CornerRadius, string InkHex);

/// <summary>
/// Everything the stylesheet draws, handed over by the head from the generated tokens and <c>Metrics</c>, so
/// no colour or size is written here. The four state values are placeholders: the frames draw no hover,
/// pressed, focused or disabled state (design question DQ-7).
/// </summary>
public sealed record Gtk4StylesheetSpec(
    IReadOnlyList<Gtk4ButtonStyle> Buttons,
    string FocusRingHex,
    double FocusRingAlpha,
    double FocusRingWidth,
    double HoverWashAlpha,
    double PressedWashAlpha,
    double DisabledOpacity,
    double WindowCornerRadius);

/// <summary>
/// The one application stylesheet (spike S6): it removes GTK's own chrome from the widgets Saffron restyles
/// and removes the backend's 200 ms transition on every widget (backend gap 11), which the frames do not
/// have. Control variants are CSS classes; nothing is set per widget. The resting look of a button is drawn
/// by its MAUI content, so only the state washes and the focus ring live here.
/// </summary>
public static class Gtk4Stylesheet
{
    /// <summary>On every native button Saffron creates.</summary>
    public const string ButtonClass = "sf";

    /// <summary>On the window when the app draws its own frame.</summary>
    public const string WindowClass = "sf-window";

    // Above the backend's per-widget providers (application priority), so these rules win.
    public const uint Priority = Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 50;

    public static string Build(Gtk4StylesheetSpec spec)
    {
        StringBuilder css = new();
        CultureInfo invariant = CultureInfo.InvariantCulture;

        // The backend adds a 200 ms transition to every widget; the frames specify none.
        css.Append("* { transition: none; }\n");

        // The app's own window frame: nothing of the theme's window background may show outside the rounded
        // corners, and a maximised, tiled or fullscreen window is square. Without a compositor (solid-csd)
        // there is no transparency to round into, so the window stays square there too.
        css.Append(invariant, $"window.{WindowClass} {{ background: none; background-color: transparent; border-radius: {spec.WindowCornerRadius}px; }}\n");
        css.Append(invariant, $"window.{WindowClass}.maximized, window.{WindowClass}.tiled, window.{WindowClass}.tiled-top, window.{WindowClass}.tiled-bottom, window.{WindowClass}.tiled-left, window.{WindowClass}.tiled-right, window.{WindowClass}.fullscreen, window.{WindowClass}.solid-csd {{ border-radius: 0; }}\n");

        // Buttons: every piece of theme chrome is named, because 'all: unset' would also drop the font MAUI sets.
        css.Append(invariant, $"button.{ButtonClass} {{ min-width: 0; min-height: 0; margin: 0; padding: 0; border: none; background-image: none; background-color: transparent; box-shadow: none; text-shadow: none; outline: none; -gtk-icon-shadow: none; }}\n");
        css.Append(invariant, $"button.{ButtonClass}:disabled {{ opacity: {spec.DisabledOpacity}; }}\n");
        foreach (Gtk4ButtonStyle button in spec.Buttons)
        {
            string selector = $"button.{ButtonClass}.{button.CssClass}";
            css.Append(invariant, $"{selector} {{ border-radius: {button.CornerRadius}px; }}\n");
            css.Append(invariant, $"{selector}:hover {{ background-color: alpha({button.InkHex}, {spec.HoverWashAlpha}); }}\n");
            css.Append(invariant, $"{selector}:active {{ background-color: alpha({button.InkHex}, {spec.PressedWashAlpha}); }}\n");
            css.Append(invariant, $"{selector}:focus-visible {{ box-shadow: 0 0 0 {spec.FocusRingWidth}px alpha({spec.FocusRingHex}, {spec.FocusRingAlpha}); }}\n");
        }

        return css.ToString();
    }

    /// <summary>Loads <paramref name="css"/> for the whole display. Call once GTK is running.</summary>
    public static void Load(string css, Action<string> onParsingError)
    {
        Gtk.CssProvider provider = Gtk.CssProvider.New();
        provider.OnParsingError += (_, args) => onParsingError(args.Error.Message ?? string.Empty);
        provider.LoadFromString(css);
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, provider, Priority);
    }
}
