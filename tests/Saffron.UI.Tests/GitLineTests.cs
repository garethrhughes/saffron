using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The Providers page's Git line (feature 0004, section 9.6, D-34), from the interim source of X2c-C1.</summary>
public sealed class GitLineTests
{
    [Fact]
    public async Task Check_again_asks_the_source_and_shows_ready_with_the_version()
    {
        Source source = new(new GitLineStatus(GitLineState.Ready, "2.53.0"));
        GitLineViewModel line = new(source, new TestDispatcher());

        await line.CheckAgainAsync();

        source.Checks.ShouldBe(1);
        (line.StatusText, line.VersionText, line.IsReady, line.HasSentence).ShouldBe(("Ready", "2.53.0", true, false));
    }

    [Theory]
    [InlineData(GitLineState.NotFound, "Not found", "Saffron can't find git, so projects run in My checkout only.")]
    [InlineData(GitLineState.NotSafe, "Not safe to run", "Saffron won't run the git it found: it, or a folder it is in, can be changed by someone other than you.")]
    [InlineData(GitLineState.Changed, "Changed", "git has changed since Saffron checked it. Check it again.")]
    public async Task A_git_that_is_not_ready_says_why(GitLineState state, string status, string sentence)
    {
        GitLineViewModel line = new(new Source(new GitLineStatus(state, null)), new TestDispatcher());

        await line.CheckAgainAsync();

        (line.IsReady, line.StatusText, line.Sentence, line.HasVersion).ShouldBe((false, status, sentence, false));
    }

    [Fact]
    public void Without_a_source_the_page_draws_no_git_line()
    {
        using Harness harness = new();

        new SettingsViewModel(harness.Providers).HasGit.ShouldBeFalse();
    }

    private sealed class Source(GitLineStatus status) : IGitLineSource
    {
        public int Checks { get; private set; }

        public Task<GitLineStatus> CheckAsync(CancellationToken cancellationToken)
        {
            Checks++;
            return Task.FromResult(status);
        }
    }
}
