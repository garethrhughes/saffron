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
