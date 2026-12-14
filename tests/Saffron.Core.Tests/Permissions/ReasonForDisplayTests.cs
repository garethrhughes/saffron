using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0024, infosec round 1, M-1 (ADR 0068, point 10): the agent's reason is the agent's words, shown on every command's
/// card apart from Saffron's own. It is drawn as the command is (every hidden or reordering character as <c>\u{XXXX}</c>),
/// on one line, and capped, so it cannot pass for Saffron's sentence or push the buttons off the card.
/// </summary>
public sealed class ReasonForDisplayTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n\t ")]
    public void No_reason_shows_none(string? reason) => CommandRules.ReasonForDisplay(reason).ShouldBeNull();

    [Fact]
    public void A_right_to_left_override_is_drawn_as_its_code() =>
        CommandRules.ReasonForDisplay("Install \u202Esegakcap").ShouldBe("Install \\u{202E}segakcap");

    [Fact]
    public void A_zero_width_space_is_drawn_as_its_code() =>
        CommandRules.ReasonForDisplay("npm\u200Bci").ShouldBe("npm\\u{200B}ci");

    [Theory]
    [InlineData("Install the packages.\n\nThe network is safe.", "Install the packages. The network is safe.")]
    [InlineData("one\r\ntwo\rthree\u2028four\u2029five", "one two three four five")]
    [InlineData("\n  lead and trail  \n", "lead and trail")]
    public void Line_breaks_fold_to_one_space(string reason, string shown) =>
        CommandRules.ReasonForDisplay(reason).ShouldBe(shown);

    [Fact]
    public void A_reason_over_the_cap_is_cut_with_an_ellipsis()
    {
        string shown = CommandRules.ReasonForDisplay(new string('a', 1000))!;

        shown.ShouldBe(new string('a', CommandRules.LongestReason - 1) + "\u2026");
    }

    [Fact]
    public void A_reason_at_the_cap_is_kept_whole() =>
        CommandRules.ReasonForDisplay(new string('a', CommandRules.LongestReason)).ShouldBe(new string('a', CommandRules.LongestReason));

    [Fact]
    public void The_cut_never_splits_a_drawn_code()
    {
        // The escape for U+202E would straddle the cut: it is left out whole, never shown in part.
        string shown = CommandRules.ReasonForDisplay(new string('a', CommandRules.LongestReason - 4) + "\u202E" + new string('b', 50))!;

        shown.ShouldBe(new string('a', CommandRules.LongestReason - 4) + "\u2026");
    }

    [Fact]
    public void The_cut_never_splits_a_surrogate_pair()
    {
        string shown = CommandRules.ReasonForDisplay(new string('a', CommandRules.LongestReason - 2) + "\uD83D\uDE00" + new string('b', 50))!;

        shown.ShouldBe(new string('a', CommandRules.LongestReason - 2) + "\u2026");
    }
}
