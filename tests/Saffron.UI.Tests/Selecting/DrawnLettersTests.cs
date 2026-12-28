using Saffron.UI.Selecting;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>AC-18: what a text in Geist is reckoned to need is never less than it is drawn with, or its label cuts again and draws what isn't copied.</summary>
public sealed class DrawnLettersTests
{
    private const double FontSize = 100;

    /// <summary>The widths are those that Pango drew with the fonts of Ubuntu 26.04, in ems; the widest there are.</summary>
    [Theory]
    [InlineData("\uFDFD", 7.22)]
    [InlineData("\uFDFA", 2.4)]
    [InlineData("\u2E3B", 2.84)]
    [InlineData("\U0001242B", 4.64)]
    [InlineData("\U00011310", 2.77)]
    [InlineData("\u0BCC", 2.53)]
    [InlineData("\u0B94", 2.05)]
    [InlineData("\u23DF", 1.71)]
    [InlineData("\u01C4", 1.29)]
    [InlineData("\u1FAB", 1.34)]
    public void A_wide_letter_is_given_its_room(string letter, double ems) =>
        DrawnLetters.WidthOf(letter, FontSize).ShouldBeGreaterThanOrEqualTo(ems * FontSize);

    /// <summary>Whether a font has one picture for a sequence isn't known here: without it each part is drawn.</summary>
    [Theory]
    [InlineData("\U0001F468\u200D\U0001F41F\u200D\U0001F467", 3)]
    [InlineData("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466", 4)]
    [InlineData("\U0001F44D\U0001F3FD", 2)]
    [InlineData("\U0001F1EC\U0001F1E7", 2)]
    public void A_sequence_is_given_the_room_of_its_parts(string sequence, int parts) =>
        DrawnLetters.WidthOf(sequence, FontSize).ShouldBeGreaterThanOrEqualTo(parts * 1.25 * FontSize);

    /// <summary>An accent has no room of its own, or a text would be cut far sooner than it must.</summary>
    [Fact]
    public void An_accent_takes_no_room_of_its_own() =>
        DrawnLetters.WidthOf("e\u0301", FontSize).ShouldBe(DrawnLetters.WidthOf("e", FontSize));
}
