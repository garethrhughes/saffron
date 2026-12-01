using Saffron.Contracts.Providers;
using Saffron.Core.Git;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>The Git line's answer through Contracts (feature 0004, sections 3.1 and 9.6; X2c-I2).</summary>
public sealed class GitCardTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(GitStatus.Found, "2.53.0", GitState.Ready, "2.53.0")]
    [InlineData(GitStatus.Missing, null, GitState.NotFound, null)]
    [InlineData(GitStatus.Refused, "2.53.0", GitState.NotSafe, "2.53.0")]
    [InlineData(GitStatus.Changed, "2.53.0", GitState.Changed, "2.53.0")]
    public async Task The_git_line_says_what_was_found(GitStatus status, string? version, GitState state, string? shown)
    {
        _fixture.Git.Found = new GitAvailability(status, version, "code");
        await _fixture.StartAsync();

        GitCard card = await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token);

        card.ShouldBe(new GitCard(state, shown));
    }

    /// <summary>DQ-53: the Git row's path line is where git was found, with the home folder as <c>~</c>.</summary>
    [Theory]
    [InlineData("/usr/bin/git", "/usr/bin/git")]
    [InlineData(FakeProvider.HomeDirectory + "/bin/git", "~/bin/git")]
    [InlineData(null, null)]
    public async Task The_git_line_says_where_git_was_found(string? found, string? shown)
    {
        _fixture.Git.Found = new GitAvailability(GitStatus.Found, "2.53.0", null, found);
        await _fixture.StartAsync();

        GitCard card = await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token);

        card.Path.ShouldBe(shown);
    }

    [Fact]
    public async Task Reading_the_git_line_does_not_search_again()
    {
        await _fixture.StartAsync();
        int resolves = _fixture.Git.Calls.Count(call => call == "resolve");

        await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token);

        _fixture.Git.Calls.Count(call => call == "resolve").ShouldBe(resolves);
    }

    [Fact]
    public async Task Check_again_searches_for_git_again_and_answers_what_it_found_now()
    {
        await _fixture.StartAsync();
        int resolves = _fixture.Git.Calls.Count(call => call == "resolve");
        _fixture.Git.Found = new GitAvailability(GitStatus.Missing, null, "git_missing");

        GitCard card = await _fixture.Engine.Providers.CheckGitAsync(findAgain: true, Token);

        card.ShouldBe(new GitCard(GitState.NotFound, null));
        _fixture.Git.Calls.Count(call => call == "resolve").ShouldBe(resolves + 1);
    }
}
