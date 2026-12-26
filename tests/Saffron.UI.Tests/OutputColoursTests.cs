using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0044, AC-10: every colour a command prints in can be read on the terminal's ground, in every theme (WCAG AA for text: 4.5).</summary>
public sealed class OutputColoursTests
{
    public static TheoryData<string, OutputColor> Colours
    {
        get
        {
            TheoryData<string, OutputColor> all = [];
            foreach (SaffronPalette palette in SaffronPalette.All)
            {
                foreach (OutputColor colour in Enum.GetValues<OutputColor>())
                {
                    all.Add(palette.Name, colour);
                }
            }

            return all;
        }
    }

    [Theory]
    [MemberData(nameof(Colours))]
    public void Each_colour_is_a_role_that_reads_on_the_terminals_ground(string theme, OutputColor colour)
    {
        SaffronPalette palette = Themes.Find(theme)!;
        Themes.DictionaryFor(palette).TryGetValue(OutputColours.RoleOf(colour), out object value).ShouldBeTrue();

        Contrast((Color)value, palette.TermBg).ShouldBeGreaterThanOrEqualTo(4.5);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    [InlineData("flexoki-dark")]
    public void The_colours_are_told_apart_but_for_blue_and_cyan(string theme)
    {
        // flexoki-dark's accent is its cyan, and it has no blue.
        OutputColor[] six = [OutputColor.Default, OutputColor.Red, OutputColor.Green, OutputColor.Yellow, OutputColor.Magenta, OutputColor.Cyan];
        Microsoft.Maui.Controls.ResourceDictionary dictionary = Themes.DictionaryFor(Themes.Find(theme)!);

        six.Select(colour => ((Color)dictionary[OutputColours.RoleOf(colour)]).ToArgbHex()).Distinct().Count().ShouldBe(six.Length);
    }

    private static double Contrast(Color ink, Color ground)
    {
        double a = Luminance(ink), b = Luminance(ground);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(Color colour) => (0.2126 * Linear(colour.Red)) + (0.7152 * Linear(colour.Green)) + (0.0722 * Linear(colour.Blue));

    private static double Linear(float channel) => channel <= 0.04045f ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
}
