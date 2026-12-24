using System.Globalization;
using System.Text;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>The family and weight a bundled font file declares, which is what Pango knows it by.</summary>
public sealed record PangoFont(string Family, int Weight);

/// <summary>One run of a formatted label, in MAUI's units (pixels).</summary>
public sealed record SpanText(string Text, string? ColorHex = null, string? FontAlias = null, bool Bold = false, double? FontSize = null, double CharacterSpacing = 0, bool Italic = false, bool Strikethrough = false, bool Underline = false);

/// <summary>
/// Backend gap 7: the stock markup for <c>FormattedText</c> passes the MAUI font alias as
/// <c>font_family</c> (Pango does not know it, so the span falls back to the default face), writes the size
/// and letter spacing in points where MAUI means pixels (a 12.5 px span is drawn at 16.7 px), and can only
/// say <c>weight="bold"</c>, never italic, struck through or underlined. This replaces the markup with the real family name, a numeric weight, and sizes
/// converted to Pango units. Delete when the backend's <c>BuildPangoMarkup</c> is right.
/// </summary>
public static class SpanMarkupUsesAliasAndPoints
{
    // Pango sizes are in 1/1024 of a point, and a CSS pixel is 0.75 pt at 96 dpi.
    private const double PangoUnitsPerPixel = 0.75 * 1024;
    private const int RegularWeight = 400;
    private const double ChannelMax = 255;

    public static void Register(IReadOnlyDictionary<string, PangoFont> fontsByAlias) =>
        LabelHandler.Mapper.AppendToMapping(nameof(Label.FormattedText), (handler, label) =>
        {
            if (label is not Label { FormattedText.Spans.Count: > 0 } mauiLabel || handler.PlatformView is not { } native)
            {
                return;
            }

            native.SetMarkup(BuildMarkup(mauiLabel.FormattedText.Spans.Select(Describe), fontsByAlias));
        });

    public static string BuildMarkup(IEnumerable<SpanText> spans, IReadOnlyDictionary<string, PangoFont> fontsByAlias)
    {
        StringBuilder markup = new();
        foreach (SpanText span in spans.Where(span => span.Text.Length > 0))
        {
            string attributes = Attributes(span, fontsByAlias);
            string text = Escape(span.Text);
            markup.Append(attributes.Length > 0 ? $"<span{attributes}>{text}</span>" : text);
        }

        return markup.ToString();
    }

    private static string Attributes(SpanText span, IReadOnlyDictionary<string, PangoFont> fontsByAlias)
    {
        StringBuilder attributes = new();
        if (span.ColorHex is { } color)
        {
            attributes.Append(CultureInfo.InvariantCulture, $" foreground=\"{Escape(color)}\"");
        }

        if (span.FontAlias is { Length: > 0 } alias)
        {
            PangoFont font = fontsByAlias.TryGetValue(alias, out PangoFont? known) ? known : new PangoFont(alias, RegularWeight);
            attributes.Append(CultureInfo.InvariantCulture, $" font_family=\"{Escape(font.Family)}\" weight=\"{font.Weight}\"");
        }
        else if (span.Bold)
        {
            attributes.Append(" weight=\"bold\"");
        }

        if (span.Italic)
        {
            // The stock markup has no italic at all. Geist ships no italic face, so Pango slants the upright one.
            attributes.Append(" style=\"italic\"");
        }

        if (span.Strikethrough)
        {
            attributes.Append(" strikethrough=\"true\"");
        }

        if (span.Underline)
        {
            attributes.Append(" underline=\"single\"");
        }

        if (span.FontSize is > 0)
        {
            attributes.Append(CultureInfo.InvariantCulture, $" size=\"{ToPangoUnits(span.FontSize.Value)}\"");
        }

        if (span.CharacterSpacing != 0)
        {
            attributes.Append(CultureInfo.InvariantCulture, $" letter_spacing=\"{ToPangoUnits(span.CharacterSpacing)}\"");
        }

        return attributes.ToString();
    }

    private static SpanText Describe(Span span) => new(
        span.Text ?? string.Empty,
        span.TextColor is { } color ? ToHex(color) : null,
        span.FontFamily,
        span.FontAttributes.HasFlag(FontAttributes.Bold),
        span.IsSet(Span.FontSizeProperty) ? span.FontSize : null,
        span.CharacterSpacing,
        span.FontAttributes.HasFlag(FontAttributes.Italic),
        span.TextDecorations.HasFlag(Microsoft.Maui.TextDecorations.Strikethrough),
        span.TextDecorations.HasFlag(Microsoft.Maui.TextDecorations.Underline));

    private static string ToHex(Color color) => string.Create(
        CultureInfo.InvariantCulture,
        $"#{Channel(color.Red):X2}{Channel(color.Green):X2}{Channel(color.Blue):X2}");

    private static int Channel(float value) => (int)Math.Round(value * ChannelMax, MidpointRounding.AwayFromZero);

    private static int ToPangoUnits(double pixels) => (int)Math.Round(pixels * PangoUnitsPerPixel, MidpointRounding.AwayFromZero);

    /// <summary>Pango markup is XML: the five predefined entities are escaped so text is never read as markup.</summary>
    private static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&apos;", StringComparison.Ordinal);
}
