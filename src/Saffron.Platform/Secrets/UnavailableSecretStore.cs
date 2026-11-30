using Saffron.Contracts.Common;
using Saffron.Core.Secrets;

namespace Saffron.Platform.Secrets;

/// <summary>
/// The secret store of a platform whose keychain code is not built yet (feature brief 0001, section 5.4:
/// Windows and macOS in slice 1). It fails closed: every call says the platform is not supported, nothing is
/// kept anywhere, and so no provider can be connected. It is not a fallback store, and there is none.
/// </summary>
public sealed class UnavailableSecretStore : ISecretStore
{
    public Task<SecretPresence> ExistsAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) =>
        Task.FromResult<SecretPresence>(new SecretPresenceUnknown(SecretStoreProblem.NotSupportedOnThisPlatform));

    public Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) =>
        Task.FromResult<SecretReadResult>(new SecretUnavailable(SecretStoreProblem.NotSupportedOnThisPlatform));

    public Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken) =>
        Task.FromResult(SecretStoreProblem.NotSupportedOnThisPlatform);

    public Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) =>
        Task.FromResult(SecretStoreProblem.NotSupportedOnThisPlatform);
}
