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
    [InlineData(GitStatus.Unconfirmed, "2.34.1", GitState.Unconfirmed, "2.34.1")]
    public async Task The_git_line_says_what_was_found(GitStatus status, string? version, GitState state, string? shown)
    {
        _fixture.Git.Found = new GitAvailability(status, version, "code");
        await _fixture.StartAsync();

        GitCard card = await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token);

        card.ShouldBe(new GitCard(state, shown));
    }

    /// <summary>Delta 2026-12-07, Providers: a script and a git with no version at all each have a sentence of their own.</summary>
    [Theory]
    [InlineData(GitRefusalCodes.Script, GitState.Script)]
    [InlineData(GitRefusalCodes.NoVersion, GitState.NoVersion)]
    [InlineData("refused_owner", GitState.NotSafe)]
    public async Task A_refused_git_says_which_refusal(string code, GitState state)
    {
        _fixture.Git.Found = new GitAvailability(GitStatus.Refused, null, code, "/usr/bin/git");
        await _fixture.StartAsync();

        GitCard card = await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token);

        card.State.ShouldBe(state);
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

    private const string OldGit = "/usr/bin/git";
    private const string OldDigest = "1111111111111111111111111111111111111111111111111111111111111111";

    private static GitAvailability Older => new(GitStatus.Unconfirmed, "2.34.1", "git_older", OldGit, OldDigest);

    /// <summary>R-051: "Use this git anyway" names this very git, and it runs.</summary>
    [Fact]
    public async Task Use_this_git_anyway_resolves_again_with_the_users_say_so_for_this_git()
    {
        _fixture.Git.Found = Older;
        await _fixture.StartAsync();

        GitCard card = await _fixture.Engine.Providers.AllowGitAsync(Token);

        _fixture.Git.LastConsent.ShouldBe(new GitConsent(OldGit, "2.34.1", OldDigest));
        card.ShouldBe(new GitCard(GitState.Ready, "2.34.1", OldGit, ChosenAnyway: true));
    }

    [Fact]
    public async Task The_say_so_is_remembered_at_the_next_start()
    {
        _fixture.Git.Found = Older;
        await _fixture.StartAsync();
        await _fixture.Engine.Providers.AllowGitAsync(Token);
        _fixture.Git.Found = Older;

        await _fixture.RestartAsync();

        _fixture.Git.LastConsent.ShouldBe(new GitConsent(OldGit, "2.34.1", OldDigest));
        (await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token)).State.ShouldBe(GitState.Ready);
    }

    [Fact]
    public async Task Without_a_say_so_an_older_git_is_resolved_with_none()
    {
        _fixture.Git.Found = Older;

        await _fixture.StartAsync();

        _fixture.Git.Calls.ShouldContain("resolve");
        _fixture.Git.LastConsent.ShouldBeNull();
    }

    /// <summary>DQ-105: "Stop using it" withdraws the say-so, and the older git waits for one again.</summary>
    [Fact]
    public async Task Stop_using_it_withdraws_the_say_so_and_the_older_git_asks_again()
    {
        _fixture.Git.Found = Older;
        await _fixture.StartAsync();
        await _fixture.Engine.Providers.AllowGitAsync(Token);

        GitCard card = await _fixture.Engine.Providers.WithdrawGitAsync(Token);

        _fixture.Git.LastConsent.ShouldBeNull();
        card.ShouldBe(new GitCard(GitState.Unconfirmed, "2.34.1", OldGit));
    }

    [Fact]
    public async Task A_withdrawn_say_so_is_not_used_at_the_next_start()
    {
        _fixture.Git.Found = Older;
        await _fixture.StartAsync();
        await _fixture.Engine.Providers.AllowGitAsync(Token);
        await _fixture.Engine.Providers.WithdrawGitAsync(Token);
        _fixture.Git.Found = Older;

        await _fixture.RestartAsync();

        _fixture.Git.LastConsent.ShouldBeNull();
    }

    [Fact]
    public async Task Stop_using_it_does_nothing_for_a_git_nobody_chose()
    {
        await _fixture.StartAsync();
        int resolves = _fixture.Git.Calls.Count(call => call == "resolve");

        GitCard card = await _fixture.Engine.Providers.WithdrawGitAsync(Token);

        card.State.ShouldBe(GitState.Ready);
        _fixture.Git.Calls.Count(call => call == "resolve").ShouldBe(resolves);
    }

    // L-1 (infosec review of the third round): Check again, Use this git anyway and Stop using it take one gate. These
    // tests hold one resolve open and press again: without the gate the later press overtakes it, and the say-so comes
    // back; with it the later press waits. Either is a definite moment (the press ends, or the engine says it queues), so
    // no press is given a window to overtake in (feature 0014).
    private Task<GitCard> QueuedOrDone(Func<Task<GitCard>> press, out Task queuedOrDone)
    {
        TaskCompletionSource queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.GitStepQueued = () => queued.TrySetResult();
        Task<GitCard> pressed = press();
        queuedOrDone = Task.WhenAny(pressed, queued.Task).WaitAsync(Patience.Limit, Token);
        return pressed;
    }

    private (TaskCompletionSource Started, TaskCompletionSource Release) HoldNextResolve()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Git.ResolveStarted = started;
        _fixture.Git.ResolveWaitsFor = release.Task;
        return (started, release);
    }

    [Fact]
    public async Task A_slow_check_again_does_not_bring_the_say_so_back_after_stop_using_it()
    {
        _fixture.Git.Found = Older;
        await _fixture.StartAsync();
        await _fixture.Engine.Providers.AllowGitAsync(Token);
        (TaskCompletionSource started, TaskCompletionSource release) = HoldNextResolve();
        Task<GitCard> check = _fixture.Engine.Providers.CheckGitAsync(findAgain: true, Token);
        await started.Task.WaitAsync(Token);

        Task<GitCard> stop = QueuedOrDone(() => _fixture.Engine.Providers.WithdrawGitAsync(Token), out Task queued);
        await queued;
        release.SetResult();
        await Task.WhenAll(check, stop);

        (await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token)).ShouldBe(new GitCard(GitState.Unconfirmed, "2.34.1", OldGit));
    }

    [Fact]
    public async Task A_second_press_of_use_this_git_anyway_does_not_bring_the_say_so_back_after_stop_using_it()
    {
        _fixture.Git.Found = Older;
        await _fixture.StartAsync();
        (TaskCompletionSource started, TaskCompletionSource release) = HoldNextResolve();
        Task<GitCard> first = _fixture.Engine.Providers.AllowGitAsync(Token);
        await started.Task.WaitAsync(Token);
        Task<GitCard> second = QueuedOrDone(() => _fixture.Engine.Providers.AllowGitAsync(Token), out Task secondQueued);
        await secondQueued;

        Task<GitCard> stop = QueuedOrDone(() => _fixture.Engine.Providers.WithdrawGitAsync(Token), out Task stopQueued);
        await stopQueued;
        release.SetResult();
        await Task.WhenAll(first, second, stop);

        (await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token)).ShouldBe(new GitCard(GitState.Unconfirmed, "2.34.1", OldGit));
    }

    [Fact]
    public async Task A_press_made_before_the_last_answer_came_is_not_acted_on_after_it()
    {
        _fixture.Git.Found = Older;
        await _fixture.StartAsync();
        (TaskCompletionSource started, TaskCompletionSource release) = HoldNextResolve();
        Task<GitCard> first = _fixture.Engine.Providers.AllowGitAsync(Token);
        await started.Task.WaitAsync(Token);
        Task<GitCard> stop = QueuedOrDone(() => _fixture.Engine.Providers.WithdrawGitAsync(Token), out Task queued);
        await queued;

        Task<GitCard> second = _fixture.Engine.Providers.AllowGitAsync(Token);
        release.SetResult();
        await Task.WhenAll(first, stop, second);

        (await _fixture.Engine.Providers.CheckGitAsync(findAgain: false, Token)).State.ShouldBe(GitState.Unconfirmed);
    }

    [Fact]
    public async Task Use_this_git_anyway_does_nothing_for_a_git_that_does_not_need_it()
    {
        await _fixture.StartAsync();
        int resolves = _fixture.Git.Calls.Count(call => call == "resolve");

        GitCard card = await _fixture.Engine.Providers.AllowGitAsync(Token);

        card.State.ShouldBe(GitState.Ready);
        card.ChosenAnyway.ShouldBeFalse();
        _fixture.Git.Calls.Count(call => call == "resolve").ShouldBe(resolves);
    }
}
