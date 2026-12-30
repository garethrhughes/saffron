using System.Reflection;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>Feature 0046, AC-19: every way a request can end has a code of its own, and the card has words for each that comes to the user from the checker.</summary>
public sealed class CheckerOutcomesTests
{
    /// <summary>These say nothing on a card: there is none, or the checker had no part in it.</summary>
    private static readonly string[] Silent =
        [CheckerOutcomes.Allowed, CheckerOutcomes.Refused, CheckerOutcomes.SwitchedOff, CheckerOutcomes.Changed, CheckerOutcomes.Stopped, CheckerOutcomes.GaveUp,
            CheckerOutcomes.ConnectionCall, CheckerOutcomes.SeveralProjects, CheckerOutcomes.NotLookedTo];

    private static List<string> Codes => [.. typeof(CheckerOutcomes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(code => (string)code.GetRawConstantValue()!)];

    [Fact]
    public void Every_code_is_its_own_and_plain()
    {
        List<string> all = [.. Codes, .. Enum.GetValues<UserAskReason>().Select(CheckerOutcomes.Of)];

        all.ShouldBeUnique();
        all.ShouldAllBe(code => code.All(character => char.IsAsciiLetterLower(character) || character == '_'));
    }

    [Fact]
    public void Each_that_the_checker_had_a_part_in_says_why_the_user_is_asked()
    {
        Codes.Where(code => CheckerOutcomes.CardReason(code) is null).ShouldBe(Silent, ignoreOrder: true);
        Codes.Select(CheckerOutcomes.CardReason).OfType<CheckerCardReason>().Distinct().ShouldBe(Enum.GetValues<CheckerCardReason>(), ignoreOrder: true);
        Enum.GetValues<UserAskReason>().ShouldAllBe(reason => CheckerOutcomes.CardReason(CheckerOutcomes.Of(reason)) == null);
    }
}
