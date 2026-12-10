using Saffron.Contracts.Fakes;
using Saffron.Contracts.Providers;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The Providers card's program row (feature 0002, section 2.6, DQ-29). AC-2, AC-3 and AC-4's view-model parts.</summary>
public sealed class ProviderRuntimeRowTests
{
    private const string Found = "~/.local/bin/claude";
    private const string Target = "~/.local/share/claude/versions/2.1.332";
    private const string TestedVersion = "2.1.330";
    private const string ProjectFiles = "Claude files (CLAUDE.md, settings, hooks)";
    private const string ShownSet = "the-set-the-card-showed";

    private static ProviderCardViewModel Card(
        RuntimeTrust trust, string? resolved = Target, bool canAllow = false, bool tested = true, RuntimeState state = RuntimeState.Found, string? found = Found, string? unexpectedFile = null,
        int more = 0) =>
        Card(out _, trust, resolved, canAllow, tested, state, found, unexpectedFile, more);

    private static ProviderCardViewModel Card(
        out FakeWorld world, RuntimeTrust trust, string? resolved = Target, bool canAllow = false, bool tested = true, RuntimeState state = RuntimeState.Found,
        string? found = Found, string? unexpectedFile = null, int more = 0)
    {
        world = Fixtures.Create(Fixtures.Providers)!;
        ProviderCard card = world.Providers.Cards[0] with
        {
            Runtime = new RuntimeCard(
                "Claude Code", state, state == RuntimeState.Found ? "2.1.332" : null, tested, found, resolved, trust, ProblemCode: null, CanAllowUntested: canAllow,
                TestedVersion: TestedVersion, ProjectFiles: ProjectFiles, UnexpectedFile: unexpectedFile,
                UnexpectedFileMore: more, UnexpectedFileSet: unexpectedFile is null ? null : ShownSet),
        };
        return new ProviderCardViewModel(world.Providers, card);
    }

    /// <summary>Feature 0017, D-20: a Blocked check that named files says which, not that the project's files would load.</summary>
    [Theory]
    [InlineData(0, "In its test run this version changed or added files Saffron doesn't allow: \"repo/.env\". Install a different version, then Check again.")]
    [InlineData(2, "In its test run this version changed or added files Saffron doesn't allow: \"repo/.env\" and 2 more. Install a different version, then Check again.")]
    public void A_blocked_check_that_named_files_names_the_first(int more, string sentence)
    {
        ProviderCardViewModel card = Card(RuntimeTrust.Blocked, unexpectedFile: "repo/.env", more: more);

        (card.RuntimeStatusText, card.RuntimeSentence, card.ShowsAllowUnexpectedFile, card.ShowsAllowUntested).ShouldBe(("Blocked", sentence, false, false));
    }

    [Fact]
    public void A_trusted_program_is_ready_with_its_name_version_and_paths()
    {
        ProviderCardViewModel card = Card(RuntimeTrust.Trusted);

        card.RuntimeName.ShouldBe("Claude Code");
        card.RuntimeVersion.ShouldBe("2.1.332");
        card.RuntimeStatusText.ShouldBe("Ready");
        card.IsRuntimeReady.ShouldBeTrue();
        card.RuntimeMark.ShouldBe(StatusMarkKind.Done);
        card.RuntimePaths.ShouldBe("~/.local/bin/claude → ~/.local/share/claude/versions/2.1.332");
        card.ShowsRuntimeProblem.ShouldBeFalse();
        card.ShowsAllowUntested.ShouldBeFalse();
    }

    [Fact]
    public void When_the_found_path_is_the_file_started_only_it_is_shown()
    {
        Card(RuntimeTrust.Trusted, resolved: null).RuntimePaths.ShouldBe(Found);
        Card(RuntimeTrust.Trusted, resolved: Found).RuntimePaths.ShouldBe(Found);
    }

    [Fact]
    public void With_no_path_found_the_path_line_is_empty()
    {
        ProviderCardViewModel card = Card(RuntimeTrust.NotChecked, resolved: null, found: null);

        card.RuntimePaths.ShouldBe(string.Empty);
        card.HasRuntimePaths.ShouldBeFalse();
    }

