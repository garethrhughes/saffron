using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Core.Git;
using Saffron.Core.PullRequests;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.PullRequests;

/// <summary>
/// Feature 0036, AC-3: which token one action uses. The user's helper first, then the token they pasted; a token the host refuses is
/// passed over for the next; quiet checks never let the helper or the keychain ask; and once the action ends nothing holds its token.
/// </summary>
public sealed class HostTokensTests
{
    private const string HelperToken = "helper-token-1";
    private const string SavedToken = "saved-token-2";

    private static readonly PullRequestRepository Repository = new("github.com", "octo", "repo");
    private static readonly CommitPlace Place = new("/work/tree", "/work/tree/.git", "/work/tree/.git", "saffron/t1");

    private readonly FakeGitTool _git = new();
    private readonly InMemorySecretStore _secrets = new();
    private readonly List<string> _used = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HostTokens Tokens => new(_git, _secrets, NullLogger.Instance);

    [Fact]
    public async Task The_helpers_token_is_used_first_and_the_keychain_is_not_read()
    {
        _git.Credential = new CredentialFound(new SecretText(HelperToken));
        _secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        HostResult<int> result = await RunAsync(quiet: false, Answer("ok"));

        (result, string.Join(",", _used), _secrets.Prompts.Count).ShouldBe((new HostSucceeded<int>(1), HelperToken, 0));
    }

    [Fact]
    public async Task The_helper_is_asked_for_an_https_credential_for_the_repository_in_the_threads_place()
    {
        _git.Credential = new CredentialFound(new SecretText(HelperToken));

        await RunAsync(quiet: false, Answer("ok"));

        _git.CredentialAsks.ShouldBe([new FakeCredentialAsk(Place, new CredentialRequest("github.com", "octo/repo.git"), Quiet: false)]);
    }

    [Theory]
    [InlineData(CredentialCodes.None)]
    [InlineData(CredentialCodes.HelperFailed)]
    [InlineData(CredentialCodes.TimedOut)]
    [InlineData(CredentialCodes.RepositoryUnsupported)]
    [InlineData(CredentialCodes.GitUnavailable)]
    [InlineData(CredentialCodes.InvalidRequest)]
    public async Task With_no_helper_token_the_saved_one_is_used_and_the_keychain_may_prompt(string code)
    {
        _git.Credential = new CredentialNotFound(code);
        _secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        HostResult<int> result = await RunAsync(quiet: false, Answer("ok"));

        (result, string.Join(",", _used)).ShouldBe((new HostSucceeded<int>(1), SavedToken));
        _secrets.Prompts.ShouldBe([SecretPrompt.Allowed]);
    }

    [Theory]
    [InlineData(PullRequestCodes.TokenRefused)]
    [InlineData(PullRequestCodes.NoAccess)]
    public async Task A_helper_token_the_host_refuses_is_passed_over_for_the_saved_one(string refusal)
    {
        _git.Credential = new CredentialFound(new SecretText(HelperToken));
        _secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        HostResult<int> result = await RunAsync(quiet: false, Answer(refusal, "ok"));

        (result, string.Join(",", _used)).ShouldBe((new HostSucceeded<int>(1), HelperToken + "," + SavedToken));
    }

    [Fact]
    public async Task A_saved_token_the_host_refuses_ends_the_chain_with_that_refusal()
    {
        _git.Credential = new CredentialFound(new SecretText(HelperToken));
        _secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        HostResult<int> result = await RunAsync(quiet: false, Answer(PullRequestCodes.TokenRefused, PullRequestCodes.TokenRefused, "ok"));

        (result, string.Join(",", _used)).ShouldBe((new HostFailed<int>(PullRequestCodes.TokenRefused), HelperToken + "," + SavedToken));
    }

    [Fact]
    public async Task With_no_token_anywhere_the_action_has_no_token_and_the_host_is_not_called()
    {
        HostResult<int> result = await RunAsync(quiet: false, Answer("ok"));

        (result, _used.Count).ShouldBe((new HostFailed<int>(PullRequestCodes.NoToken), 0));
    }

    [Fact]
    public async Task A_keychain_that_cannot_be_read_counts_as_no_saved_token()
    {
        _secrets.Problem = SecretStoreProblem.Locked;

        HostResult<int> result = await RunAsync(quiet: false, Answer("ok"));

        result.ShouldBe(new HostFailed<int>(PullRequestCodes.NoToken));
    }

    [Fact]
    public async Task A_quiet_action_with_no_saved_token_asks_the_helper_quietly_and_never_lets_the_keychain_prompt()
    {
        _git.Credential = new CredentialFound(new SecretText(HelperToken));

        HostResult<int> result = await RunAsync(quiet: true, Answer("ok"));

        (result, _git.CredentialAsks.Single().Quiet, string.Join(",", _secrets.Prompts), string.Join(",", _used))
            .ShouldBe((new HostSucceeded<int>(1), true, nameof(SecretPrompt.Never), HelperToken));
    }

