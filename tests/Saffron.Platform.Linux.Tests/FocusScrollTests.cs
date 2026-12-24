using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0041, AC-14: where the thread scrolls to as something in it takes the keyboard. The page is 700 high and scrolled to 1,000.</summary>
public sealed class FocusScrollTests
{
    [Theory]
    [InlineData(100, 50, 1000, "it is in view")]
    [InlineData(-20, 50, 980, "it is above")]
    [InlineData(680, 50, 1030, "it is below")]
    [InlineData(0, 700, 1000, "it is as high as the page")]
    [InlineData(330, 3600, 1330, "a long table reached from above is read from its start")]
    [InlineData(-3500, 3600, 400, "one reached from below, from its end")]
    [InlineData(-400, 3600, 1000, "one that fills the view is where the reader has it")]
    [InlineData(0, 3600, 1000, "and so is one that starts there")]
    public void The_thread_moves_no_further_than_what_has_the_keyboard_needs(double at, double size, double expected, string because) =>
        FocusScrollsPastWhatIsTall.ValueFor(1000, 700, at, size).ShouldBe(expected, because);
}