    [Theory]
    [InlineData(RuntimeTrust.NotChecked, "Not checked", "Saffron hasn't checked this version yet.")]
    [InlineData(RuntimeTrust.Changed, "Changed", "The Claude Code file changed after Saffron checked it. Check again to look at it afresh.")]
    [InlineData(RuntimeTrust.Unsafe, "Not safe to run", "Another account can change this file, so Saffron won't run it. Fix its permissions, then Check again.")]
    [InlineData(RuntimeTrust.Script, "Not safe to run", "This Claude Code is a script, not a program, so Saffron won't run it.")]
    [InlineData(RuntimeTrust.NoVersion, "Not safe to run", "This Claude Code didn't answer with its version, so Saffron won't run it.")]
    [InlineData(RuntimeTrust.Untested, "Not a tested version", "Saffron was tested with 2.1.330. A newer version can change how it runs tools, so Saffron won't run it until you say so.")]
    [InlineData(RuntimeTrust.PreflightFailed, "Check failed", "Saffron couldn't finish checking this version. Check again.")]
    [InlineData(RuntimeTrust.UnsupportedPlatform, "Not supported here", "Claude Code can't be used on this operating system yet.")]
    [InlineData(RuntimeTrust.Blocked, "Blocked", "This version would load a project's Claude files (CLAUDE.md, settings, hooks), so Saffron won't run it. Install a different version, then Check again.")]
    public void Every_state_but_trusted_shows_a_cross_its_status_and_one_sentence(RuntimeTrust trust, string status, string sentence)
    {
        ProviderCardViewModel card = Card(trust);

        card.IsRuntimeReady.ShouldBeFalse();
        card.RuntimeMark.ShouldBe(StatusMarkKind.Stopped);
        card.RuntimeStatusText.ShouldBe(status);
        card.ShowsRuntimeProblem.ShouldBeTrue();
        card.RuntimeSentence.ShouldBe(sentence);
    }

    /// <summary>
    /// The engine's real shape for a refusal at resolve time (ProviderSettingsService.RuntimeCardOf): nothing is
    /// pinned, so the state is Unusable, and the trust says why. The row must say why, not "Can't be run".
    /// </summary>
    [Theory]
    [InlineData(RuntimeTrust.Unsafe, "Not safe to run", "Another account can change this file, so Saffron won't run it. Fix its permissions, then Check again.")]
    [InlineData(RuntimeTrust.Script, "Not safe to run", "This Claude Code is a script, not a program, so Saffron won't run it.")]
    [InlineData(RuntimeTrust.NoVersion, "Not safe to run", "This Claude Code didn't answer with its version, so Saffron won't run it.")]
    [InlineData(RuntimeTrust.UnsupportedPlatform, "Not supported here", "Claude Code can't be used on this operating system yet.")]
    public void A_program_refused_when_it_was_resolved_says_why_as_the_engine_sends_it(RuntimeTrust trust, string status, string sentence)
    {
        ProviderCardViewModel card = Card(trust, state: RuntimeState.Unusable);

        card.RuntimeStatusText.ShouldBe(status);
        card.RuntimeSentence.ShouldBe(sentence);
        card.ShowsRuntimeProblem.ShouldBeTrue();
    }

    /// <summary>The card's header agrees with the program row whenever the runtime is what blocks (review).</summary>
    [Theory]
    [InlineData(RuntimeTrust.NotChecked, RuntimeState.Found, "Claude Code not checked")]
    [InlineData(RuntimeTrust.Changed, RuntimeState.Found, "Claude Code changed")]
    [InlineData(RuntimeTrust.Unsafe, RuntimeState.Unusable, "Claude Code not safe to run")]
    [InlineData(RuntimeTrust.Script, RuntimeState.Unusable, "Claude Code not safe to run")]
    [InlineData(RuntimeTrust.NoVersion, RuntimeState.Unusable, "Claude Code not safe to run")]
    [InlineData(RuntimeTrust.Untested, RuntimeState.Found, "Claude Code not a tested version")]
    [InlineData(RuntimeTrust.PreflightFailed, RuntimeState.Found, "Claude Code check failed")]
    [InlineData(RuntimeTrust.UnsupportedPlatform, RuntimeState.Unusable, "Claude Code not supported here")]
    [InlineData(RuntimeTrust.Blocked, RuntimeState.Found, "Claude Code blocked")]
    [InlineData(RuntimeTrust.UnexpectedFile, RuntimeState.Found, "Claude Code unexpected file")]
    public void The_header_says_what_the_program_row_says(RuntimeTrust trust, RuntimeState state, string header)
    {
        FakeWorld world = Fixtures.Create(Fixtures.Providers)!;
        ProviderCard card = world.Providers.Cards[0] with
        {
            Connection = ProviderConnection.RuntimeNotTrusted,
            Runtime = new RuntimeCard("Claude Code", state, "2.1.332", true, Found, Target, trust),
        };

        new ProviderCardViewModel(world.Providers, card).StatusText.ShouldBe(header);
    }

