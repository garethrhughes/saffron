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

    /// <summary>Looks again for the runtime and the keychain. <paramref name="mayPrompt"/> lets the keychain show its unlock prompt.</summary>
    Task RefreshAsync(ProviderId provider, bool mayPrompt, CancellationToken cancellationToken);
}
