using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Core.Git;
using Saffron.Core.Secrets;

namespace Saffron.Core.PullRequests;

/// <summary>Where the token for one action came from (feature 0036, AC-3).</summary>
internal enum TokenSource
{
    /// <summary>The user's git credential helper, through <c>git credential fill</c>.</summary>
    Helper,

    /// <summary>The token the user pasted, from the keychain.</summary>
    Saved,
}

/// <summary>
/// The token for one action on a host (feature 0036, AC-3; ADR 0076, point 3): the user's credential helper first, then the token
/// they pasted (<c>kind=host-token</c>, <c>id=&lt;host&gt;</c>, in the keychain only). One <see cref="TokenChain"/> per action: opening
/// one pull request, one checks wait, one round of merge checks. Logs codes, the source, the host and whether quiet only: never a token.
/// </summary>
internal sealed partial class HostTokens(IGitTool git, ISecretStore secrets, ILogger logger)
{
    /// <summary>The keychain kind a pasted host token is kept under.</summary>
    public const string SecretKind = "host-token";

    /// <summary>The label the keychain shows for a pasted token.</summary>
    public const string SecretLabel = "Saffron: GitHub token";

    private const string RepositorySuffix = ".git";

    /// <summary>The keychain item for <paramref name="host"/>'s pasted token.</summary>
    public static SecretKey KeyFor(string host) => new(SecretKind, host);

    /// <summary>Begins one action's tokens.</summary>
    /// <param name="place">Where the helper is asked, so it is the one the push uses; null: no helper is asked.</param>
    /// <param name="quiet">A check the user did not start: the helper is asked quietly and the keychain may not prompt.</param>
    public TokenChain Begin(CommitPlace? place, PullRequestRepository repository, bool quiet) => new(this, place, repository, quiet);

    /// <summary>
    /// The helper's token for the repository, or null. A cancelled fill cancels the action; any other outcome but <c>found</c> moves on to
    /// the saved token (AC-3), and is logged by its code.
    /// </summary>
    internal async Task<SecretText?> FromHelperAsync(CommitPlace place, PullRequestRepository repository, bool quiet, CancellationToken cancellationToken)
    {
        CredentialFill fill = await git.FillCredentialAsync(place, new CredentialRequest(repository.Host, repository.FullName + RepositorySuffix), quiet, cancellationToken)
            .ConfigureAwait(false);
        string code = fill is CredentialNotFound { Code: var notFound } ? notFound : CredentialCodes.Found;
        HelperAsked(logger, repository.Host, code, quiet);
        if (code == CredentialCodes.Cancelled)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        return fill is CredentialFound { Token: { IsEmpty: false } token } ? token : null;
    }

    /// <summary>The pasted token for <paramref name="host"/>, or null when there is none or the keychain could not be read.</summary>
    internal async Task<SecretText?> FromKeychainAsync(string host, bool quiet, CancellationToken cancellationToken)
    {
        SecretReadResult read = await secrets.GetAsync(KeyFor(host), quiet ? SecretPrompt.Never : SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false);
        SavedRead(logger, host, read switch
        {
            SecretFound => "found",
            SecretNotFound => "none",
            SecretUnavailable { Problem: var problem } => problem.ToString(),
            _ => "unknown",
        });
        return read is SecretFound { Value: { IsEmpty: false } value } ? value : null;
    }

    internal void Refused(string host, TokenSource source, string code) => TokenPassedOver(logger, host, source, code);

    [LoggerMessage(EventId = 1271, Level = LogLevel.Information, Message = "Host token from the credential helper for {Host}: {Code}, quiet {Quiet}")]
    private static partial void HelperAsked(ILogger logger, string host, string code, bool quiet);

    [LoggerMessage(EventId = 1272, Level = LogLevel.Information, Message = "Saved host token for {Host}: {Outcome}")]
    private static partial void SavedRead(ILogger logger, string host, string outcome);

    [LoggerMessage(EventId = 1273, Level = LogLevel.Information, Message = "Host {Host} refused the {Source} token: {Code}")]
    private static partial void TokenPassedOver(ILogger logger, string host, TokenSource source, string code);
}

/// <summary>
/// One action's tokens, in order (feature 0036, AC-3): the helper's, then, when the host refuses it, the saved one. A quiet action
/// (a check the user did not start) takes the saved one first and, with one, never asks the helper (infosec L-1). The token in hand
/// is kept for the action's further calls. Disposed when the action ends: it then holds no token.
/// </summary>
internal sealed class TokenChain : IDisposable
{
    private readonly HostTokens _tokens;
    private readonly CommitPlace? _place;
    private readonly PullRequestRepository _repository;
    private readonly bool _quiet;
    private SecretText? _current;
    private TokenSource? _next;
    private string? _lastRefusal;

    internal TokenChain(HostTokens tokens, CommitPlace? place, PullRequestRepository repository, bool quiet)
    {
        _tokens = tokens;
        _place = place;
        _repository = repository;
        _quiet = quiet;

        // Infosec over feature 0036, L-1: a check the user did not start takes the saved token first, and with one never asks the helper,
        // which is the user's program and may prompt (a gpg-agent-backed one can raise pinentry).
        _next = quiet ? TokenSource.Saved : TokenSource.Helper;
    }

    /// <summary>Where the token in hand came from; null when there is none.</summary>
    public TokenSource? Source { get; private set; }

    /// <summary>
    /// Runs <paramref name="call"/> with the token in hand, moving on from a token the host refused (<see cref="MovesOn"/>) to the next.
    /// With no token left, fails with the refusal that ended the chain, or <see cref="PullRequestCodes.NoToken"/> when there was none.
    /// </summary>
    public async Task<HostResult<T>> RunAsync<T>(Func<SecretText, CancellationToken, Task<HostResult<T>>> call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        while (true)
        {
            SecretText? token = await CurrentAsync(cancellationToken).ConfigureAwait(false);
            if (token is null)
            {
                return new HostFailed<T>(_lastRefusal ?? PullRequestCodes.NoToken);
            }

            HostResult<T> result = await call(token, cancellationToken).ConfigureAwait(false);
            if (result is not HostFailed<T> { Code: var code } || !MovesOn(code))
            {
                return result;
            }

            _tokens.Refused(_repository.Host, Source!.Value, code);
            _lastRefusal = code;
            _current = null;
            Source = null;
        }
    }

    /// <summary>A host code that says the token cannot be used here: the next one is tried.</summary>
    public static bool MovesOn(string code) => code is PullRequestCodes.TokenRefused or PullRequestCodes.NoAccess;

    public void Dispose()
    {
        _current = null;
        Source = null;
        _next = null;
    }

    /// <summary>The token in hand, or the next one in order; null when none is left.</summary>
    private async Task<SecretText?> CurrentAsync(CancellationToken cancellationToken)
    {
        while (_current is null && _next is TokenSource next)
        {
            _next = (next, _quiet) switch
            {
                (TokenSource.Helper, false) => TokenSource.Saved,
                (TokenSource.Saved, true) => TokenSource.Helper,
                _ => null,
            };
            _current = next switch
            {
                TokenSource.Helper when _place is not null => await _tokens.FromHelperAsync(_place, _repository, _quiet, cancellationToken).ConfigureAwait(false),
                TokenSource.Saved => await _tokens.FromKeychainAsync(_repository.Host, _quiet, cancellationToken).ConfigureAwait(false),
                _ => null,
            };
            Source = _current is null ? null : next;
            if (_quiet && Source == TokenSource.Saved)
            {
                _next = null;
            }
        }

        return _current;
    }
}
