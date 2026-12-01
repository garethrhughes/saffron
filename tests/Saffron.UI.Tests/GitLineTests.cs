using Saffron.Contracts.Providers;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The Providers page's Git line (feature 0004, section 9.6, D-34), from <see cref="IProviderSettings.CheckGitAsync"/> (X2c-I2).</summary>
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
    public async Task Check_again_asks_for_git_to_be_found_again()
    {
        using Harness harness = new();
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        harness.World.Providers.GitChecks.ShouldBe([true]);
        line.IsReady.ShouldBeTrue();
    }

    [Theory]
    [InlineData(GitState.NotFound, "Not found", "Saffron can't find git, so projects run in My checkout only.")]
    [InlineData(GitState.NotSafe, "Not safe to run", "Saffron won't run the git it found: it, or a folder it is in, can be changed by someone other than you.")]
    [InlineData(GitState.Changed, "Changed", "git has changed since Saffron checked it. Check it again.")]
    public async Task A_git_that_is_not_ready_says_why(GitState state, string status, string sentence)
    {
        using Harness harness = new();
        harness.World.Providers.Git = new GitCard(state, null);
        GitLineViewModel line = new(harness.World.Providers, harness.Ui);

        await line.CheckAgainAsync();

        (line.IsReady, line.StatusText, line.Sentence, line.HasVersion).ShouldBe((false, status, sentence, false));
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

    [Fact]
    public void Without_a_git_line_the_page_draws_none()
    {
        using Harness harness = new();

        new SettingsViewModel(harness.Providers).HasGit.ShouldBeFalse();
    }
}