    [Fact]
    public async Task A_quiet_action_with_a_saved_token_never_asks_the_helper()
    {
        // Infosec over feature 0036, L-1: a gpg-agent-backed helper could raise pinentry on a check the user did not start.
        _git.Credential = new CredentialFound(new SecretText(HelperToken));
        _secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        HostResult<int> result = await RunAsync(quiet: true, Answer("ok"));

        (result, _git.CredentialAsks.Count, string.Join(",", _used), string.Join(",", _secrets.Prompts))
            .ShouldBe((new HostSucceeded<int>(1), 0, SavedToken, nameof(SecretPrompt.Never)));
    }

    [Fact]
    public async Task A_quiet_action_whose_saved_token_is_refused_still_never_asks_the_helper()
    {
        _git.Credential = new CredentialFound(new SecretText(HelperToken));
        _secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        HostResult<int> result = await RunAsync(quiet: true, Answer(PullRequestCodes.TokenRefused, "ok"));

        (result, _git.CredentialAsks.Count).ShouldBe((new HostFailed<int>(PullRequestCodes.TokenRefused), 0));
    }

    [Fact]
    public async Task Another_failure_is_returned_as_it_is_with_no_other_token_tried()
    {
        _git.Credential = new CredentialFound(new SecretText(HelperToken));
        _secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);

        HostResult<int> result = await RunAsync(quiet: false, Answer(PullRequestCodes.Unreachable, "ok"));

        (result, string.Join(",", _used)).ShouldBe((new HostFailed<int>(PullRequestCodes.Unreachable), HelperToken));
    }

    [Fact]
    public async Task One_action_asks_the_helper_once_however_many_calls_it_makes()
    {
        _git.Credential = new CredentialFound(new SecretText(HelperToken));
        using TokenChain chain = Tokens.Begin(Place, Repository, quiet: false);

        await chain.RunAsync(Answer("ok"), Token);
        await chain.RunAsync(Answer("ok"), Token);

        (_git.CredentialAsks.Count, string.Join(",", _used)).ShouldBe((1, HelperToken + "," + HelperToken));
    }

    [Fact]
    public async Task With_no_place_the_helper_is_not_asked()
    {
        _secrets.Put(HostTokens.KeyFor("github.com"), SavedToken);
        using TokenChain chain = Tokens.Begin(place: null, Repository, quiet: false);

        HostResult<int> result = await chain.RunAsync(Answer("ok"), Token);

        (result, _git.CredentialAsks.Count).ShouldBe((new HostSucceeded<int>(1), 0));
    }

    [Fact]
    public async Task A_cancelled_fill_cancels_the_action()
    {
        _git.Credential = new CredentialNotFound(CredentialCodes.Cancelled);
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        using TokenChain chain = Tokens.Begin(Place, Repository, quiet: false);

        await Should.ThrowAsync<OperationCanceledException>(() => chain.RunAsync(Answer("ok"), cancelled.Token));
    }

    [Fact]
    public async Task Once_the_action_ends_nothing_holds_the_helpers_token()
    {
        // ADR 0076, point 3: a helper's token is held for one action and then dropped.
        _git.CredentialAnswer = () => new CredentialFound(new SecretText(HelperToken));
        WeakReference held = await UseAndDropAsync();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        held.IsAlive.ShouldBeFalse();
    }

    [Fact]
    public async Task A_disposed_chain_still_in_reach_holds_no_token()
    {
        // Review of stream B, M1: the chain's own Dispose lets the token go, not the chain's going out of reach.
        _git.CredentialAnswer = () => new CredentialFound(new SecretText(HelperToken));
        (TokenChain chain, WeakReference held) = await UseAndDisposeAsync();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        (held.IsAlive, chain.Source).ShouldBe((false, (TokenSource?)null));
        GC.KeepAlive(chain);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<(TokenChain Chain, WeakReference Held)> UseAndDisposeAsync()
    {
        WeakReference? seen = null;
        TokenChain chain = Tokens.Begin(Place, Repository, quiet: false);
        await chain.RunAsync(
            (token, _) =>
            {
                seen = new WeakReference(token);
                return Task.FromResult<HostResult<int>>(new HostSucceeded<int>(1));
            },
            Token);
        chain.Dispose();
        return (chain, seen!);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference> UseAndDropAsync()
    {
        WeakReference? seen = null;
        using (TokenChain chain = Tokens.Begin(Place, Repository, quiet: false))
        {
            await chain.RunAsync(
                (token, _) =>
                {
                    seen = new WeakReference(token);
                    return Task.FromResult<HostResult<int>>(new HostSucceeded<int>(1));
                },
                Token);
        }

        return seen!;
    }

    private async Task<HostResult<int>> RunAsync(bool quiet, Func<SecretText, CancellationToken, Task<HostResult<int>>> call)
    {
        using TokenChain chain = Tokens.Begin(Place, Repository, quiet);
        return await chain.RunAsync(call, Token);
    }

    /// <summary>A host that answers each call in turn: "ok" succeeds, anything else fails with that code. It notes each token it was given.</summary>
    private Func<SecretText, CancellationToken, Task<HostResult<int>>> Answer(params string[] answers)
    {
        Queue<string> left = new(answers);
        return (token, _) =>
        {
            _used.Add(token.Reveal());
            string answer = left.Dequeue();
            return Task.FromResult<HostResult<int>>(answer == "ok" ? new HostSucceeded<int>(1) : new HostFailed<int>(answer));
        };
    }
}
