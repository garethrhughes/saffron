using Saffron.Contracts.Common;

namespace Saffron.Contracts.Providers;

public readonly record struct ProviderId(string Value);

public enum ProviderConnection { NotConnected, Connected, CredentialRejected, SecretStoreUnavailable, SecretStoreLocked, RuntimeMissing, RuntimeNotTrusted }

/// <param name="Kind">Opaque id of the credential kind; pass it back to SaveCredentialAsync.</param>
/// <param name="Label">What the card calls it. It comes from the adapter.</param>
/// <param name="EntryHint">The entry field's placeholder, which may name the adapter's own tooling. It comes from the adapter.</param>
public sealed record CredentialCard(string Kind, string Label, string EntryHint, bool IsStored);

public enum RuntimeState { Found, Missing, Unusable }

/// <summary>Whether Saffron will start the pinned program (feature 0002, section 2). Only Trusted lets a turn start.</summary>
public enum RuntimeTrust { Trusted, NotChecked, Changed, Unsafe, Untested, PreflightFailed, UnsupportedPlatform }

/// <summary>A program on the user's machine the provider needs. Null on a provider that needs none.</summary>
/// <param name="IsTestedVersion">False when the version is outside the range the adapter was tested with (R-002).</param>
/// <param name="FoundPath">Where it was found on PATH, home folder as <c>~</c>; the card is the only place it is shown, and it is never logged.</param>
/// <param name="ResolvedPath">The file actually started, after every link; null when it is the found path.</param>
/// <param name="ProblemCode">The refusal or preflight code behind a state other than Trusted, for the card's detail line.</param>
/// <param name="CanAllowUntested">True when the card may offer "Use this version anyway" (O-2 b): the state is Untested.</param>
public sealed record RuntimeCard(
    string Name, RuntimeState State, string? Version, bool IsTestedVersion,
    string? FoundPath = null, string? ResolvedPath = null,
    RuntimeTrust Trust = RuntimeTrust.NotChecked, string? ProblemCode = null, bool CanAllowUntested = false);

public sealed record ModelChip(string Alias, bool IsDefault);

/// <param name="ModelFamily">What a reply's model line names the models by (DQ-17). It comes from the adapter; null: the provider's name.</param>
public sealed record ProviderCard(
    ProviderId Id, string Name, bool IsDefault, ProviderConnection Connection, SecretStoreProblem StoreProblem,
    CredentialCard Credential, RuntimeCard? Runtime, IReadOnlyList<ModelChip> Models, string? ModelFamily = null);

public enum CredentialSaveOutcome { Saved, Empty, Malformed, StoreUnavailable }

public sealed record CredentialSaveResult(CredentialSaveOutcome Outcome, SecretStoreProblem StoreProblem = SecretStoreProblem.None);
