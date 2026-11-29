using Microsoft.Maui.Controls;

namespace Spike.UI;

/// <summary>
/// Named text styles holding family alias, size, CSS line height and tracking exactly as drawn in the frame.
/// The "corrected" branch is the one place platform text corrections live (plan section 5).
/// </summary>
public static class TextStyles
{
    /// <summary>Geist and Geist Mono: (hhea ascender 1005 + descender 295) / 1000 units per em.</summary>
    public const double NaturalLineHeightEm = 1.3;

    public sealed record Spec(string Key, string Family, double Size, double CssLineHeight, double TrackingEm = 0, bool Bold = false);

    public static readonly Spec[] All =
    [
        new("Text.Body", "Geist400", 13, 1.45),
        new("Text.BodyMedium", "Geist500", 13, 1.45),
        new("Text.BodySemi", "Geist600", 13, 1.45),
        new("Text.PanelTitle", "Geist600", 12, 1.45, 0.07),
        new("Text.Eyebrow", "Geist700", 10, 1.45, 0.08, Bold: true),
        new("Text.Caption", "Geist400", 12, 1.45),
        new("Text.Mono11", "GeistMono400", 11, 1.45),
        new("Text.Mono12", "GeistMono400", 12, 1.45),
        new("Text.Kbd", "GeistMono400", 11, 1.0),
        new("Text.Title", "Geist600", 17, 1.3),
        new("Text.Avatar", "Geist600", 11, 1.45),
    ];

    public static void AddTo(ResourceDictionary resources)
    {
        foreach (var spec in All)
            resources[spec.Key] = Build(spec);
    }

    public static Style Build(Spec spec)
    {
        var style = new Style(typeof(Label));
        style.Setters.Add(new Setter { Property = Label.FontFamilyProperty, Value = spec.Family });
        style.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = spec.Size });
        style.Setters.Add(new Setter { Property = Label.TextColorProperty, Value = Palette.Get("text-primary") });
        if (spec.TrackingEm > 0)
            style.Setters.Add(new Setter { Property = Label.CharacterSpacingProperty, Value = spec.TrackingEm * spec.Size });

        if (!SpikeOptions.Corrected)
        {
            // Naive: hand MAUI the CSS number and nothing else.
            style.Setters.Add(new Setter { Property = Label.LineHeightProperty, Value = spec.CssLineHeight });
            return style;
        }

        // Corrected (GTK4/Pango):
        // 1. Pango's line-height factor multiplies the font's own line height (1.3 em for Geist), not the font size.
        // 2. GTK reports integer label heights, so the CSS line box (size x line-height) is requested explicitly.
        // 3. A static "Geist-Bold.ttf" has family name "Geist", so the alias resolves to Regular unless weight 700 is asked for.
        style.Setters.Add(new Setter { Property = Label.LineHeightProperty, Value = spec.CssLineHeight / NaturalLineHeightEm });
        style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = spec.Size * spec.CssLineHeight });
        style.Setters.Add(new Setter { Property = Label.VerticalTextAlignmentProperty, Value = TextAlignment.Center });
        if (spec.Bold)
            style.Setters.Add(new Setter { Property = Label.FontAttributesProperty, Value = FontAttributes.Bold });
        return style;
    }
}
