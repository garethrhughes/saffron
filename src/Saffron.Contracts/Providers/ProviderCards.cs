using Saffron.Contracts.Common;

namespace Saffron.Contracts.Providers;

public readonly record struct ProviderId(string Value);

public enum ProviderConnection { NotConnected, Connected, CredentialRejected, SecretStoreUnavailable, SecretStoreLocked, RuntimeMissing }

/// <param name="Kind">Opaque id of the credential kind; pass it back to SaveCredentialAsync.</param>
/// <param name="Label">What the card calls it. It comes from the adapter.</param>
/// <param name="EntryHint">The entry field's placeholder, which may name the adapter's own tooling. It comes from the adapter.</param>
public sealed record CredentialCard(string Kind, string Label, string EntryHint, bool IsStored);

public enum RuntimeState { Found, Missing, Unusable }

/// <summary>A program on the user's machine the provider needs. Null on a provider that needs none.</summary>
/// <param name="IsTestedVersion">False when the version is outside the range the adapter was tested with (R-002).</param>
public sealed record RuntimeCard(string Name, RuntimeState State, string? Version, bool IsTestedVersion);

public sealed record ModelChip(string Alias, bool IsDefault);

public sealed record ProviderCard(
    ProviderId Id, string Name, bool IsDefault, ProviderConnection Connection, SecretStoreProblem StoreProblem,
    CredentialCard Credential, RuntimeCard? Runtime, IReadOnlyList<ModelChip> Models);

public enum CredentialSaveOutcome { Saved, Empty, Malformed, StoreUnavailable }

public sealed record CredentialSaveResult(CredentialSaveOutcome Outcome, SecretStoreProblem StoreProblem = SecretStoreProblem.None);
