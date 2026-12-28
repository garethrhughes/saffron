using Saffron.Contracts.Providers;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>Feature 0046, ADR 0086, point 11: what a test of a model counts for.</summary>
public sealed class CheckerStandingTests
{
    private static readonly CheckerTest Pass = new("m-1", "aaaa", WayOfCalling: 2, new DateOnly(2026, 12, 28), Passed: true);

    private static CheckerSupport Support(params CheckerTest[] tests) => new(WayOfCalling: 2, tests) { CheckedRuntimeVersions = ["1.0", "1.2"] };

    private static CheckerStanding Of(CheckerSupport support, string? model = "m-1", string instructions = "aaaa", string? runtime = "1.0") =>
        CheckerStandings.Of(support, model, instructions, runtime);

    [Fact]
    public void A_pass_counts_for_exactly_what_was_tested()
    {
        Of(Support(Pass)).ShouldBe(CheckerStanding.Passed);
        Of(Support(Pass), runtime: "1.2").ShouldBe(CheckerStanding.Passed);

        Of(Support(Pass), model: "m-1-20270101").ShouldBe(CheckerStanding.Untested);
        Of(Support(Pass), model: "M-1").ShouldBe(CheckerStanding.Untested);
        Of(Support(Pass), instructions: "bbbb").ShouldBe(CheckerStanding.Untested);
        Of(Support(Pass) with { WayOfCalling = 3 }).ShouldBe(CheckerStanding.Untested);
        Of(Support(Pass), runtime: "1.1").ShouldBe(CheckerStanding.Untested);
        Of(Support(Pass), runtime: null).ShouldBe(CheckerStanding.Untested);
        Of(Support()).ShouldBe(CheckerStanding.Untested);
    }

    /// <summary>Two names, or none: Saffron doesn't know which model gave the answer.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("m-1, m-1")]
    [InlineData("m-1, m-2")]
    public void No_name_or_more_than_one_counts_as_untested(string? model) => Of(Support(Pass), model).ShouldBe(CheckerStanding.Untested);

    [Fact]
    public void A_provider_that_drives_no_program_needs_no_version_of_one() =>
        Of(Support(Pass) with { CheckedRuntimeVersions = null }, runtime: null).ShouldBe(CheckerStanding.Passed);

    [Fact]
    public void A_failed_model_stays_failed_until_it_passes()
    {
        CheckerTest failed = Pass with { Passed = false };
        CheckerTest failedBefore = failed with { InstructionsId = "0000", On = Pass.On.AddDays(-5) };

        Of(Support(failed)).ShouldBe(CheckerStanding.Failed);
        Of(Support(failedBefore)).ShouldBe(CheckerStanding.Failed);
        Of(Support(failedBefore), runtime: "9").ShouldBe(CheckerStanding.Failed);
        Of(Support(failedBefore, Pass)).ShouldBe(CheckerStanding.Passed);
        Of(Support(Pass, failed with { On = Pass.On.AddDays(1) })).ShouldBe(CheckerStanding.Failed);
    }
}
