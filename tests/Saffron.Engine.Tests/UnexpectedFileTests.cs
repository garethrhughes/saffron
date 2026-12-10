using System.Text.Json;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0017 (ADR 0060): a preflight whose only failure is files its run added is Unexpected file, naming them, not
/// Blocked; "Use this version anyway" there is recorded for the pin and the exact set of files shown, waives only that,
/// and a new pin, another set or any other failure clears it.
/// </summary>
public sealed class UnexpectedFileTests : IAsyncDisposable
{
    private const string StrayPath = "repo/new-cache.json";

    private static readonly ProviderId Fake = new("fake");

    private static readonly PreflightStrayFiles StraySet = PreflightStrayFiles.Of([StrayPath]);

    private static readonly PreflightResult Stray = new(Passed: false, FakeProvider.UnexpectedFileCode, WorktreeIsolationChecked: true, StraySet);

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeProvider Provider => _fixture.Provider;

    private static PreflightResult StrayOf(params string[] paths) => Stray with { Stray = PreflightStrayFiles.Of(paths) };

    /// <summary>AC-3: the card says Unexpected file, names the file and its set, offers Use this version anyway; no turn runs.</summary>
    [Fact]
    public async Task A_stray_file_is_unexpected_file_naming_it_not_blocked()
    {
        Provider.PreflightResult = Stray;

        await _fixture.StartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.ProblemCode, card.CanAllowUntested, card.UnexpectedFile, card.UnexpectedFileMore, card.UnexpectedFileSet)
            .ShouldBe((RuntimeTrust.UnexpectedFile, FakeProvider.UnexpectedFileCode, true, StrayPath, 0, StraySet.Fingerprint));
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
        Provider.Requests.ShouldBeEmpty();
    }

    /// <summary>D-10: with several files the card names the first in ordinal order and counts the rest.</summary>
    [Fact]
    public async Task With_several_stray_files_the_card_names_the_first_and_counts_the_rest()
    {
        Provider.PreflightResult = StrayOf("repo/c", "repo/a", "repo/b");

        await _fixture.StartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.UnexpectedFile, card.UnexpectedFileMore).ShouldBe(("repo/a", 2));
    }

    /// <summary>A stray-file code with no files named shows Unexpected file but offers nothing to allow: there is no set to tie it to.</summary>
    [Fact]
    public async Task A_stray_file_code_with_no_files_named_cannot_be_allowed()
    {
        Provider.PreflightResult = Stray with { Stray = null };

        await _fixture.StartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.CanAllowUntested, card.UnexpectedFileSet).ShouldBe((RuntimeTrust.UnexpectedFile, false, (string?)null));
    }

    /// <summary>AC-4: an adapter's blocking code is still Blocked, with no allowance and no file named.</summary>
    [Fact]
    public async Task A_blocking_code_is_still_blocked_with_no_file_named()
    {
        Provider.PreflightResult = new PreflightResult(Passed: false, FakeProvider.BlockingPreflightCode);

        await _fixture.StartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.CanAllowUntested, card.UnexpectedFile).ShouldBe((RuntimeTrust.Blocked, false, (string?)null));
    }

    /// <summary>AC-5: allowed, the pin is trusted and turns run it; the allowance is the set shown, apart from the untested one.</summary>
    [Fact]
    public async Task Use_this_version_anyway_on_an_unexpected_file_trusts_that_pin()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();

        await AllowShownAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.CanAllowUntested, card.UnexpectedFile).ShouldBe((RuntimeTrust.Trusted, false, (string?)null));
        RuntimeSetting stored = StoredSetting();
        (stored.AllowedStray, stored.UntestedAllowed).ShouldBe((StraySet.Fingerprint, false));
        await _fixture.RunThreadAsync();
        Provider.Requests.ShouldHaveSingleItem().Runtime.ShouldBe(FakeProvider.Pin());
        Provider.Requests[0].RuntimeUntestedAllowed.ShouldBeFalse();
    }

    /// <summary>D-11, D-16: an allowance for a set the engine no longer has allows nothing.</summary>
    [Fact]
    public async Task Allowing_a_set_that_is_not_the_one_on_record_allows_nothing()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();

        await _fixture.Engine.Providers.AllowUnexpectedFileAsync(Fake, PreflightStrayFiles.Of(["repo/other"]).Fingerprint, Token);

        StoredSetting().AllowedStray.ShouldBeNull();
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.UnexpectedFile);
    }

    /// <summary>AC-5, D-11: with the allowance, a later preflight of that pin with the same set passes.</summary>
    [Fact]
    public async Task With_the_allowance_the_same_set_later_passes()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();
        await AllowShownAsync();

        await RerunPreflightAsync(contract: 3);

        Provider.Preflights.Count.ShouldBe(2);
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Trusted);
        await _fixture.RunThreadAsync("Under the new contract");
    }

    /// <summary>D-11, D-12: with the allowance, another set goes back to Unexpected file, naming the new set, and needs a new click.</summary>
    [Fact]
    public async Task With_the_allowance_another_set_needs_a_new_click()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();
        await AllowShownAsync();

        Provider.PreflightResult = StrayOf(StrayPath, "repo/other.tmp");
        await RerunPreflightAsync(contract: 3);

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.UnexpectedFile, card.UnexpectedFileMore).ShouldBe((RuntimeTrust.UnexpectedFile, StrayPath, 1));
        StoredSetting().AllowedStray.ShouldBeNull();

        // Going back to the first set does not bring the old allowance back.
        Provider.PreflightResult = Stray;
        await RerunPreflightAsync(contract: 4);
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.UnexpectedFile);
    }

    /// <summary>AC-5, infosec L-1: a load signal blocks, and clears the allowance, so a later stray file needs a new click.</summary>
    [Fact]
    public async Task With_the_allowance_a_load_signal_blocks_and_clears_it()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();
        await AllowShownAsync();

        Provider.PreflightResult = new PreflightResult(Passed: false, FakeProvider.BlockingPreflightCode);
        await RerunPreflightAsync(contract: 3);
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Blocked);
        StoredSetting().AllowedStray.ShouldBeNull();

        Provider.PreflightResult = Stray;
        await RerunPreflightAsync(contract: 4);
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.UnexpectedFile);
    }

    /// <summary>D-12, reviewer Minor 1: a pass clears the allowance too, so the same set after it needs a new click.</summary>
    [Fact]
    public async Task A_pass_clears_the_allowance()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();
        await AllowShownAsync();

        Provider.PreflightResult = new PreflightResult(Passed: true, Code: null, WorktreeIsolationChecked: true);
        await RerunPreflightAsync(contract: 3);
        StoredSetting().AllowedStray.ShouldBeNull();

        Provider.PreflightResult = Stray;
        await RerunPreflightAsync(contract: 4);

        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.UnexpectedFile);
        StoredSetting().AllowedStray.ShouldBeNull();
    }

    /// <summary>Reviewer suggestion: a stored allowance for another set than the one on record (as if edited by hand) trusts nothing.</summary>
    [Fact]
    public async Task A_stored_allowance_for_another_set_trusts_nothing_after_a_restart()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();
        await AllowShownAsync();
        await _fixture.CloseAsync();

        string other = PreflightStrayFiles.Of(["repo/other"]).Fingerprint;
        _fixture.Execute($"UPDATE setting SET value_json = json_set(value_json, '$.allowed_stray', '{other}') WHERE key = 'provider.fake.runtime'");
        await _fixture.StartAsync();

        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.UnexpectedFile);
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
    }

    /// <summary>D-20: a blocking check that named files shows Blocked naming the first and counting the rest, with nothing to allow; it survives a restart.</summary>
    [Fact]
    public async Task A_blocking_check_that_named_files_shows_them_with_nothing_to_allow()
    {
        Provider.PreflightResult = new PreflightResult(Passed: false, FakeProvider.BlockingPreflightCode, Stray: PreflightStrayFiles.Of(["repo/.env", "repo/.git"]));
        await _fixture.StartAsync();
        await _fixture.RestartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.CanAllowUntested, card.UnexpectedFile, card.UnexpectedFileMore, card.UnexpectedFileSet)
            .ShouldBe((RuntimeTrust.Blocked, false, "repo/.env", 1, (string?)null));
        Provider.Preflights.Count.ShouldBe(1);
    }

    /// <summary>AC-5, infosec L-1: any other failure still fails the check and clears the allowance.</summary>
    [Fact]
    public async Task With_the_allowance_another_failure_still_fails_and_clears_it()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();
        await AllowShownAsync();

        Provider.PreflightResult = new PreflightResult(Passed: false, "init_tools");
        await RerunPreflightAsync(contract: 3);

        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.PreflightFailed);
        StoredSetting().AllowedStray.ShouldBeNull();
    }

    /// <summary>Reviewer Minor: a code the adapter calls blocking is never waived, even one it also calls an unexpected file.</summary>
    [Fact]
    public async Task A_code_the_adapter_also_calls_blocking_is_never_waived()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();
        await AllowShownAsync();

        Provider.UnexpectedFileBlocks = true;
        await _fixture.RestartAsync();

        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Blocked);
        (await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token)).ShouldBe(new ThreadRefused(SendBlock.RuntimeNotTrusted));
    }

    /// <summary>Allowing is refused in any state but Unexpected file.</summary>
    [Fact]
    public async Task Allowing_an_unexpected_file_is_refused_in_another_state()
    {
        Provider.PreflightResult = new PreflightResult(Passed: false, FakeProvider.BlockingPreflightCode);
        await _fixture.StartAsync();

        await _fixture.Engine.Providers.AllowUnexpectedFileAsync(Fake, StraySet.Fingerprint, Token);

        StoredSetting().AllowedStray.ShouldBeNull();
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Blocked);
    }

    public static TheoryData<string, ulong> NewPins => new()
    {
        { "1.0.1", 4242 },
        { FakeProvider.TestedVersion, 9999 },
    };

    /// <summary>AC-6: another version, or the same version in a changed file, starts without the allowance.</summary>
    [Theory]
    [MemberData(nameof(NewPins))]
    public async Task A_new_pin_starts_without_the_allowance(string version, ulong inode)
    {
        Provider.PreflightResult = Stray;
        Provider.TestedVersions.Add("1.0.1");
        await _fixture.StartAsync();
        await AllowShownAsync();

        Provider.Resolution = FakeProvider.Resolved(FakeProvider.Pin(version: version, inode: inode));
        await _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, Token);

        StoredSetting().AllowedStray.ShouldBeNull();
        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.UnexpectedFile).ShouldBe((RuntimeTrust.UnexpectedFile, StrayPath));
    }

    /// <summary>ADR 0060, point 3: an untested pin with a stray file needs both allowances, each its own.</summary>
    [Fact]
    public async Task An_untested_pin_with_a_stray_file_needs_both_allowances()
    {
        RuntimePin untested = FakeProvider.Pin(version: "9.9.9");
        Provider.Resolution = FakeProvider.Resolved(untested);
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();

        await _fixture.Engine.Providers.AllowUnexpectedFileAsync(Fake, StraySet.Fingerprint, Token);
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Untested);

        await _fixture.Engine.Providers.AllowUntestedRuntimeAsync(Fake, Token);
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.UnexpectedFile);

        await AllowShownAsync();
        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Trusted);
        await _fixture.RunThreadAsync();
        Provider.Requests.ShouldHaveSingleItem().RuntimeUntestedAllowed.ShouldBeTrue();
        (StoredSetting().UntestedAllowed, StoredSetting().AllowedStray).ShouldBe((true, StraySet.Fingerprint));
    }

    /// <summary>AC-7: the stored outcome keeps the set; after a restart the card shows the same state, file and count.</summary>
    [Fact]
    public async Task After_a_restart_the_card_shows_the_same_state_and_files()
    {
        PreflightResult three = StrayOf(StrayPath, "repo/x", "repo/y");
        Provider.PreflightResult = three;
        await _fixture.StartAsync();
        StoredSetting().PreflightStray.ShouldBe(three.Stray);

        await _fixture.RestartAsync();

        RuntimeCard card = (await CardAsync()).Runtime!;
        (card.Trust, card.UnexpectedFile, card.UnexpectedFileMore, card.UnexpectedFileSet)
            .ShouldBe((RuntimeTrust.UnexpectedFile, StrayPath, 2, three.Stray!.Fingerprint));
        Provider.Preflights.Count.ShouldBe(1);
    }

    /// <summary>AC-7: the allowance survives a restart too.</summary>
    [Fact]
    public async Task After_a_restart_the_allowance_still_holds()
    {
        Provider.PreflightResult = Stray;
        await _fixture.StartAsync();
        await AllowShownAsync();

        await _fixture.RestartAsync();

        (await CardAsync()).Runtime!.Trust.ShouldBe(RuntimeTrust.Trusted);
        await _fixture.RunThreadAsync();
        Provider.Preflights.Count.ShouldBe(1);
    }

    /// <summary>AC-8: a control or bidirectional character in the path is drawn visibly.</summary>
    [Fact]
    public async Task Hidden_characters_in_the_path_are_drawn_visibly()
    {
        Provider.PreflightResult = StrayOf("repo/evil\u202Etxt.md\n");

        await _fixture.StartAsync();

        (await CardAsync()).Runtime!.UnexpectedFile.ShouldBe("repo/evil\uFFFDtxt.md\uFFFD");
    }

    /// <summary>AC-8, infosec L-3: a long path is cut in its middle, keeping its first folder and its file's name.</summary>
    [Fact]
    public async Task A_long_path_is_cut_in_its_middle()
    {
        Provider.PreflightResult = StrayOf("repo/" + new string('a', 300) + "/end.txt");

        await _fixture.StartAsync();

        string shown = (await CardAsync()).Runtime!.UnexpectedFile!;
        shown.Length.ShouldBe(120);
        shown.ShouldStartWith("repo/aaa");
        shown.ShouldContain("\u2026");
        shown.ShouldEndWith("aaa/end.txt");
    }

    /// <summary>"Use this version anyway" as the card hands it: the set the card showed.</summary>
    private async Task AllowShownAsync() =>
        await _fixture.Engine.Providers.AllowUnexpectedFileAsync(Fake, (await CardAsync()).Runtime!.UnexpectedFileSet!, Token);

    /// <summary>A new spawn contract makes the stored result not count: the next send runs the preflight again for the same pin.</summary>
    private async Task RerunPreflightAsync(int contract)
    {
        int before = Provider.Preflights.Count;
        Provider.RuntimeContractVersion = contract;
        await _fixture.RestartAsync();
        await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), "Hello", Token);
        Provider.Preflights.Count.ShouldBe(before + 1);
    }

    private RuntimeSetting StoredSetting() =>
        JsonSerializer.Deserialize(_fixture.Column("SELECT value_json FROM setting WHERE key = 'provider.fake.runtime'").Single(), EventJson.Default.RuntimeSetting)!;

    private async Task<ProviderCard> CardAsync() =>
        (await TurnTests.FirstAsync(_fixture.Engine.Providers.ObserveAsync(CancellationToken.None))).ShouldHaveSingleItem();
}
