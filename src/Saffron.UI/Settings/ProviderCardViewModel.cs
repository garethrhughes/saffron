using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.UI.Controls;

namespace Saffron.UI.Settings;

/// <summary>What the credential row offers at its right.</summary>
public enum CredentialRowMode
{
    /// <summary>A stored credential: "Replace token" and "Disconnect", as the frame draws.</summary>
    Stored,

    /// <summary>PLACEHOLDER (DQ-12): the field and "Save token"; "Cancel" too when replacing.</summary>
    Entry,

    /// <summary>PLACEHOLDER (DQ-13): the keychain cannot be used: one button, or none.</summary>
    StoreProblem,
}

/// <summary>
/// One provider card (docs/design/Providers.dc.html, section "pv-anthropic") with the rows slice 1 adds
/// below the frame's. Every name on it comes from the card the engine sent.
/// </summary>
public sealed partial class ProviderCardViewModel(IProviderSettings settings, ProviderCard card) : ObservableObject
{
    private const string KeptInKeychain = "Kept in your system keychain. Saffron never writes it to a file or a log.";

    public ProviderId Id { get; } = card.Id;

    [ObservableProperty]
    public partial ProviderCard Card { get; private set; } = card;

    /// <summary>What is in the field. It is handed to the engine as a secret on save and cleared; nothing else reads it.</summary>
    [ObservableProperty]
    public partial string TokenText { get; set; } = string.Empty;

    /// <summary>The one line under the field after a save that stored nothing.</summary>
    [ObservableProperty]
    public partial string EntryError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsReplacing { get; private set; }

    public string Name => Card.Name;

    public bool IsDefault => Card.IsDefault;

    public string CredentialLabel => Card.Credential.Label;

    public string EntryHint => Card.Credential.EntryHint;

    public IReadOnlyList<ModelChip> Models => Card.Models;

    public bool HasEntryError => EntryError.Length > 0;

    /// <summary>The status at the right of the card's header.</summary>
    public string StatusText => Card.Connection switch
    {
        ProviderConnection.Connected => "Connected",
        ProviderConnection.CredentialRejected => "Token rejected",
        ProviderConnection.SecretStoreUnavailable => "Keychain unavailable",
        ProviderConnection.SecretStoreLocked => "Keychain locked",
        ProviderConnection.RuntimeMissing => $"{RuntimeName} not found",
        ProviderConnection.RuntimeNotTrusted => $"{RuntimeName} not checked",
        _ => "Not connected",
    };

    public StatusMarkKind StatusMark => Card.Connection switch
    {
        ProviderConnection.Connected => StatusMarkKind.Done,
        ProviderConnection.NotConnected => StatusMarkKind.Waiting,
        _ => StatusMarkKind.Stopped,
    };

    public bool IsStatusOk => Card.Connection == ProviderConnection.Connected;

    public bool IsStatusDanger => StatusMark == StatusMarkKind.Stopped;

    public bool IsStatusNeutral => !IsStatusOk && !IsStatusDanger;

    public CredentialRowMode Mode =>
        HasStoreProblem ? CredentialRowMode.StoreProblem
        : Card.Credential.IsStored && !IsReplacing ? CredentialRowMode.Stored
        : CredentialRowMode.Entry;

    public bool ShowsStoredButtons => Mode == CredentialRowMode.Stored;

    public bool ShowsEntry => Mode == CredentialRowMode.Entry;

    public bool ShowsCancel => ShowsEntry && IsReplacing;

    /// <summary>The credential's second line sits beside the buttons, as the frame draws it, except in entry mode.</summary>
    public bool ShowsDetailBeside => !ShowsEntry;

    /// <summary>The credential row's second line: where the credential is kept, or why it cannot be (section 5.3).</summary>
    public string CredentialDetail =>
        !HasStoreProblem ? KeptInKeychain
        : IsLocked ? $"Your keychain is locked. Unlock it to use your {CredentialLabel}."
        : Card.StoreProblem == SecretStoreProblem.NotSupportedOnThisPlatform ? "Keeping a token isn't built for this operating system yet."
        : "Saffron can't reach a system keychain on this computer, so it has nowhere to keep your token. Start a Secret Service provider such as GNOME Keyring or KWallet, then try again. Saffron never keeps a token in a file.";

