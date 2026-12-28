using Saffron.Contracts.Common;

namespace Saffron.Contracts.Providers;

public interface IProviderSettings
{
    /// <summary>The whole list each time something changes. Small, so there are no deltas.</summary>
    IAsyncEnumerable<IReadOnlyList<ProviderCard>> ObserveAsync(CancellationToken cancellationToken);

    /// <summary>Stores the credential in the keychain and nowhere else. May show the keychain's unlock prompt.</summary>
    Task<CredentialSaveResult> SaveCredentialAsync(ProviderId provider, string credentialKind, SecretText value, CancellationToken cancellationToken);

    /// <summary>Deletes the keychain item. Threads keep their history.</summary>
    Task<SecretStoreProblem> DisconnectAsync(ProviderId provider, CancellationToken cancellationToken);

    /// <summary>Looks again in the keychain. <paramref name="mayPrompt"/> lets the keychain show its unlock prompt. It does not touch the runtime (feature 0002, section 2.2): that is ResolveRuntimeAsync.</summary>
    Task RefreshAsync(ProviderId provider, bool mayPrompt, CancellationToken cancellationToken);

    /// <summary>"Check again": searches PATH afresh, applies every refusal, and runs the preflight on a tested version (feature 0002, section 2.2).</summary>
    Task ResolveRuntimeAsync(ProviderId provider, CancellationToken cancellationToken);

    /// <summary>"Use this version anyway" (O-2 b): allows the pinned untested version, for that pin only, once its preflight passes.</summary>
    Task AllowUntestedRuntimeAsync(ProviderId provider, CancellationToken cancellationToken);

    /// <summary>
    /// "Use this version anyway" on Unexpected file (ADR 0060): for the pinned program only, and only for the set of files
    /// the card showed (<paramref name="shownSet"/>, its <c>UnexpectedFileSet</c>), a preflight whose only failure is that
    /// set counts as passed. Nothing is allowed when the card's set is no longer the engine's. Any other signal still fails
    /// it; a new pin, another set or any other failure clears it.
    /// </summary>
    Task AllowUnexpectedFileAsync(ProviderId provider, string shownSet, CancellationToken cancellationToken);

    /// <summary>
    /// Feature 0046, AC-9: the user chose the model that answers approvals at this provider. Only their own press may call it.
    /// </summary>
    /// <param name="model">Its alias, as the provider lists it.</param>
    /// <param name="warned">They went on after the warning that it hasn't passed Saffron's test.</param>
    Task<CheckerModelChange> SetCheckerModelAsync(ProviderId provider, string model, bool warned, CancellationToken cancellationToken);

    /// <summary>
    /// The Git line (feature 0004, section 9.6; X2c-I2): what was found of Saffron's git. With <paramref name="findAgain"/>
    /// ("Check again"), git is searched for on PATH and checked afresh first (section 3.1); otherwise the answer is the
    /// one from the start or the last check.
    /// </summary>
    Task<GitCard> CheckGitAsync(bool findAgain, CancellationToken cancellationToken);

    /// <summary>
    /// "Use this git anyway" (R-051): for an <see cref="GitState.Unconfirmed"/> git, remembers the user's say-so for that
    /// binary (its path, version and content) and checks git again with it. Any other git is answered as it is.
    /// </summary>
    Task<GitCard> AllowGitAsync(CancellationToken cancellationToken);

    /// <summary>
    /// "Stop using it" (DQ-105): for a git that runs because the user chose it, forgets that say-so and checks git again
    /// without it, so an older git waits for one again. Any other git is answered as it is.
    /// </summary>
    Task<GitCard> WithdrawGitAsync(CancellationToken cancellationToken);
}
