using Saffron.Contracts.Fakes;
using Saffron.Contracts.Providers;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The Git row inside the provider card (feature 0004, section 9.6, D-34; DQ-53, frame ProvidersCard), from
/// <see cref="IProviderSettings.CheckGitAsync"/> (X2c-I2).
/// </summary>
public sealed class GitLineTests
{
    [Fact]
    public async Task Opening_the_page_reads_git_without_searching_again()
    {
        using Harness harness = new();
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.RefreshAsync();

        harness.World.Providers.GitChecks.ShouldBe([false]);
        (line.StatusText, line.VersionText, line.IsReady, line.HasSentence).ShouldBe(("Ready", "2.53.0", true, false));
    }

    [Fact]
    public async Task A_ready_git_shows_where_it_was_found_with_a_tick_and_no_check_again()
    {
        using Harness harness = new();
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.RefreshAsync();

        (line.PathText, line.Mark, line.ShowsCheckAgain).ShouldBe(("/usr/bin/git", StatusMarkKind.Done, false));
    }

    [Fact]
    public async Task Check_again_asks_for_git_to_be_found_again()
    {
        using Harness harness = new();
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        harness.World.Providers.GitChecks.ShouldBe([true]);
        line.IsReady.ShouldBeTrue();
    }

    [Theory]
    [InlineData(GitState.NotFound, "Not found", "Scratchpad threads don't need git. For worktrees in a project, install git 2.35.2 or later, then Check again.")]
    [InlineData(GitState.NotSafe, "Not safe to run", "Another account can change this git, so Saffron won't run it. Projects work in the folder directly until it's fixed.")]
    [InlineData(GitState.Changed, "Changed", "The git file changed after Saffron checked it. Check again to look at it afresh.")]
    public async Task A_git_that_is_not_ready_says_why_and_offers_check_again(GitState state, string status, string sentence)
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(state, null);
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        (line.IsReady, line.StatusText, line.Sentence, line.HasVersion, line.ShowsCheckAgain).ShouldBe((false, status, sentence, false, true));
    }

    /// <summary>The frame draws a git that was not found as a neutral ring, and one Saffron refuses as a cross.</summary>
    [Theory]
    [InlineData(GitState.NotFound, StatusMarkKind.Waiting, false)]
    [InlineData(GitState.NotSafe, StatusMarkKind.Stopped, true)]
    [InlineData(GitState.Changed, StatusMarkKind.Stopped, true)]
    public async Task Not_found_is_neutral_and_a_refusal_is_danger(GitState state, StatusMarkKind mark, bool danger)
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(state, "2.47.1", "/opt/tools/bin/git");
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        (line.Mark, line.IsDanger).ShouldBe((mark, danger));
    }

    /// <summary>
    /// R-051 (owner's answer, 2026-12-03): an older or unreadable git is the CLI's untested-version card again: a cross, why,
    /// Check again and "Use this git anyway". The design has no frame of its own for it (ADR 0045).
    /// </summary>
    [Fact]
    public async Task An_older_git_says_why_and_offers_use_this_git_anyway()
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(GitState.Unconfirmed, "2.34.1", "/usr/bin/git");
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        (line.StatusText, line.Mark, line.IsDanger, line.ShowsCheckAgain, line.ShowsUseAnyway).ShouldBe(("Older than 2.35.2", StatusMarkKind.Stopped, true, true, true));
        line.Sentence.ShouldBe(
            "Git 2.35.2 fixed a flaw that let a repository owned by someone else run commands as you. Some systems add the fix to an "
            + "older git (Ubuntu 22.04's 2.34.1 has it), so Saffron won't run this git until you say so.");
    }

    [Fact]
    public async Task A_git_whose_version_cannot_be_read_says_so_and_offers_use_this_git_anyway()
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(GitState.Unconfirmed, null, "/usr/bin/git");
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        (line.StatusText, line.ShowsUseAnyway).ShouldBe(("Version not known", true));
        line.Sentence.ShouldBe(
            "Saffron can't tell whether this git has the fix git 2.35.2 made for repositories owned by someone else. Some systems add "
            + "the fix to an older git (Ubuntu 22.04's 2.34.1 has it), so Saffron won't run this git until you say so.");
    }

    [Fact]
    public async Task Use_this_git_anyway_asks_the_engine_and_shows_its_answer()
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(GitState.Unconfirmed, "2.34.1", "/usr/bin/git");
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);
        await line.CheckAgainAsync();

        await line.UseAnywayAsync();

        harness.World.Providers.GitAllowances.ShouldBe(1);
        (line.IsReady, line.ShowsUseAnyway, line.Note).ShouldBe((true, false, "older than 2.35.2, chosen by you"));
    }

    [Theory]
    [InlineData(GitState.Ready)]
    [InlineData(GitState.NotFound)]
    [InlineData(GitState.NotSafe)]
    [InlineData(GitState.Changed)]
    public async Task Only_an_older_or_unreadable_git_offers_use_this_git_anyway(GitState state)
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(state, "2.47.1", "/usr/bin/git");
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        (line.ShowsUseAnyway, line.HasNote).ShouldBe((false, false));
    }

    [Fact]
    public async Task Git_that_was_not_found_says_where_saffron_looked()
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(GitState.NotFound, null);
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        line.PathText.ShouldBe("Looked in your PATH");
    }

    [Fact]
    public async Task A_refused_git_shows_the_path_it_was_found_at()
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(GitState.NotSafe, "2.47.1", "/opt/tools/bin/git");
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        (line.PathText, line.VersionText).ShouldBe(("/opt/tools/bin/git", "2.47.1"));
    }

    [Fact]
    public async Task Opening_providers_reads_the_git_line()
    {
        using Harness harness = new();
        SettingsViewModel settings = new(harness.Providers, new GitLineViewModel(harness.World.Providers, harness.Ui));

        await settings.RefreshAsync();

        harness.World.Providers.GitChecks.ShouldBe([false]);
        settings.Git!.IsReady.ShouldBeTrue();
    }

    /// <summary>DQ-53: the Git row is inside the card, between the program's row and the data line.</summary>
    [Fact]
    public void Each_card_draws_the_git_row()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Providers)!);
        GitLineViewModel git = new(harness.World.Providers, harness.Ui);

        SettingsViewModel settings = new(harness.Providers, git);

        settings.Cards.ShouldNotBeEmpty();
        settings.Cards.ShouldAllBe(card => card.Git == git && card.HasGit);
    }

    [Fact]
    public void Without_a_git_line_the_page_draws_none()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Providers)!);

        SettingsViewModel settings = new(harness.Providers);

        settings.HasGit.ShouldBeFalse();
        settings.Cards.ShouldAllBe(card => !card.HasGit);
    }
}
