namespace Saffron.UI.Design;

/// <summary>
/// One bundled static font file. <paramref name="Alias"/> is the name XAML and <see cref="TextStyles"/> use;
/// <paramref name="Family"/> and <paramref name="Weight"/> are what the file itself declares, which a text
/// engine that does not know MAUI aliases needs.
/// </summary>
public sealed record FontFace(string Alias, string FileName, string Family, int Weight);

/// <summary>
/// Geist and Geist Mono as static TTF instances, one alias per weight (proposal 0001, section 5). These are
/// the weights the frames load. No font is fetched at run time.
/// </summary>
public static class Fonts
{
    public const string Geist400 = "Geist400";
    public const string Geist500 = "Geist500";
    public const string Geist600 = "Geist600";
    public const string Geist700 = "Geist700";
    public const string GeistMono400 = "GeistMono400";
    public const string GeistMono500 = "GeistMono500";
    public const string GeistMono600 = "GeistMono600";

    /// <summary>
    /// The fonts' own line height in em: (hhea ascender 1005 + descender 295) / 1000 units per em, the same
    /// for Geist and Geist Mono. A text engine whose line-height factor multiplies this, not the font size,
    /// needs it to reproduce a CSS line box.
    /// </summary>
    public const double NaturalLineHeightEm = 1.3;

    public const int BoldWeight = 700;

    private const string SansFamily = "Geist";
    private const string MonoFamily = "Geist Mono";

    public static IReadOnlyList<FontFace> All { get; } =
    [
        new(Geist400, "Geist-Regular.ttf", SansFamily, 400),
        new(Geist500, "Geist-Medium.ttf", SansFamily, 500),
        new(Geist600, "Geist-SemiBold.ttf", SansFamily, 600),
        new(Geist700, "Geist-Bold.ttf", SansFamily, BoldWeight),
        new(GeistMono400, "GeistMono-Regular.ttf", MonoFamily, 400),
        new(GeistMono500, "GeistMono-Medium.ttf", MonoFamily, 500),
        new(GeistMono600, "GeistMono-SemiBold.ttf", MonoFamily, 600),
    ];

    public static FontFace Face(string alias) =>
        All.FirstOrDefault(face => face.Alias == alias) ?? throw new ArgumentException($"No bundled font is registered as '{alias}'.", nameof(alias));
}