    /// <summary>Delta 2026-12-07, Providers: Not supported here has no button; Not checked offers Check now; the rest Check again.</summary>
    [Theory]
    [InlineData(RuntimeTrust.UnsupportedPlatform, false, "")]
    [InlineData(RuntimeTrust.NotChecked, true, "Check now")]
    [InlineData(RuntimeTrust.Unsafe, true, "Check again")]
    [InlineData(RuntimeTrust.Script, true, "Check again")]
    [InlineData(RuntimeTrust.NoVersion, true, "Check again")]
    [InlineData(RuntimeTrust.PreflightFailed, true, "Check again")]
    [InlineData(RuntimeTrust.Changed, true, "Check again")]
    [InlineData(RuntimeTrust.UnexpectedFile, true, "Check again")]
    public void The_program_row_offers_the_check_its_sentence_names(RuntimeTrust trust, bool shows, string label)
    {
        ProviderCardViewModel card = Card(trust);

        (card.ShowsRuntimeCheck, card.RuntimeCheckText).ShouldBe((shows, label));
    }

    [Fact]
    public void A_missing_program_says_so_and_offers_check_again()
    {
        ProviderCardViewModel card = Card(RuntimeTrust.NotChecked, resolved: null, state: RuntimeState.Missing, found: null);

        card.RuntimeStatusText.ShouldBe("Not found");
        card.RuntimeSentence.ShouldBe("Claude Code isn't installed, or isn't on your PATH. Install it, then Check again.");
        card.RuntimePaths.ShouldBe("Looked in your PATH");
        card.ShowsRuntimeProblem.ShouldBeTrue();
        card.HasRuntimeVersion.ShouldBeFalse();
    }

    /// <summary>Feature 0017, AC-3: Unexpected file names the file, in the decision's words, with the row's cross.</summary>
    [Fact]
    public void An_unexpected_file_names_the_file_and_says_nothing_of_the_projects_loaded()
    {
        ProviderCardViewModel card = Card(RuntimeTrust.UnexpectedFile, canAllow: true, unexpectedFile: "repo/.claude/new-cache.json");

        card.IsRuntimeReady.ShouldBeFalse();
        card.RuntimeMark.ShouldBe(StatusMarkKind.Stopped);
        card.RuntimeStatusText.ShouldBe("Unexpected file");
        card.ShowsRuntimeProblem.ShouldBeTrue();
        card.RuntimeSentence.ShouldBe(
            "In its test run this version left a file Saffron doesn't expect: \"repo/.claude/new-cache.json\". It loaded none of the project's own files.");
        card.ShowsAllowUnexpectedFile.ShouldBeTrue();
        card.ShowsAllowUntested.ShouldBeFalse();
        (card.ShowsRuntimeCheck, card.RuntimeCheckText).ShouldBe((true, "Check again"));
    }

    /// <summary>Feature 0017, AC-8: the sentence shows the path exactly as the engine made it safe; it adds no characters of its own.</summary>
    [Fact]
    public void An_unexpected_file_shows_the_path_as_the_engine_sent_it()
    {
        Card(RuntimeTrust.UnexpectedFile, unexpectedFile: "repo/evil\uFFFDtxt.md").RuntimeSentence
            .ShouldContain(": \"repo/evil\uFFFDtxt.md\". ");
    }

