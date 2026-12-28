using Saffron.Contracts.Common;

namespace Saffron.Contracts.Providers;

public readonly record struct ProviderId(string Value);

public enum ProviderConnection { NotConnected, Connected, CredentialRejected, SecretStoreUnavailable, SecretStoreLocked, RuntimeMissing, RuntimeNotTrusted }

/// <param name="Kind">Opaque id of the credential kind; pass it back to SaveCredentialAsync.</param>
/// <param name="Label">What the card calls it. It comes from the adapter.</param>
/// <param name="EntryHint">The entry field's placeholder, which may name the adapter's own tooling. It comes from the adapter.</param>
/// <param name="SetupCommand">
/// The command the user runs to get the credential, drawn in Geist Mono in the line under the field (DQ-12); null when
/// the adapter has none. It comes from the adapter.
/// </param>
public sealed record CredentialCard(string Kind, string Label, string EntryHint, bool IsStored, string? SetupCommand = null);

public enum RuntimeState { Found, Missing, Unusable }

/// <summary>
/// Whether Saffron will start the pinned program (feature 0002, section 2). Only Trusted lets a turn start.
/// Blocked: the preflight showed this version would load a project's own files (DQ-56); only another version helps.
/// Script and NoVersion: refused, and worded on their own, as git's are (slice 3's code review, design answers M-2).
/// </summary>
public enum RuntimeTrust
{
    Trusted,
    NotChecked,
    Changed,
    Unsafe,
    Untested,
    PreflightFailed,
    UnsupportedPlatform,
    Blocked,

    /// <summary>Refused: the program found is a script, not a program (DQ-125).</summary>
    Script,

    /// <summary>Refused: the program found didn't answer with its version (DQ-126).</summary>
    NoVersion,

    /// <summary>
    /// The preflight's test run left a file Saffron doesn't expect, and loaded none of the project's own files (feature
    /// 0017, ADR 0060). The user may use this version anyway; the card names the file.
    /// </summary>
    UnexpectedFile,
}

/// <summary>A program on the user's machine the provider needs. Null on a provider that needs none.</summary>
/// <param name="IsTestedVersion">False when the version is outside the range the adapter was tested with (R-002).</param>
/// <param name="FoundPath">Where it was found on PATH, home folder as <c>~</c>; the card is the only place it is shown, and it is never logged.</param>
/// <param name="ResolvedPath">The file actually started, after every link; null when it is the found path.</param>
/// <param name="ProblemCode">The refusal or preflight code behind a state other than Trusted, for the card's detail line.</param>
/// <param name="CanAllowUntested">
/// True when the card may offer "Use this version anyway": the state is Untested (O-2 b) or Unexpected file (ADR 0060).
/// </param>
/// <param name="TestedVersion">The version the adapter was tested with, for the Not a tested version sentence (DQ-29); null when it names none.</param>
/// <param name="ProjectFiles">
/// The adapter's words for the project files a Blocked version would load, such as a product's instruction and
/// settings files (DQ-56); null when it gives none. It comes from the adapter.
/// </param>
/// <param name="UnexpectedFile">
/// For Unexpected file, the first file the test run added, relative to Saffron's test folder, with hidden characters
/// already drawn visibly and a long path cut in its middle by the engine (feature 0017, AC-8); null otherwise.
/// </param>
/// <param name="UnexpectedFileMore">For Unexpected file, how many more files the run added; 0 otherwise.</param>
/// <param name="UnexpectedFileSet">
/// For Unexpected file, the engine's name for the whole set of files shown, which "Use this version anyway" hands back so
/// only that set is allowed (D-11, D-16); null otherwise.
/// </param>
public sealed record RuntimeCard(
    string Name, RuntimeState State, string? Version, bool IsTestedVersion,
    string? FoundPath = null, string? ResolvedPath = null,
    RuntimeTrust Trust = RuntimeTrust.NotChecked, string? ProblemCode = null, bool CanAllowUntested = false,
    string? TestedVersion = null, string? ProjectFiles = null, string? UnexpectedFile = null, int UnexpectedFileMore = 0,
    string? UnexpectedFileSet = null);

public sealed record ModelChip(string Alias, bool IsDefault);

/// <param name="ModelFamily">What a reply's model line names the models by (DQ-17). It comes from the adapter; null: the provider's name.</param>
/// <param name="AccountName">What the user has an account with, as the adapter writes it ("Connect … to start", DQ-15); null when it is <paramref name="Name"/>.</param>
public sealed record ProviderCard(
    ProviderId Id, string Name, bool IsDefault, ProviderConnection Connection, SecretStoreProblem StoreProblem,
    CredentialCard Credential, RuntimeCard? Runtime, IReadOnlyList<ModelChip> Models, string? ModelFamily = null, string? AccountName = null)
{
    /// <summary>Feature 0046: which model answers approvals here; null where the provider can't make such a call.</summary>
    public CheckerCard? Checker { get; init; }
}

public enum CredentialSaveOutcome { Saved, Empty, Malformed, StoreUnavailable }

public sealed record CredentialSaveResult(CredentialSaveOutcome Outcome, SecretStoreProblem StoreProblem = SecretStoreProblem.None);