    public string StoreButtonText => IsLocked ? "Unlock" : "Try again";

    public bool ShowsStoreButton => HasStoreProblem && Card.StoreProblem != SecretStoreProblem.NotSupportedOnThisPlatform;

    public bool HasRuntime => Card.Runtime is not null;

    public string RuntimeName => Card.Runtime?.Name ?? string.Empty;

    /// <summary>The program's version, drawn in Geist Mono; empty when it was not found.</summary>
    public string RuntimeVersion => Card.Runtime is { State: RuntimeState.Found, Version: { } version } ? version : string.Empty;

    public bool HasRuntimeVersion => RuntimeVersion.Length > 0;

    /// <summary>PLACEHOLDER (DQ-14): what the program's row says beside or in place of the version.</summary>
    public string RuntimeNote => Card.Runtime switch
    {
        null => string.Empty,
        { State: RuntimeState.Missing } => "Not found on your PATH",
        { State: RuntimeState.Unusable } => "Found, but it could not be run",
        { IsTestedVersion: false } => "not a version Saffron was tested with",
        _ => string.Empty,
    };

    public bool HasRuntimeNote => RuntimeNote.Length > 0;

    /// <summary>What running a thread sends, and to whom (PIA 0001, condition 3).</summary>
    public string DataLine => $"Running a thread sends its messages, tool results and the files the agent reads to {Name}.";

    private bool IsLocked => Card.StoreProblem == SecretStoreProblem.Locked || Card.Connection == ProviderConnection.SecretStoreLocked;

    private bool HasStoreProblem => Card.StoreProblem != SecretStoreProblem.None
        || Card.Connection is ProviderConnection.SecretStoreUnavailable or ProviderConnection.SecretStoreLocked;

    public void Update(ProviderCard card) => Card = card;

    /// <summary>Hands the field's text to the engine as a secret. The field is cleared whenever nothing more can be done with it.</summary>
    [RelayCommand]
    public async Task SaveAsync()
    {
        SecretText secret = new(TokenText);
        CredentialSaveResult result = await Task.Run(() => settings.SaveCredentialAsync(Id, Card.Credential.Kind, secret, CancellationToken.None)).ConfigureAwait(true);
        switch (result.Outcome)
        {
            case CredentialSaveOutcome.Saved:
                TokenText = string.Empty;
                EntryError = string.Empty;
                IsReplacing = false;
                break;
            case CredentialSaveOutcome.Empty:
                EntryError = $"Paste your {CredentialLabel} first.";
                break;
            case CredentialSaveOutcome.Malformed:
                EntryError = $"That doesn't look like a {CredentialLabel}.";
                break;
            default:
                // The keychain went away: there is nowhere to put the text, so it is not kept in the field either.
                TokenText = string.Empty;
                EntryError = string.Empty;
                break;
        }
    }

    [RelayCommand]
    private void Replace()
    {
        EntryError = string.Empty;
        IsReplacing = true;
    }

    [RelayCommand]
    private void CancelReplace()
    {
        TokenText = string.Empty;
        EntryError = string.Empty;
        IsReplacing = false;
    }

    /// <summary>Deletes the keychain item. Threads keep their history.</summary>
    [RelayCommand]
    public Task DisconnectAsync() => Task.Run(() => settings.DisconnectAsync(Id, CancellationToken.None));

    /// <summary>"Try again", or "Unlock", which lets the keychain show its prompt.</summary>
    [RelayCommand]
    public Task RetryStoreAsync()
    {
        bool mayPrompt = IsLocked;
        return Task.Run(() => settings.RefreshAsync(Id, mayPrompt, CancellationToken.None));
    }

    // Everything the card draws is derived from these three, so one change refreshes every binding.
    partial void OnCardChanged(ProviderCard value) => OnPropertyChanged(string.Empty);

    partial void OnIsReplacingChanged(bool value) => OnPropertyChanged(string.Empty);

    partial void OnEntryErrorChanged(string value) => OnPropertyChanged(nameof(HasEntryError));
}
