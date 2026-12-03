using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// The decisions of the correction for GTK 4.22's AT-SPI bridge, which crashes the app when an accessible text property
/// is reset after a screen reader has read the widget (found by the live drive, scripts/fidelity/check-live.sh). What it
/// does to a live widget is checked there, on real AT-SPI: answering a request while the "needs you" pill is read.
/// </summary>
public sealed class AccessibleTextResetTests
{
    [Fact]
    public void A_text_is_set_when_there_is_one()
    {
        AccessibleTextResetCrashes.ChangeFor("1 thread needs you", wasSet: false).ShouldBe(TextChange.Set);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void A_text_that_clears_after_being_set_is_set_to_empty_not_reset(string? value)
    {
        AccessibleTextResetCrashes.ChangeFor(value, wasSet: true).ShouldBe(TextChange.Clear);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_text_never_set_is_left_alone(string? value)
    {
        AccessibleTextResetCrashes.ChangeFor(value, wasSet: false).ShouldBe(TextChange.None);
    }

    [Fact]
    public void A_container_whose_description_clears_has_its_label_cleared_not_reset()
    {
        GenericContainersHaveNoAccessibleName.LabelChangeFor(inAccessibleTree: true, description: null).ShouldBe(LabelChange.Clear);
    }

    /// <summary>Without help text (GTK before 4.16) the hint joins the description, as the backend does.</summary>
    [Theory]
    [InlineData("Needs you", "Two threads", "Needs you — Two threads")]
    [InlineData("Needs you", null, "Needs you")]
    [InlineData(null, "Two threads", "Two threads")]
    [InlineData(null, null, "")]
    public void Without_help_text_the_hint_joins_the_description(string? description, string? hint, string joined)
    {
        AccessibleTextResetCrashes.JoinedDescription(description, hint).ShouldBe(joined);
    }
}