    /// <summary>D-10: with more files than the one named, the sentence says how many more.</summary>
    [Theory]
    [InlineData(1, "In its test run this version left files Saffron doesn't expect: \"repo/a\" and 1 more. It loaded none of the project's own files.")]
    [InlineData(2, "In its test run this version left files Saffron doesn't expect: \"repo/a\" and 2 more. It loaded none of the project's own files.")]
    public void With_more_files_the_sentence_counts_them(int more, string sentence)
    {
        Card(RuntimeTrust.UnexpectedFile, unexpectedFile: "repo/a", more: more).RuntimeSentence.ShouldBe(sentence);
    }

    [Fact]
    public void Use_this_version_anyway_is_offered_only_for_an_untested_version_the_engine_allows()
    {
        Card(RuntimeTrust.Untested, canAllow: true).ShowsAllowUntested.ShouldBeTrue();
        Card(RuntimeTrust.UnexpectedFile, canAllow: true, unexpectedFile: "repo/x").ShowsAllowUntested.ShouldBeFalse();
        Card(RuntimeTrust.Untested, canAllow: false).ShowsAllowUntested.ShouldBeFalse();
        Card(RuntimeTrust.Changed, canAllow: true).ShowsAllowUntested.ShouldBeFalse();
        Card(RuntimeTrust.Trusted, canAllow: true).ShowsAllowUntested.ShouldBeFalse();
        Card(RuntimeTrust.Blocked, canAllow: true).ShowsAllowUntested.ShouldBeFalse();
    }

    /// <summary>Reviewer suggestion (D-16): Unexpected file has its own button, shown only for a set the engine says may be allowed.</summary>
    [Fact]
    public void Use_this_version_anyway_on_an_unexpected_file_is_its_own_button()
    {
        Card(RuntimeTrust.UnexpectedFile, canAllow: true, unexpectedFile: "repo/x").ShowsAllowUnexpectedFile.ShouldBeTrue();
        Card(RuntimeTrust.UnexpectedFile, canAllow: false, unexpectedFile: "repo/x").ShowsAllowUnexpectedFile.ShouldBeFalse();
        Card(RuntimeTrust.UnexpectedFile, canAllow: true).ShowsAllowUnexpectedFile.ShouldBeFalse();
        Card(RuntimeTrust.Untested, canAllow: true).ShowsAllowUnexpectedFile.ShouldBeFalse();
        Card(RuntimeTrust.Blocked, canAllow: true, unexpectedFile: "repo/x").ShowsAllowUnexpectedFile.ShouldBeFalse();
    }

    /// <summary>DQ-29: the sentence says which way the found version differs from the tested one.</summary>
    [Fact]
    public void An_untested_version_older_than_the_tested_one_says_older()
    {
        FakeWorld world = Fixtures.Create(Fixtures.Providers)!;
        ProviderCard card = world.Providers.Cards[0] with
        {
            Runtime = new RuntimeCard("Claude Code", RuntimeState.Found, "2.1.300", false, Found, Target, RuntimeTrust.Untested, TestedVersion: TestedVersion),
        };

        new ProviderCardViewModel(world.Providers, card).RuntimeSentence
            .ShouldBe("Saffron was tested with 2.1.330. An older version can change how it runs tools, so Saffron won't run it until you say so.");
    }

    [Fact]
    public void An_untested_version_with_no_tested_version_named_still_says_why()
    {
        FakeWorld world = Fixtures.Create(Fixtures.Providers)!;
        ProviderCard card = world.Providers.Cards[0] with
        {
            Runtime = new RuntimeCard("Claude Code", RuntimeState.Found, "2.1.300", false, Found, Target, RuntimeTrust.Untested),
        };

        new ProviderCardViewModel(world.Providers, card).RuntimeSentence
            .ShouldBe("Saffron wasn't tested with this version. Another version can change how it runs tools, so Saffron won't run it until you say so.");
    }

    /// <summary>The build's extra state, in the designer's words (DQ-29): found, but nothing says why it can't run.</summary>
    [Fact]
    public void A_program_that_was_found_but_will_not_run_says_so()
    {
        ProviderCardViewModel card = Card(RuntimeTrust.NotChecked, state: RuntimeState.Unusable);

        card.RuntimeStatusText.ShouldBe("Found, but it won't run");
        card.RuntimeSentence.ShouldBe("Claude Code was found, but it won't run.");
    }

