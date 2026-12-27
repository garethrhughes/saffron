using Microsoft.Maui.Graphics;
using Saffron.UI.Design;

namespace Saffron.UI.Terminal;

/// <summary>
/// The colour role of each of a shell's 16 colours (feature 0045, AC-9): as a command's in feature 0044, and what a command's lines have no use for. Black and white are the two inks that
/// can be read on the terminal's ground; bright black, which programs write quiet words in, is the frame's quiet ink, where a command's lines have none, and bright white the title's. The other
/// bright ones are 80% of the plain over the title ink (DQ-401). As a ground black is the terminal's own.
/// </summary>
public static class ShellInk
{
    private const int Black = 0;
    private const int BrightBlack = 8;
    private const int Bright = 8;
    private const int BrightWhite = 15;

    public const string Foreground = "Color.TextPrimary";
    public const string Background = "Color.TermBg";
    public const string Cursor = "Color.TitleInk";
    public const string Selection = "Color.SelectionBg";
    public const string SelectedText = "Color.TitleInk";
    public const string ScrollThumb = "Color.ScrollThumb";

    private static readonly string[] Six = ["Color.TermDanger", "Color.Ok", "Color.Warn", "Color.Accent", "Color.Tag3", "Color.Tag1"];

    /// <summary>The role of colour <paramref name="index"/> (0 to 15) as the ink of a text.</summary>
    public static string InkOf(int index) => index == BrightBlack ? "Color.TextSecondary" : Of(index, Foreground);

    /// <summary>The role of colour <paramref name="index"/> (0 to 15) as the ground under a text.</summary>
    public static string GroundOf(int index) => index == Black ? Background : index == BrightBlack ? "Color.SurfaceRaised" : Of(index, Foreground);

    private static string Of(int index, string plain)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Bright * 2);
        int hue = index % Bright;
        return hue >= 1 && hue <= Six.Length ? (index > Bright ? Six[hue - 1] + "Bright" : Six[hue - 1]) : index == BrightWhite ? "Color.TitleInk" : plain;
    }

    /// <summary>Every role a shell is drawn in, once.</summary>
    public static IReadOnlyList<string> Roles { get; } =
    [
        .. Enumerable.Range(0, Bright * 2).SelectMany(index => new[] { InkOf(index), GroundOf(index) })
            .Concat([Foreground, Background, Cursor, Selection, SelectedText, ScrollThumb]).Distinct(),
    ];
}

/// <summary>What a shell is drawn with: the theme's colours as <c>0xRRGGBB</c>, and the frame's sizes and font.</summary>
/// <param name="Inks">The 16 as inks.</param>
/// <param name="Grounds">The 16 as grounds.</param>
/// <param name="Selection">The selection's ground, already laid over the terminal's.</param>
/// <param name="ScrollThumb">Laid over the terminal's ground too.</param>
public sealed record ShellLook(IReadOnlyList<int> Inks, IReadOnlyList<int> Grounds, int Foreground, int Background, int Cursor, int Selection, int SelectedText, int ScrollThumb)
{
    private const float MostOfChannel = 255;

    /// <summary>The look in the theme that <paramref name="colourOf"/> knows; null while a colour is missing, when nothing must be drawn in a wrong one.</summary>
    public static ShellLook? From(Func<string, Color?> colourOf)
    {
        ArgumentNullException.ThrowIfNull(colourOf);
        if (ShellInk.Roles.Any(role => colourOf(role) is null))
        {
            return null;
        }

        Color ground = colourOf(ShellInk.Background)!;
        return new ShellLook(
            [.. Enumerable.Range(0, 16).Select(index => Rgb(ShellInk.InkOf(index)))],
            [.. Enumerable.Range(0, 16).Select(index => Rgb(ShellInk.GroundOf(index)))],
            Rgb(ShellInk.Foreground), Rgb(ShellInk.Background), Rgb(ShellInk.Cursor), Rgb(ShellInk.Selection), Rgb(ShellInk.SelectedText), Rgb(ShellInk.ScrollThumb));

        int Rgb(string role)
        {
            Color colour = colourOf(role)!;
            return (Channel(colour.Red, ground.Red, colour.Alpha) << 16) | (Channel(colour.Green, ground.Green, colour.Alpha) << 8) | Channel(colour.Blue, ground.Blue, colour.Alpha);
        }
    }

    private static int Channel(float over, float under, float alpha) => (int)MathF.Round(((over * alpha) + (under * (1 - alpha))) * MostOfChannel);
}
