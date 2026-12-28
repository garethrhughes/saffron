using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Common;
using Saffron.Contracts.Input;
using Saffron.Contracts.Providers;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Settings;

/// <summary>What the credential row offers at its right.</summary>
public enum CredentialRowMode
{
    /// <summary>A stored credential: "Replace token" and "Disconnect", as the frame draws.</summary>
    Stored,

    /// <summary>DQ-12: the label, then the field and "Save token" ("Cancel" too when replacing), then one line. A rejected token opens it (DQ-14).</summary>
    Entry,

    /// <summary>PLACEHOLDER (DQ-13): the keychain cannot be used: one button, or none.</summary>
    StoreProblem,
}

/// <summary>
/// One provider card (docs/design/ProvidersCard.dc.html): header, credential, Models, the program's row and the data
/// line. Every name on it comes from the card the engine sent. Git is Saffron's, not a provider's: it has a card of its
/// own under the providers (delta 2026-12-07, item 8).
/// </summary>
public sealed partial class ProviderCardViewModel(IProviderSettings settings, ProviderCard card, DialogPresenter? dialogs = null) : ObservableObject
{
    private const string KeptInKeychain = "Kept in your system keychain. Saffron never writes it to a file or a log.";
    private const string GoesToKeychain = "It goes to your system keychain.";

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
        ProviderConnection.RuntimeNotTrusted => RuntimeHeader(),
        _ => "Not connected",
    };

    /// <summary>The header when the program is what blocks: the program row's own status, so the two agree.</summary>
    private string RuntimeHeader()
    {
        string status = Card.Runtime is { } runtime ? RunSentences.RuntimeStatus(runtime) : "Not checked";
        return $"{RuntimeName} {char.ToLowerInvariant(status[0])}{status[1..]}";
    }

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
        : Card.Credential.IsStored && !IsReplacing && !IsRejected ? CredentialRowMode.Stored
        : CredentialRowMode.Entry;

    public bool ShowsStoredButtons => Mode == CredentialRowMode.Stored;

    public bool ShowsEntry => Mode == CredentialRowMode.Entry;

    public bool ShowsCancel => ShowsEntry && IsReplacing;

    /// <summary>
    /// The line under the field when something is wrong, in danger: a save that stored nothing, or the provider
    /// refusing the stored token (DQ-14, with the provider's name from the adapter). Empty otherwise.
    /// </summary>
    public string EntryProblem =>
        HasEntryError ? EntryError
        : IsRejected ? $"{Name} didn't accept this token. Paste a new one."
        : string.Empty;

    public bool HasEntryProblem => ShowsEntry && EntryProblem.Length > 0;

    /// <summary>DQ-12: otherwise the line says how to get the credential, with the adapter's command in Geist Mono.</summary>
    public bool ShowsHint => ShowsEntry && EntryProblem.Length == 0;

    public string HintLead => Card.Credential.SetupCommand is null ? $"Paste your {CredentialLabel} here. {GoesToKeychain}" : "Run ";

    public string HintCommand => Card.Credential.SetupCommand ?? string.Empty;

    public string HintTail => Card.Credential.SetupCommand is null ? string.Empty : $" in a terminal, then paste the token here. {GoesToKeychain}";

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

    /// <summary>
    /// Beside Ready, a version that was not tested and that the user chose to use anyway
    /// (O-2 b) says so. Every other state says it in the status and the sentence under the row.
    /// </summary>
    public string RuntimeNote => Card.Runtime is { State: RuntimeState.Found, Trust: RuntimeTrust.Trusted, IsTestedVersion: false }
        ? "not a version Saffron was tested with"
        : string.Empty;

    public bool HasRuntimeNote => RuntimeNote.Length > 0;

    /// <summary>The status at the right of the program row (feature 0002, section 2.6): Ready, or why not.</summary>
    public string RuntimeStatusText => Card.Runtime is { } runtime ? RunSentences.RuntimeStatus(runtime) : string.Empty;

    /// <summary>Only a trusted program that was found lets a turn start.</summary>
    public bool IsRuntimeReady => Card.Runtime is { State: RuntimeState.Found, Trust: RuntimeTrust.Trusted };

    /// <summary>DQ-29: a tick for Ready, a cross for every other state.</summary>
    public StatusMarkKind RuntimeMark => IsRuntimeReady ? StatusMarkKind.Done : StatusMarkKind.Stopped;

    /// <summary>
    /// Line 2: where it was found and, when that is a link, "→" and the file started, already shortened to <c>~</c> by
    /// the engine; for a program that was not found, where Saffron looked (DQ-14).
    /// </summary>
    public string RuntimePaths => Card.Runtime switch
    {
        { State: RuntimeState.Missing } => "Looked in your PATH",
        { FoundPath: { Length: > 0 } found, ResolvedPath: { Length: > 0 } resolved } when resolved != found => $"{found} → {resolved}",
        { FoundPath: { Length: > 0 } found } => found,
        _ => string.Empty,
    };

    public bool HasRuntimePaths => RuntimePaths.Length > 0;

    /// <summary>Line 3's sentence, for a program that is not ready.</summary>
    public string RuntimeSentence => Card.Runtime is { } runtime && !IsRuntimeReady ? RunSentences.ForRuntime(runtime) : string.Empty;

    /// <summary>Line 3 (the sentence and Check again) is drawn only when the program is not ready.</summary>
    public bool ShowsRuntimeProblem => HasRuntime && !IsRuntimeReady;

    /// <summary>Check again, or Check now for a version not yet checked; none for Not supported here (delta 2026-12-07).</summary>
    public string RuntimeCheckText => Card.Runtime is { } runtime && !IsRuntimeReady ? RunSentences.RuntimeCheck(runtime) : string.Empty;

    public bool ShowsRuntimeCheck => RuntimeCheckText.Length > 0;

    /// <summary>"Use this version anyway" (O-2 b): only for an untested version the engine says may be allowed.</summary>
    public bool ShowsAllowUntested => Card.Runtime is { Trust: RuntimeTrust.Untested, CanAllowUntested: true };

    /// <summary>
    /// "Use this version anyway" on Unexpected file (ADR 0060): its own button, drawn as the Untested one (DQ-29), only for a
    /// set of files the engine says may be allowed (D-16).
    /// </summary>
    public bool ShowsAllowUnexpectedFile => Card.Runtime is { Trust: RuntimeTrust.UnexpectedFile, CanAllowUntested: true, UnexpectedFileSet: not null };

    /// <summary>"Check again": the user's action that re-resolves the program (R-020). The new state arrives as a card.</summary>
    [RelayCommand]
    public Task CheckRuntimeAgainAsync() => Task.Run(() => settings.ResolveRuntimeAsync(Id, CancellationToken.None));

    /// <summary>"Use this version anyway": allows the pinned untested version once its preflight passes. The new state arrives as a card.</summary>
    [RelayCommand]
    public Task AllowUntestedRuntimeAsync() => Task.Run(() => settings.AllowUntestedRuntimeAsync(Id, CancellationToken.None));

    /// <summary>
    /// "Use this version anyway" on Unexpected file (ADR 0060): allows the set of files this card shows, and no other (D-16):
    /// the engine allows nothing if its set has changed since. The new state arrives as a card.
    /// </summary>
    [RelayCommand]
    public Task AllowUnexpectedFileAsync()
    {
        string? shown = Card.Runtime?.UnexpectedFileSet;
        return shown is null ? Task.CompletedTask : Task.Run(() => settings.AllowUnexpectedFileAsync(Id, shown, CancellationToken.None));
    }

    /// <summary>What running a thread sends, and to whom (PIA 0001, condition 3).</summary>
    public string DataLine => $"Running a thread sends its messages, tool results and the files the agent reads to {Name}.";

    private bool IsRejected => Card.Connection == ProviderConnection.CredentialRejected;

    private bool IsLocked => Card.StoreProblem == SecretStoreProblem.Locked || Card.Connection == ProviderConnection.SecretStoreLocked;

    private bool HasStoreProblem => Card.StoreProblem != SecretStoreProblem.None
        || Card.Connection is ProviderConnection.SecretStoreUnavailable or ProviderConnection.SecretStoreLocked;

    public void Update(ProviderCard card) => Card = card;

    /// <summary>Feature 0046: which model answers approvals in the threads where the user switches that on. Only at a provider whose adapter can ask one.</summary>
    public bool HasAnswers => Card.Checker is not null;

    public string AnswersLabel { get; } = AnswerSentences.SettingLabel;

    public string AnswersDetail { get; } = AnswerSentences.SettingDetail;

    /// <summary>The one that answers now, in Geist Mono; or that there is none.</summary>
    public string AnswersModel => Card.Checker?.Current?.Name ?? AnswerSentences.SettingNone;

    public bool HasAnswersModel => Card.Checker?.Current is not null;

    /// <summary>What is known of it: that it passed Saffron's test, and when, or that it wasn't tested.</summary>
    public string AnswersStanding => Card.Checker?.Current is { } model ? AnswerSentences.Standing(model) + "." : string.Empty;

    /// <summary>It answers without a passed test, which the row says in the warning colour.</summary>
    public bool AnswersUntested => Card.Checker?.Current is { Standing: not CheckerStanding.Passed };

    public string AnswersName => $"{AnswersLabel}, {AnswersModel}";

    /// <summary>What became of the last choice, when it wasn't taken.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnswersProblem))]
    public partial string AnswersProblem { get; private set; } = string.Empty;

    public bool HasAnswersProblem => AnswersProblem.Length > 0;

    public PopoverList AnswersMenu { get; } = new();

    [ObservableProperty]
    public partial bool IsAnswersMenuOpen { get; private set; }

    [RelayCommand]
    private void ToggleAnswersMenu()
    {
        if (IsAnswersMenuOpen || Card.Checker is not { } answers)
        {
            CloseAnswersMenu();
            return;
        }

        AnswersMenu.Show(AnswersLabel, answers.Models.Select(model => PopoverItem.Option(
            model.Name, new AsyncRelayCommand(() => ChooseAnswersAsync(model)), isCurrent: model.Alias == answers.Chosen, isLiteral: true,
            detail: AnswerSentences.Standing(model) + ".", detailIsWarning: model.Standing != CheckerStanding.Passed, isEnabled: model.Standing != CheckerStanding.Failed)),
            width: Design.Metrics.Popover.AgentListWidth);
        IsAnswersMenuOpen = true;
        _answersEscape ??= dialogs?.Keyboard.Register(new KeyChord(KeyModifiers.None, KeyNames.Escape), () =>
        {
            if (!IsAnswersMenuOpen)
            {
                return false;
            }

            CloseAnswersMenu();
            AnswersMenuEscaped?.Invoke();
            return true;
        });
    }

    private IDisposable? _answersEscape;

    /// <summary>Escape closed the list: the view gives the row's button the focus back.</summary>
    internal Action? AnswersMenuEscaped { get; set; }

    [RelayCommand]
    private void CloseAnswersMenu()
    {
        IsAnswersMenuOpen = false;
        AnswersMenu.Clear();
        _answersEscape?.Dispose();
        _answersEscape = null;
    }

    /// <summary>A press of the user's on one of the models. "Warned" is said only of one they went on with after the warning; the choice is as it was otherwise.</summary>
    private async Task ChooseAnswersAsync(CheckerModelCard model)
    {
        CloseAnswersMenu();
        AnswersProblem = string.Empty;
        if (model.Alias == Card.Checker?.Chosen)
        {
            return;
        }

        bool warned = false;
        if (model.Standing != CheckerStanding.Passed)
        {
            if (dialogs is null || await dialogs.ShowAsync(AnswerSentences.Warning(model)).ConfigureAwait(true) != AnswerSentences.UseButton)
            {
                return;
            }

            warned = true;
        }

        CheckerModelChange change = await Task.Run(() => settings.SetCheckerModelAsync(Id, model.Alias, warned, CancellationToken.None)).ConfigureAwait(true);
        AnswersProblem = change switch
        {
            CheckerModelChange.Set => string.Empty,
            CheckerModelChange.NotSaved => AnswerSentences.SettingNotSaved,
            CheckerModelChange.NotOffered => AnswerSentences.SettingNotOffered,
            _ => AnswerSentences.SettingChanged,
        };
    }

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

    partial void OnEntryErrorChanged(string value) => OnPropertyChanged(string.Empty);
}
