using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>Feature 0046, AC-20: which program the live run may use. Nothing is started here.</summary>
public sealed class LiveRuntimeTests
{
    private static readonly RuntimePin Pin = new("/usr/bin/small", "/opt/versions/9.9.8", 1, 2, 3, 4, "9.9.9", 5, 6, "ab12");
    private static readonly PreflightResult Passed = new(true, null, WorktreeIsolationChecked: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<string?> RefusalAsync(bool tested, string? accepted, PreflightResult? preflight = null) =>
        LiveRuntime.RefusalAsync(Pin, tested, accepted, (_, _) => Task.FromResult(preflight ?? Passed), Token);

    [Fact]
    public async Task A_tested_version_needs_nothing_more()
    {
        (await LiveRuntime.RefusalAsync(Pin, true, null, (_, _) => throw new InvalidOperationException(), Token)).ShouldBeNull();
    }

    [Fact]
    public async Task An_untested_version_runs_when_a_person_named_it_and_its_preflight_passed_whole()
    {
        RuntimePin? checkedPin = null;

        string? refusal = await LiveRuntime.RefusalAsync(Pin, false, "9.9.9", (pin, _) =>
        {
            checkedPin = pin;
            return Task.FromResult(Passed);
        }, Token);

        refusal.ShouldBeNull();
        checkedPin.ShouldBeSameAs(Pin);
    }

    /// <summary>The version the program gives itself, exactly: 9.9.8 is what its file is called.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("9.9.8")]
    [InlineData("9.9")]
    [InlineData("9.9.9 ")]
    [InlineData("v9.9.9")]
    public async Task Any_other_name_is_refused_with_no_preflight(string? accepted)
    {
        string? refusal = await LiveRuntime.RefusalAsync(Pin, false, accepted, (_, _) => throw new InvalidOperationException(), Token);

        refusal.ShouldNotBeNull().ShouldContain("9.9.9 is not a tested version");
        refusal.ShouldContain("SAFFRON_LIVE_ACCEPT_VERSION=9.9.9");
    }

    [Fact]
    public async Task Every_other_result_of_the_preflight_is_refused()
    {
        PreflightResult[] results =
        [
            new(false, "preflight_timeout"),
            new(false, "preflight_isolation_hook", true),
            new(false, "preflight_isolation_wrote_files", true, PreflightStrayFiles.Of(["a.txt"])),
            new(true, "odd", true),
            new(true, null, WorktreeIsolationChecked: false),
            new(true, null, true, PreflightStrayFiles.Of(["a.txt"])),
        ];
        foreach (PreflightResult result in results)
        {
            (await RefusalAsync(false, "9.9.9", result)).ShouldNotBeNull(result.ToString()).ShouldContain("preflight");
        }
    }

    /// <summary>What a person agreed to is what is asked: the second look must find the same file.</summary>
    [Fact]
    public void The_program_of_the_plan_is_the_program_of_the_run()
    {
        LiveRuntime.IsSame(Pin, "ab12").ShouldBeTrue();
        LiveRuntime.IsSame(Pin, "ab13").ShouldBeFalse();
        LiveRuntime.IsSame(Pin, string.Empty).ShouldBeFalse();
        LiveRuntime.IsSame(Pin with { Sha256 = null }, string.Empty).ShouldBeFalse();
    }
}