    [Fact]
    public void An_untested_version_the_user_allowed_is_ready_and_says_it_was_not_tested()
    {
        ProviderCardViewModel card = Card(RuntimeTrust.Trusted, tested: false);

        card.RuntimeStatusText.ShouldBe("Ready");
        card.RuntimeNote.ShouldBe("not a version Saffron was tested with");
    }

    [Fact]
    public async Task Check_again_asks_the_engine_to_resolve_the_program_afresh()
    {
        ProviderCardViewModel card = Card(out FakeWorld world, RuntimeTrust.Changed);

        await card.CheckRuntimeAgainCommand.ExecuteAsync(null);

        world.Providers.Resolves.ShouldBe([Fixtures.Provider]);
        world.Providers.UntestedAllowances.ShouldBeEmpty();
    }

    [Fact]
    public async Task Use_this_version_anyway_asks_the_engine_to_allow_that_pin()
    {
        FakeWorld world = Fixtures.Create(Fixtures.RuntimeUntested)!;
        ProviderCardViewModel card = new(world.Providers, world.Providers.Cards[0]);

        card.ShowsAllowUntested.ShouldBeTrue();
        await card.AllowUntestedRuntimeCommand.ExecuteAsync(null);

        world.Providers.UntestedAllowances.ShouldBe([Fixtures.Provider]);
        world.Providers.Resolves.ShouldBeEmpty();
    }

    /// <summary>Feature 0017, D-16: the Unexpected file button asks for that allowance, naming the set the card showed.</summary>
    [Fact]
    public async Task Use_this_version_anyway_on_an_unexpected_file_asks_for_that_set()
    {
        ProviderCardViewModel card = Card(out FakeWorld world, RuntimeTrust.UnexpectedFile, canAllow: true, unexpectedFile: "repo/x");

        await card.AllowUnexpectedFileCommand.ExecuteAsync(null);

        world.Providers.UnexpectedFileAllowances.ShouldBe([(Fixtures.Provider, ShownSet)]);
        world.Providers.UntestedAllowances.ShouldBeEmpty();
        world.Providers.Resolves.ShouldBeEmpty();
    }

    /// <summary>D-16: the untested button never asks for the stray-file allowance, whatever the card says when it is pressed.</summary>
    [Fact]
    public async Task The_untested_button_never_asks_for_the_stray_file_allowance()
    {
        ProviderCardViewModel card = Card(out FakeWorld world, RuntimeTrust.UnexpectedFile, canAllow: true, unexpectedFile: "repo/x");

        await card.AllowUntestedRuntimeCommand.ExecuteAsync(null);

        world.Providers.UnexpectedFileAllowances.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_changed_fixture_blocks_with_changed_and_check_again_makes_it_ready()
    {
        FakeWorld world = Fixtures.Create(Fixtures.RuntimeChanged)!;
        ProviderCardViewModel card = new(world.Providers, world.Providers.Cards[0]);

        card.RuntimeStatusText.ShouldBe("Changed");
        card.StatusText.ShouldBe("Claude Code changed");
        world.Workspace.DefaultComposer.Block.ShouldBe(Saffron.Contracts.Threads.SendBlock.RuntimeNotTrusted);

        await card.CheckRuntimeAgainCommand.ExecuteAsync(null);
        card.Update(world.Providers.Cards[0]);

        card.RuntimeStatusText.ShouldBe("Ready");
        world.Workspace.DefaultComposer.Block.ShouldBe(Saffron.Contracts.Threads.SendBlock.None);
    }

    [Fact]
    public void The_composer_line_for_an_untrusted_program_names_it_and_offers_providers()
    {
        ProviderWords words = new("Anthropic", "Claude token", "Claude Code", "2.1.332");

        RunSentences.ForBlock(Saffron.Contracts.Threads.SendBlock.RuntimeNotTrusted, words)
            .ShouldBe("Saffron won't run Claude Code until it has been checked. See Providers in Settings.");
        RunSentences.BlockLeadsToProviders(Saffron.Contracts.Threads.SendBlock.RuntimeNotTrusted).ShouldBeTrue();
    }
}
