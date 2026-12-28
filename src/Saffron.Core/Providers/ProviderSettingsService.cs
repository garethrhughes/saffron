using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Hosting;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Threads;

namespace Saffron.Core.Providers;

/// <summary>
/// What is known about the one provider: whether its pinned runtime may be started, whether a credential is in
/// the keychain, and whether the provider last refused it. The Providers screen, the side panel's footer and
/// every composer's block are read from here (feature brief 0001, sections 4.4 and 5.3). The credential itself
/// is never held: only whether one is stored.
///
/// The runtime (feature 0002, section 2): resolved from PATH once, automatically, at the first start with no
/// <c>provider.&lt;id&gt;.runtime</c> setting (D-5), and afterwards only on "Check again". Every start re-reads the
/// pinned file's identity (CheckRuntime, which starts nothing). A preflight runs right after a resolution whose
/// version is tested, and before the first turn whenever the stored result is not a pass for the adapter's
/// current contract version; one at a time, a second caller awaiting the first's result. Only Trusted lets a
/// turn start.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "_gitGate and _authGate are SemaphoreSlims whose wait handles are never asked for, so they hold nothing to free; disposing one under a caller still waiting would throw.")]
internal sealed partial class ProviderSettingsService(
    IProvider provider, ISecretStore secrets, IThreadStore store, EngineLifecycle lifecycle, TimeProvider time, string? homeDirectory, IGitTool git,
    ILogger<ProviderSettingsService> logger) : IProviderSettings
{
    public const string RuntimeMissingCode = "runtime_missing";
    public const string RuntimeChangedCode = "runtime_changed";
    public const string UntestedCode = "untested_version";
    public const string UnsupportedPlatformCode = "refused_unsupported_platform";
    public const string PreflightThrewCode = "preflight_exception";

    private const string AuthRejected = "rejected";
    private const string AuthOk = "ok";

    // What _storedAuth holds when the stored setting could not be read: any result written next replaces it (infosec C-5).
    private const string AuthUnreadable = "unreadable";
    private const string RefusedPrefix = "refused_";
    private const string ChangedDuringCheckCode = "refused_changed_during_check";

    private readonly Lock _gate = new();

    // L-1 (infosec review of the third round): Check again, Use this git anyway and Stop using it, from the setting's
    // read or write to git's answer, one at a time, so a stale resolve or a second press cannot undo a later one.
    private readonly SemaphoreSlim _gitGate = new(1, 1);

    /// <summary>Where a caller says it has begun to wait, for tests (feature 0014).</summary>
    public Hosting.EngineSignals Signals { get; init; } = new();

    // Resolves finished under _gitGate: a press made before the last of them was made on an answer that is gone.
    private long _gitResolves;
    // SetRejectedAsync, one change at a time: the store is told before anything shows it, and a change made while
    // another is on its way to the store waits for it, so it decides against what the first left (review of 6265a92).
    private readonly SemaphoreSlim _authGate = new(1, 1);
    private readonly Broadcaster<IReadOnlyList<ProviderCard>> _cards = new();
    private readonly CredentialKind _credential = provider.Credentials.Kinds[0];
    private IReadOnlyList<ModelInfo> _models = [];
    private bool _stored;
    private SecretStoreProblem _storeProblem;
    private bool _rejected;

    // The status the auth setting holds as far as this run knows: read at start, then each value written. Null: none stored.
    private string? _storedAuth;

    // The keychain was last seen without the credential, so the next one seen there is a new one (review of 4a16e1f, 7).
    private bool _seenAbsent;

    // Looks at the keychain, numbered as they are asked; and the newest whose answer has been taken. Answers can come back
    // in another order than they were asked in: one older than the answer already taken is out of date (re-review of 1b0a3ac, 4),
    // unless the one taken could not see into the keychain and this one could (_takenUnknown; review of d126f50, Minor).
    private long _looksAsked;
    private long _lookTaken;
    private bool _takenUnknown;

    // The first look asked after the last save or removal: every look below it saw the keychain before that change and is
    // dropped whatever the answer taken since (infosec L-1). Kept apart from _lookTaken, which a later "locked" moves on.
    private long _lookFloor;

    // Which credential is stored: one more each time one is saved or removed, or one is seen back in the keychain after it
    // was seen gone. A turn records it when it is approved.
    private long _credentialGeneration;

    private RuntimeSetting? _runtime;

    /// <summary>The last resolution made in this run, for the paths and version of one that was refused (the setting keeps no path then).</summary>
    private RuntimeResolution? _resolution;

    /// <summary>What CheckRuntime last said about the pin: null when it may be started.</summary>
    private string? _checkCode;

    /// <summary>What the adapter refused at spawn that the pin check does not see (managed settings); cleared by a resolution.</summary>
    private string? _spawnRefusal;

    private Task<PreflightResult>? _preflight;
    private RuntimePin? _preflightPin;

    /// <summary>Raised after anything a composer, the footer or a card shows has changed.</summary>
    public event Action? Changed;

    /// <summary>The model that answers approvals here (feature 0046); set once, as the engine is made.</summary>
    public CheckerModels? Checker { get; set; }

    public CredentialKind Credential => _credential;

    public string ProviderName => provider.DisplayName;

    public string DefaultModelAlias
    {
        get
        {
            lock (_gate)
            {
                return (_models.FirstOrDefault(model => model.IsDefault) ?? _models[0]).Alias;
            }
        }
    }

    /// <summary>The pinned program a turn is given (TurnRequest.Runtime), or null when nothing is pinned.</summary>
    public RuntimePin? Pin
    {
        get
        {
            lock (_gate)
            {
                return _runtime?.Pin;
            }
        }
    }

    /// <summary>Why a message cannot be sent now, as far as the provider goes. A busy thread is the thread's own reason.</summary>
    public SendBlock Block
    {
        get
        {
            lock (_gate)
            {
                return BlockNow();
            }
        }
    }

    /// <summary>
    /// Everything a queue held by the provider may be waiting on (feature 0037, AC-4), read together, so the queue's loop can tell a
    /// change that may let it go from one that cannot, a look of its own among them.
    /// </summary>
    public QueueGate QueueGate
    {
        get
        {
            GitAvailability found = git.Availability;
            lock (_gate)
            {
                RuntimeView runtime = Evaluate();
                return new QueueGate(BlockNow(), _runtime?.Pin, runtime.Trust, runtime.Code, runtime.PreflightDue, _runtime?.WorktreeIsolationChecked == true, found);
            }
        }
    }

    public ProviderFooter Footer
    {
        get
        {
            lock (_gate)
            {
                return new ProviderFooter(provider.DisplayName, _credential.Label, Connection());
            }
        }
    }

    private string AuthKey => "provider." + provider.Id.Value + ".auth";

    private string RuntimeKey => "provider." + provider.Id.Value + ".runtime";

    /// <summary>The user's "Use this git anyway" for one git binary (R-051).</summary>
    private const string GitConsentKey = "git.consent";

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ModelInfo> models = await provider.ModelsAsync(cancellationToken).ConfigureAwait(false);
        string? authJson = await store.ReadSettingAsync(AuthKey, cancellationToken).ConfigureAwait(false);
        AuthSetting? auth = ReadAuth(authJson);
        RuntimeSetting? runtime = ReadRuntime(await store.ReadSettingAsync(RuntimeKey, cancellationToken).ConfigureAwait(false));
        lock (_gate)
        {
            _models = models;
            _rejected = auth?.Status == AuthRejected;
            _storedAuth = authJson is null ? null : auth?.Status ?? AuthUnreadable;
        }

        if (runtime is null)
        {
            // D-5: nothing pinned yet (the first start of a 2a build): the one automatic PATH search.
            await ResolveCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Every later start: the pinned file is looked at again, its content hash taken again (R-024), and PATH is not searched.
            string? code = runtime.Pin is null ? null : provider.VerifyRuntime(runtime.Pin);
            lock (_gate)
            {
                _runtime = runtime;
                _checkCode = code;
            }

            LogRuntime();
        }

        await RefreshCoreAsync(SecretPrompt.Never, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Before a turn: looks in the keychain again, without a prompt, and when nothing else blocks and the
    /// preflight is due for the pin and contract, runs it and waits for it. Starts nothing otherwise.
    /// </summary>
    public async Task<RuntimeApproval> RecheckAsync(CancellationToken cancellationToken)
    {
        await RefreshCoreAsync(SecretPrompt.Never, cancellationToken).ConfigureAwait(false);
        RuntimePin? due;
        lock (_gate)
        {
            due = Connection() == ProviderConnection.Connected && Evaluate() is { PreflightDue: true } ? _runtime!.Pin : null;
        }

        if (due is not null)
        {
            await PreflightOnceAsync(due).WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        // Infosec F9: the pin is read with the block, under one lock, and the turn runs that pin and no other.
        lock (_gate)
        {
            SendBlock block = BlockNow();
            RuntimePin? pin = block == SendBlock.None && Evaluate().Trust == RuntimeTrust.Trusted ? _runtime?.Pin : null;
            if (block == SendBlock.None && pin is null)
            {
                // The second review: nothing blocks, yet no pin may be approved (the pin changed while its preflight
                // ran, or another is still due). The send is refused here, not handed to the adapter with no pin.
                block = SendBlock.RuntimeNotTrusted;
            }

            return new RuntimeApproval(block, pin, pin is not null && !provider.IsTestedVersion(pin.Version) && _runtime!.UntestedAllowed, _credentialGeneration);
        }
    }

    /// <summary>
    /// Before a New worktree thread's turn (feature 0004, section 7.4, D-29): the approved pin's passed preflight must
    /// have included the worktree canary run, which needs git. When the stored pass lacks it, the preflight runs again
    /// once and the answer is read afresh: a pass that still lacks it refuses <see cref="SendBlock.IsolationNotChecked"/>;
    /// a rerun that fails refuses as the runtime's block.
    /// </summary>
    public async Task<SendBlock> WorktreeIsolationBlockAsync(RuntimeApproval approval, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.Block != SendBlock.None || approval.Pin is not RuntimePin pin)
        {
            return approval.Block;
        }

        lock (_gate)
        {
            if (WorktreeIsolationCheckedFor(pin))
            {
                return SendBlock.None;
            }
        }

        await PreflightOnceAsync(pin).WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            SendBlock block = BlockNow();
            if (block != SendBlock.None)
            {
                return block;
            }

            if (Evaluate().Trust != RuntimeTrust.Trusted || _runtime?.Pin?.Equals(pin) != true)
            {
                return SendBlock.RuntimeNotTrusted;
            }

            return WorktreeIsolationCheckedFor(pin) ? SendBlock.None : SendBlock.IsolationNotChecked;
        }
    }

    /// <summary>Called under the lock.</summary>
    private bool WorktreeIsolationCheckedFor(RuntimePin pin) =>
        _runtime is { WorktreeIsolationChecked: true } runtime
        && (runtime.Preflight == PreflightOutcome.Passed || StrayFileAllowed(runtime))
        && runtime.ContractVersion == provider.RuntimeContractVersion
        && pin.Equals(runtime.Pin);

    /// <summary>
    /// ADR 0060, D-11: the stored preflight failed only on stray files, and the user allowed exactly that set for this pin.
    /// A code the adapter also calls blocking is never waived (reviewer Minor).
    /// </summary>
    private bool StrayFileAllowed(RuntimeSetting runtime) =>
        runtime is { Preflight: PreflightOutcome.Failed, PreflightCode: string code, PreflightStray: { } stray, AllowedStray: string allowed }
        && IsOnlyStray(code)
        && string.Equals(allowed, stray.Fingerprint, StringComparison.Ordinal);

    /// <summary>The adapter calls <paramref name="code"/> only stray files, and not blocking.</summary>
    private bool IsOnlyStray(string code) => provider.PreflightLeftUnexpectedFile(code) && !provider.PreflightBlocks(code);

    /// <summary>Called under the lock.</summary>
    private SendBlock BlockNow() => Connection() switch
    {
        ProviderConnection.SecretStoreUnavailable => SendBlock.SecretStoreUnavailable,
        ProviderConnection.SecretStoreLocked => SendBlock.SecretStoreLocked,
        ProviderConnection.NotConnected => SendBlock.CredentialMissing,
        ProviderConnection.CredentialRejected => SendBlock.CredentialRejected,
        ProviderConnection.RuntimeMissing => SendBlock.RuntimeMissing,
        ProviderConnection.RuntimeNotTrusted => SendBlock.RuntimeNotTrusted,
        _ => SendBlock.None,
    };

    /// <summary>
    /// A turn ended because the runtime could not be trusted or was not there (for example the adapter found the
    /// pinned file changed at spawn): the pin is checked again, so the card says Changed.
    /// </summary>
    public Task OnRuntimeRefusedAsync(string code)
    {
        RuntimePin? pin = Pin;
        if (pin is null)
        {
            return Task.CompletedTask;
        }

        string? check = provider.CheckRuntime(pin) ?? (code is RuntimeChangedCode or RuntimeMissingCode ? RuntimeChangedCode : null);
        bool changed;
        lock (_gate)
        {
            changed = !string.Equals(_checkCode, check, StringComparison.Ordinal);
            _checkCode = check;
        }

        if (changed)
        {
            LogRuntime();
            Publish();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// A turn was refused at spawn because the program has settings on this computer the adapter cannot check (the
    /// second review; infosec F11). The pin itself is unchanged, so the card says the check failed, with the adapter's
    /// code, and no send is approved until "Check again" resolves the program and runs the preflight again.
    /// </summary>
    public void OnRuntimeSettingsRefused(string code)
    {
        bool changed;
        lock (_gate)
        {
            changed = !string.Equals(_spawnRefusal, code, StringComparison.Ordinal);
            _spawnRefusal = code;
        }

        if (changed)
        {
            LogRuntime();
            Publish();
        }
    }

    /// <summary>
    /// The provider refused the stored credential: the card says so until another is saved, the credential is removed or
    /// seen back in the keychain after it was gone, or a turn approved with this same credential completes (a late "ok",
    /// accepted as is: see <see cref="SetRejectedAsync"/>).
    /// </summary>
    /// <param name="credential">The turn's <see cref="RuntimeApproval.Credential"/>: a result about a credential since replaced changes nothing.</param>
    public ValueTask MarkRejectedAsync(long credential, CancellationToken cancellationToken) => SetRejectedAsync(true, credential, flush: false, cancellationToken);

    /// <summary>A turn completed, so the credential it was approved with works.</summary>
    /// <param name="credential">The turn's <see cref="RuntimeApproval.Credential"/>: a result about a credential since replaced changes nothing.</param>
    public ValueTask MarkAcceptedAsync(long credential, CancellationToken cancellationToken) => SetRejectedAsync(false, credential, flush: false, cancellationToken);

    public IAsyncEnumerable<IReadOnlyList<ProviderCard>> ObserveAsync(CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        return ObserveCoreAsync(cancellationToken);
    }

    public Task<CredentialSaveResult> SaveCredentialAsync(ProviderId provider, string credentialKind, SecretText value, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(value);
        EnsureKnown(provider);
        if (!string.Equals(credentialKind, _credential.Id, StringComparison.Ordinal))
        {
            throw new ArgumentException("Not a credential kind of this provider.", nameof(credentialKind));
        }

        return Task.Run(() => SaveCoreAsync(value, cancellationToken), cancellationToken);
    }

    /// <summary>The composers say it too, so all are told.</summary>
    public async Task<CheckerModelChange> SetCheckerModelAsync(ProviderId provider, string model, bool warned, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(model);
        EnsureKnown(provider);
        if (Checker is not CheckerModels models)
        {
            return CheckerModelChange.NotOffered;
        }

        CheckerModelChange change = await Task.Run(() => models.SetAsync(model, warned, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (change == CheckerModelChange.Set)
        {
            Publish();
        }

        return change;
    }

    public Task<SecretStoreProblem> DisconnectAsync(ProviderId provider, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        EnsureKnown(provider);
        return Task.Run(
            async () =>
            {
                SecretStoreProblem problem = await secrets.DeleteAsync(_credential.Key, SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false);
                if (problem == SecretStoreProblem.None)
                {
                    // A rejection was about the credential that has just gone; so is any result a running turn still brings.
                    // Not cancellable once the keychain has let it go, and flushed, as a save's is (infosec C-2).
                    await SetRejectedAsync(false, NextCredential(), flush: true, CancellationToken.None).ConfigureAwait(false);
                }

                await RefreshCoreAsync(SecretPrompt.Never, cancellationToken).ConfigureAwait(false);
                return problem;
            },
            cancellationToken);
    }

    /// <summary>The keychain again, without a prompt, for the queue (feature 0037, AC-4).</summary>
    public Task LookAgainAsync(CancellationToken cancellationToken) => RefreshCoreAsync(SecretPrompt.Never, cancellationToken);

    /// <summary>"Try again" and "Unlock": the keychain only. The runtime is "Check again" (feature 0002, section 2.2).</summary>
    public Task RefreshAsync(ProviderId provider, bool mayPrompt, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        EnsureKnown(provider);
        return Task.Run(() => RefreshCoreAsync(mayPrompt ? SecretPrompt.Allowed : SecretPrompt.Never, cancellationToken), cancellationToken);
    }

    public Task ResolveRuntimeAsync(ProviderId provider, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        EnsureKnown(provider);
        return Task.Run(() => ResolveCoreAsync(cancellationToken), cancellationToken);
    }

    /// <summary>O-2 b: only in the Untested state; the allowance is for this pin and is cleared by any resolution. The preflight runs at once.</summary>
    public Task AllowUntestedRuntimeAsync(ProviderId provider, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        EnsureKnown(provider);
        return Task.Run(
            async () =>
            {
                RuntimeSetting allowed;
                lock (_gate)
                {
                    if (Evaluate().Trust != RuntimeTrust.Untested)
                    {
                        return;
                    }

                    allowed = _runtime! with { UntestedAllowed = true, Preflight = PreflightOutcome.NotRun, PreflightCode = null, PreflightStray = null, PreflightAt = null };
                    _runtime = allowed;
                }

                await SaveRuntimeAsync(allowed, cancellationToken).ConfigureAwait(false);
                LogRuntime();
                Publish();
                await PreflightOnceAsync(allowed.Pin!).WaitAsync(cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);
    }

    /// <summary>
    /// ADR 0060: only in the Unexpected file state, and only for the set on record when it is the one the card showed
    /// (<paramref name="shownSet"/>; D-11, D-16). The allowance is for this pin, apart from the untested one; any resolution,
    /// any recorded preflight that is not this set, clears it (D-12). The stored result already shows every other check
    /// held, so nothing runs again now.
    /// </summary>
    public Task AllowUnexpectedFileAsync(ProviderId provider, string shownSet, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        EnsureKnown(provider);
        return Task.Run(
            async () =>
            {
                RuntimeSetting allowed;
                lock (_gate)
                {
                    if (Evaluate().Trust != RuntimeTrust.UnexpectedFile
                        || _runtime!.PreflightStray is not { } stray
                        || !string.Equals(stray.Fingerprint, shownSet, StringComparison.Ordinal))
                    {
                        return;
                    }

                    allowed = _runtime with { AllowedStray = shownSet };
                    _runtime = allowed;
                }

                await SaveRuntimeAsync(allowed, cancellationToken).ConfigureAwait(false);
                UnexpectedFileAllowed(logger, allowed.Pin!.Version);
                LogRuntime();
                Publish();
            },
            cancellationToken);
    }

    /// <summary>The Git line (feature 0004, section 9.6; X2c-I2): git as found at start, or found again for "Check again" (section 3.1).</summary>
    public Task<GitCard> CheckGitAsync(bool findAgain, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        return Task.Run(
            async () => GitCardFrom(findAgain ? await ResolveGitAsync(cancellationToken).ConfigureAwait(false) : git.Availability),
            cancellationToken);
    }

    // Runs one git step under _gitGate.
    private async Task<T> InGitGateAsync<T>(Func<Task<T>> step, CancellationToken cancellationToken)
    {
        if (!_gitGate.Wait(0, cancellationToken))
        {
            Signals.GitStepQueued?.Invoke();
            await _gitGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await step().ConfigureAwait(false);
        }
        finally
        {
            _gitGate.Release();
        }
    }

    // Asks git again under _gitGate and counts it. Another git may let a queued worktree thread begin (feature 0037, AC-4), so a
    // different answer is said like any other change here.
    private async Task<GitAvailability> ResolveCountedAsync(GitConsent? consent, CancellationToken cancellationToken)
    {
        GitAvailability before = git.Availability;
        GitAvailability found = await git.ResolveAsync(consent, cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _gitResolves);
        if (found != before)
        {
            Changed?.Invoke();
        }

        return found;
    }

    /// <summary>
    /// "Use this git anyway" (R-051, the owner's answer of 2026-12-03): the say-so is for the git the last check found, by its
    /// path, version and content, kept as the <c>git.consent</c> setting, and git is checked again with it. A git that is
    /// not waiting for a say-so is answered as it is.
    /// </summary>
    public Task<GitCard> AllowGitAsync(CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();

        // What the press was made on: the git waiting then, and how many answers had come by then (L-1).
        GitAvailability pressedOn = git.Availability;
        long resolvesBefore = Interlocked.Read(ref _gitResolves);
        return Task.Run(
            () => InGitGateAsync(
                async () =>
                {
                    // Still the very git the press was made on, with no answer since: otherwise this press is stale (a second
                    // click, or one that waited behind Stop using it) and is answered with what git is now.
                    if (git.Availability is not { Status: GitStatus.Unconfirmed, FoundPath: { } found, Sha256: { } digest } waiting
                        || waiting != pressedOn || Interlocked.Read(ref _gitResolves) != resolvesBefore)
                    {
                        return GitCardFrom(git.Availability);
                    }

                    GitConsent consent = new(found, waiting.Version, digest);
                    string value = JsonSerializer.Serialize(consent, EventJson.Default.GitConsent);
                    await store.WriteAsync(new WriteCommand([new SetSetting(GitConsentKey, value, time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);
                    GitConsentGiven(logger, waiting.Code ?? string.Empty, waiting.Version ?? string.Empty);
                    return GitCardFrom(await ResolveCountedAsync(consent, cancellationToken).ConfigureAwait(false));
                },
                cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// "Stop using it" (DQ-105): the kept say-so is removed and git is checked again without one, so the older git it named
    /// asks again. A git that is not running on a say-so is answered as it is.
    /// </summary>
    public Task<GitCard> WithdrawGitAsync(CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        return Task.Run(
            () => InGitGateAsync(
                async () =>
                {
                    // Read inside the gate: a Check again or a press before this one has finished (L-1).
                    if (git.Availability is not { ChosenAnyway: true })
                    {
                        return GitCardFrom(git.Availability);
                    }

                    await store.WriteAsync(new WriteCommand([new SetSetting(GitConsentKey, ValueJson: null, time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);
                    GitConsentWithdrawn(logger);
                    return GitCardFrom(await ResolveCountedAsync(consent: null, cancellationToken).ConfigureAwait(false));
                },
                cancellationToken),
            cancellationToken);
    }

    /// <summary>Finds and pins git with the user's say-so, if one is kept (at every start, and on Check again).</summary>
    public Task<GitAvailability> ResolveGitAsync(CancellationToken cancellationToken) =>
        InGitGateAsync(() => ResolveWithKeptConsentAsync(cancellationToken), cancellationToken);

    // The setting is read under the gate, so a say-so withdrawn meanwhile is not used (L-1).
    private async Task<GitAvailability> ResolveWithKeptConsentAsync(CancellationToken cancellationToken)
    {
        GitConsent? consent = null;
        if (await store.ReadSettingAsync(GitConsentKey, cancellationToken).ConfigureAwait(false) is { } json)
        {
            try
            {
                consent = JsonSerializer.Deserialize(json, EventJson.Default.GitConsent);
            }
            catch (JsonException)
            {
                // A say-so this build cannot read is none: the user is asked again.
                GitConsentUnreadable(logger);
            }
        }

        return await ResolveCountedAsync(consent, cancellationToken).ConfigureAwait(false);
    }

    private GitCard GitCardFrom(GitAvailability found) => new(
        found.Status switch
        {
            GitStatus.Found => GitState.Ready,
            GitStatus.Refused when found.Code == GitRefusalCodes.Script => GitState.Script,
            GitStatus.Refused when found.Code == GitRefusalCodes.NoVersion => GitState.NoVersion,
            GitStatus.Refused => GitState.NotSafe,
            GitStatus.Changed => GitState.Changed,
            GitStatus.Unconfirmed => GitState.Unconfirmed,
            _ => GitState.NotFound,
        },
        found.Version,
        Home(found.FoundPath),
        found.ChosenAnyway);

    public void Complete() => _cards.CompleteAll();

    private AuthSetting? ReadAuth(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, EventJson.Default.AuthSetting);
        }
        catch (JsonException)
        {
            // A setting this build cannot read is treated as none, as ReadRuntime and the git say-so are: start-up goes
            // on, and the next turn says again whether the credential works, and writes over it.
            AuthSettingUnreadable(logger);
            return null;
        }
    }

    private static RuntimeSetting? ReadRuntime(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, EventJson.Default.RuntimeSetting);
        }
        catch (JsonException)
        {
            // A setting this build cannot read is treated as none: the runtime is resolved again.
            return null;
        }
    }

    /// <summary>The one PATH search. The pin, the preflight result and the refusal are replaced together, so no result outlives its binary.</summary>
    private async Task ResolveCoreAsync(CancellationToken cancellationToken)
    {
        RuntimeResolution resolution = await provider.ResolveRuntimeAsync(cancellationToken).ConfigureAwait(false);
        RuntimeSetting setting = new(
            resolution.Pin, resolution.Pin is null ? resolution.RefusedCode ?? RuntimeMissingCode : null, PreflightOutcome.NotRun, PreflightCode: null,
            provider.RuntimeContractVersion, PreflightAt: null, UntestedAllowed: false);
        lock (_gate)
        {
            _runtime = setting;
            _resolution = resolution;
            _checkCode = null;
            _spawnRefusal = null;
        }

        await SaveRuntimeAsync(setting, cancellationToken).ConfigureAwait(false);
        LogRuntime();
        Publish();
        if (setting.Pin is RuntimePin pin && provider.IsTestedVersion(pin.Version))
        {
            await PreflightOnceAsync(pin).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>One preflight at a time: a caller for the pin already being checked shares that run; another pin waits its turn.</summary>
    private Task<PreflightResult> PreflightOnceAsync(RuntimePin pin)
    {
        lock (_gate)
        {
            if (_preflight is Task<PreflightResult> running && pin.Equals(_preflightPin))
            {
                // Under the lock, so the run cannot end between the test being told and the caller being given it.
                Signals.PreflightShared?.Invoke();
                return running;
            }

            Task previous = _preflight ?? Task.CompletedTask;

            // Callers are told on the thread that ends the run, at once (no RunContinuationsAsynchronously): their
            // continuations run inline on that thread, inside TrySetResult or TrySetException. The invariant that makes
            // this safe, to be kept by whoever changes RunPreflightAsync: the completion is the last thing that method
            // does (nothing after TrySet*), it is never made under _gate, and the run is already off the service by then.
            // It is also what lets a test ask again at the very moment of the answer (review R7 of slice 2d).
            TaskCompletionSource<PreflightResult> done = new();
            _preflight = done.Task;
            _preflightPin = pin;
            _ = RunPreflightAsync(previous, pin, done);
            return done.Task;
        }
    }

    private async Task RunPreflightAsync(Task previous, RuntimePin pin, TaskCompletionSource<PreflightResult> done)
    {
        PreflightResult? result = null;
        Exception? failure = null;
        try
        {
            await WaitQuietlyAsync(previous).ConfigureAwait(false);
            result = await PreflightCoreAsync(pin).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever ends the run, every caller waiting on it must hear of it.
        catch (Exception thrown)
#pragma warning restore CA1031
        {
            failure = thrown;
        }

        // The run is taken off the service before its callers hear of it. The other order let a caller that asked just
        // after the answer share the finished run: a send that needed a new preflight was then judged on the old one
        // (feature 0005, X2d-I1).
        lock (_gate)
        {
            if (_preflight == done.Task)
            {
                _preflight = null;
                _preflightPin = null;
            }
        }

        if (failure is null)
        {
            done.TrySetResult(result!);
        }
        else
        {
            done.TrySetException(failure);
        }
    }

    private static async Task WaitQuietlyAsync(Task previous)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The run before this one has told its own callers how it ended; this one only waits for it to be over.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    /// <summary>Runs the adapter's preflight on its own clock (not one caller's token) and records the result against the pin, if it is still the pin.</summary>
    private async Task<PreflightResult> PreflightCoreAsync(RuntimePin pin)
    {
        long started = time.GetTimestamp();
        PreflightResult result;
        try
        {
            result = await provider.PreflightAsync(pin, CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // An adapter that throws has not shown the contract holds: that is a failed preflight, not a crash.
        catch (Exception failure) when (failure is not OperationCanceledException)
#pragma warning restore CA1031
        {
            result = new PreflightResult(Passed: false, PreflightThrewCode);
        }

        long milliseconds = (long)time.GetElapsedTime(started).TotalMilliseconds;
        PreflightRan(logger, result.Passed, result.Code ?? string.Empty, milliseconds);
        RuntimeSetting? recorded = null;
        lock (_gate)
        {
            if (_runtime is { Pin: not null } current && current.Pin.Equals(pin))
            {
                // Feature 0017: a stray file is the adapter's last signal, so its worktree run's answer stands with it.
                bool onlyStray = !result.Passed && result.Code is string code && IsOnlyStray(code);
                // D-20: a blocking result's files are kept too, so a Blocked card can name them after a restart.
                PreflightStrayFiles? stray = result.Passed ? null : result.Stray;

                // D-12, infosec L-1: the allowance holds only while the recorded result is the very set it was given for.
                bool keepAllowance = onlyStray && stray is not null
                    && string.Equals(current.AllowedStray, stray.Fingerprint, StringComparison.Ordinal);
                recorded = current with
                {
                    Preflight = result.Passed ? PreflightOutcome.Passed : PreflightOutcome.Failed,
                    PreflightCode = result.Passed ? null : result.Code,
                    PreflightStray = stray,
                    AllowedStray = keepAllowance ? current.AllowedStray : null,
                    WorktreeIsolationChecked = (result.Passed || onlyStray) && result.WorktreeIsolationChecked,
                    ContractVersion = provider.RuntimeContractVersion,
                    PreflightAt = time.GetUtcNow().ToUnixTimeMilliseconds(),
                };
                _runtime = recorded;
            }
        }

        if (recorded is not null)
        {
            await SaveRuntimeAsync(recorded, CancellationToken.None).ConfigureAwait(false);
            LogRuntime();
            Publish();
        }

        return result;
    }

    private async Task SaveRuntimeAsync(RuntimeSetting setting, CancellationToken cancellationToken)
    {
        string value = JsonSerializer.Serialize(setting, EventJson.Default.RuntimeSetting);
        await store.WriteAsync(new WriteCommand([new SetSetting(RuntimeKey, value, time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);
    }

    private async IAsyncEnumerable<IReadOnlyList<ProviderCard>> ObserveCoreAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IReadOnlyList<ProviderCard> first;
        Channel<IReadOnlyList<ProviderCard>> channel;
        lock (_gate)
        {
            first = Cards();
            channel = _cards.Add();
        }

        try
        {
            yield return first;
            await foreach (IReadOnlyList<ProviderCard> cards in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return cards;
            }
        }
        finally
        {
            _cards.Remove(channel);
        }
    }

    private async Task<CredentialSaveResult> SaveCoreAsync(SecretText value, CancellationToken cancellationToken)
    {
        // What is pasted often carries the line end it was copied with; that is not part of the credential.
        SecretText trimmed = new(value.Reveal().Trim());
        switch (provider.Credentials.Check(_credential, trimmed))
        {
            case CredentialShape.Empty:
                return new CredentialSaveResult(CredentialSaveOutcome.Empty);
            case CredentialShape.Malformed:
                return new CredentialSaveResult(CredentialSaveOutcome.Malformed);
            default:
                break;
        }

        SecretStoreProblem problem = await secrets.SetAsync(_credential.Key, trimmed, provider.DisplayName + ": " + _credential.Label, SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false);
        if (problem == SecretStoreProblem.None)
        {
            // The keychain has the new credential, so a turn approved before this is about the old one. The "ok" is not
            // cancellable from here on: a cancel now would leave the card saying the old credential was rejected. It is
            // flushed, so a crash cannot leave a good token marked rejected on disk (infosec C-2).
            // Accepted (infosec C-1): a turn approved before the bump whose adapter reads the new token from the keychain
            // has its result dropped as about the old one. That costs one wasted send; it never pins a result on the wrong token.
            await SetRejectedAsync(false, NextCredential(), flush: true, CancellationToken.None).ConfigureAwait(false);
        }

        await RefreshCoreAsync(SecretPrompt.Never, cancellationToken).ConfigureAwait(false);
        return problem == SecretStoreProblem.None
            ? new CredentialSaveResult(CredentialSaveOutcome.Saved)
            : new CredentialSaveResult(CredentialSaveOutcome.StoreUnavailable, problem);
    }

    private async Task RefreshCoreAsync(SecretPrompt prompt, CancellationToken cancellationToken)
    {
        // Only whether it is there is asked: the value is not read into this process for a card or a block.
        long look = Interlocked.Increment(ref _looksAsked);
        SecretPresence presence = await secrets.ExistsAsync(_credential.Key, prompt, cancellationToken).ConfigureAwait(false);
        bool changed;
        long? returned = null;
        lock (_gate)
        {
            if (look < _lookFloor)
            {
                // Asked before a save or removal: this answer is about the credential as it was before that change.
                return;
            }

            if (look < _lookTaken && !(_takenUnknown && presence is not SecretPresenceUnknown))
            {
                // A later look has been answered already: this answer is about the keychain as it was before that one. An
                // answer that sees into the keychain still replaces one that could not: Unlock's look waits on the user's
                // password, and a recheck made meanwhile answers "locked" first. Accepted: such an answer may be older
                // than a change made outside Saffron since; the next look puts that right.
                return;
            }

            _lookTaken = Math.Max(_lookTaken, look);
            _takenUnknown = presence is SecretPresenceUnknown;
            ProviderCard before = Card();
            _stored = presence is SecretPresent;
            _storeProblem = presence is SecretPresenceUnknown unknown ? unknown.Problem : SecretStoreProblem.None;
            if (presence is SecretPresent && _seenAbsent)
            {
                // Put back outside Saffron after it was seen gone: maybe another credential, so it is counted as new, as a
                // save is. Only after a look that found none: the first look at start, or one past a locked keychain, is not.
                returned = ++_credentialGeneration;
            }

            if (presence is not SecretPresenceUnknown)
            {
                _seenAbsent = presence is SecretAbsent;
            }

            changed = !Same(before, Card());
        }

        if (returned is long credential)
        {
            // As for a save: a rejection was about the credential that went, and this one is in the keychain now.
            CredentialSeenBack(logger);
            await SetRejectedAsync(false, credential, flush: true, CancellationToken.None).ConfigureAwait(false);
        }

        if (changed)
        {
            Publish();
        }
    }

    /// <summary>A credential was saved or removed: the generation a result must name from now on.</summary>
    private long NextCredential()
    {
        lock (_gate)
        {
            // This change is counted here, so the look that follows it does not count it again as a credential put back
            // outside Saffron (re-review of 1b0a3ac, 5; infosec C-6).
            _seenAbsent = false;

            // Every look asked so far saw the keychain before this change (infosec L-1): its answer is dropped. A look is
            // dropped when it is below _lookFloor, so the floor is one past the last look asked; the look that follows the
            // change is that one, and is taken.
            _lookFloor = Interlocked.Read(ref _looksAsked) + 1;
            return ++_credentialGeneration;
        }
    }

    /// <summary>
    /// The change is handed to the store before the card, the footer or a composer can show it (CI run 47769003849): a
    /// quit does not wait for a turn's tail, so a rejection shown first and queued after could be lost to the quit's
    /// flush, and the next start said Connected. One change at a time, so the store's order is the order shown.
    /// Accepted as is (review of 6265a92): a turn's result is not flushed, so a crash before the writer commits can still
    /// lose a rejection that was shown. The next send with that credential is rejected again and marks it again, so
    /// nothing is lost for good, and a flush per result is not worth the wait. The "ok" of a save, a disconnect or a
    /// credential seen back in the keychain is flushed (<paramref name="flush"/>; infosec C-2).
    /// Accepted as is too (review of 4a16e1f, item 2): results are told apart by credential, not by turn, so an "ok" from a
    /// turn approved with the same credential that ends after another turn's rejection clears that rejection. The
    /// credential did work for that turn; the next send it fails is rejected and marked again.
    /// </summary>
    private async ValueTask SetRejectedAsync(bool rejected, long credential, bool flush, CancellationToken cancellationToken)
    {
        string status = rejected ? AuthRejected : AuthOk;
        await _authGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                // A result from a turn approved with a credential that has since been replaced or removed is about that
                // one, not the one stored now (review of 6265a92): it changes nothing. Nor does one that the card and
                // the store both say already; no setting stored reads as "ok".
                if (credential != _credentialGeneration || (_rejected == rejected && string.Equals(_storedAuth ?? AuthOk, status, StringComparison.Ordinal)))
                {
                    return;
                }
            }

            string value = JsonSerializer.Serialize(new AuthSetting(status, time.GetUtcNow().ToUnixTimeMilliseconds()), EventJson.Default.AuthSetting);
            await store.WriteAsync(new WriteCommand([new SetSetting(AuthKey, value, time.GetUtcNow())], flush), cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _storedAuth = status;

                // The credential may have been replaced while the write was on its way (review of 4a16e1f, 6): the result is
                // then about the old one and is not shown. The replacement's own "ok" waits on _authGate behind this
                // change, and finds the store saying otherwise, so it writes over it.
                if (credential != _credentialGeneration)
                {
                    return;
                }

                _rejected = rejected;
            }
        }
        finally
        {
            _authGate.Release();
        }

        Publish();
    }

    private void Publish()
    {
        lock (_gate)
        {
            _cards.Publish(Cards());
        }

        Changed?.Invoke();
    }

    private void EnsureKnown(ProviderId id)
    {
        if (id != provider.Id)
        {
            throw new ArgumentException("No such provider.", nameof(id));
        }
    }

    /// <summary>Counts and codes only: never a path (AGENTS.md; feature 0002, section 7).</summary>
    private void LogRuntime()
    {
        RuntimeView view;
        string version;
        lock (_gate)
        {
            view = Evaluate();
            version = _runtime?.Pin?.Version ?? _resolution?.Version ?? string.Empty;
        }

        RuntimeEvaluated(logger, view.Trust, view.Code ?? string.Empty, version, view.PreflightDue);
    }

    private IReadOnlyList<ProviderCard> Cards() => [Card()];

    private ProviderCard Card() => new(
        provider.Id, provider.DisplayName, IsDefault: true, Connection(), _storeProblem,
        new CredentialCard(_credential.Id, _credential.Label, _credential.EntryHint, _stored, _credential.SetupCommand),
        RuntimeCardOf(),
        [.. _models.Select(model => new ModelChip(model.Alias, model.IsDefault))],
        provider.ModelFamilyName, provider.AccountName)
    {
        Checker = Checker?.Card,
    };

    /// <summary>The card's runtime lines (feature 0002, section 2.6). Paths with the home folder as <c>~</c>; the card is the only place they are shown.</summary>
    private RuntimeCard? RuntimeCardOf()
    {
        if (_runtime is null)
        {
            return null;
        }

        RuntimePin? pin = _runtime.Pin;
        string? found = pin?.FoundPath ?? _resolution?.FoundPath;
        string? resolved = pin?.ResolvedPath ?? _resolution?.ResolvedPath;
        string? version = pin?.Version ?? _resolution?.Version;
        RuntimeView view = Evaluate();
        RuntimeState state = pin is not null ? RuntimeState.Found : view.Missing ? RuntimeState.Missing : RuntimeState.Unusable;

        // Feature 0017, AC-8: the first file, made safe and cut in its middle (infosec L-3); none named, nothing to allow.
        // D-20: a Blocked check names its files the same way, with nothing to allow.
        // D-24: only when the code shown is the stored check's own, never a refusal at spawn or another check's code.
        PreflightStrayFiles? named = view.Trust is RuntimeTrust.UnexpectedFile or RuntimeTrust.Blocked
            && string.Equals(view.Code, _runtime.PreflightCode, StringComparison.Ordinal)
            && _runtime.PreflightStray is { Paths.Count: > 0 } kept ? kept : null;
        PreflightStrayFiles? allowable = view.Trust == RuntimeTrust.UnexpectedFile ? named : null;
        return new RuntimeCard(
            provider.RuntimeName, state, version, version is not null && provider.IsTestedVersion(version),
            Home(found), string.Equals(found, resolved, StringComparison.Ordinal) ? null : Home(resolved),
            view.Trust, view.Code, CanAllowUntested: view.Trust == RuntimeTrust.Untested || allowable is not null,
            provider.TestedVersion, provider.RuntimeProjectFiles,
            UnexpectedFile: named is not null ? Text.ShownPaths.Of(named.Paths[0]) : null,
            UnexpectedFileMore: named is not null ? named.Total - 1 : 0,
            UnexpectedFileSet: allowable?.Fingerprint);
    }

    private string? Home(string? path)
    {
        if (path is null || string.IsNullOrEmpty(homeDirectory))
        {
            return path;
        }

        string home = Path.TrimEndingDirectorySeparator(homeDirectory);
        if (string.Equals(path, home, StringComparison.Ordinal))
        {
            return "~";
        }

        return path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }

    /// <summary>
    /// A refusal's trust: a script or a program with no version is worded on its own, as git's are (slice 3's code
    /// review, 2026-12-07 design answers, M-2); any other refusal is Unsafe, another account can change the file.
    /// </summary>
    private static RuntimeTrust RefusedTrust(string code) => code switch
    {
        RuntimeRefusalCodes.Script => RuntimeTrust.Script,
        RuntimeRefusalCodes.NoVersion => RuntimeTrust.NoVersion,
        _ => RuntimeTrust.Unsafe,
    };

    /// <summary>The state machine of feature 0002, section 2.1, read from the setting and the last check. Called under the lock.</summary>
    private RuntimeView Evaluate()
    {
        if (_runtime is null)
        {
            return new RuntimeView(RuntimeTrust.NotChecked, Code: null, PreflightDue: false, Missing: true);
        }

        if (_runtime.Pin is null)
        {
            string code = _runtime.RefusedCode ?? RuntimeMissingCode;
            return code switch
            {
                RuntimeMissingCode => new RuntimeView(RuntimeTrust.NotChecked, code, PreflightDue: false, Missing: true),
                UnsupportedPlatformCode => new RuntimeView(RuntimeTrust.UnsupportedPlatform, code, PreflightDue: false, Missing: false),
                _ => new RuntimeView(RefusedTrust(code), code, PreflightDue: false, Missing: false),
            };
        }

        if (_checkCode is string check)
        {
            RuntimeTrust trust = check switch
            {
                UnsupportedPlatformCode => RuntimeTrust.UnsupportedPlatform,
                ChangedDuringCheckCode => RuntimeTrust.Changed,
                _ when check.StartsWith(RefusedPrefix, StringComparison.Ordinal) => RefusedTrust(check),
                _ => RuntimeTrust.Changed,
            };
            return new RuntimeView(trust, check, PreflightDue: false, Missing: false);
        }

        if (_spawnRefusal is string refusal)
        {
            return new RuntimeView(FailedTrust(refusal), refusal, PreflightDue: false, Missing: false);
        }

        if (!provider.IsTestedVersion(_runtime.Pin.Version) && !_runtime.UntestedAllowed)
        {
            return new RuntimeView(RuntimeTrust.Untested, UntestedCode, PreflightDue: false, Missing: false);
        }

        // A result recorded under another contract version counts as not run (section 2.1).
        PreflightOutcome preflight = _runtime.ContractVersion == provider.RuntimeContractVersion ? _runtime.Preflight : PreflightOutcome.NotRun;
        return preflight switch
        {
            PreflightOutcome.Passed => new RuntimeView(RuntimeTrust.Trusted, Code: null, PreflightDue: false, Missing: false),
            PreflightOutcome.Failed when StrayFileAllowed(_runtime) => new RuntimeView(RuntimeTrust.Trusted, Code: null, PreflightDue: false, Missing: false),
            PreflightOutcome.Failed => new RuntimeView(FailedTrust(_runtime.PreflightCode), _runtime.PreflightCode, PreflightDue: false, Missing: false),
            _ => new RuntimeView(RuntimeTrust.NotChecked, Code: null, PreflightDue: true, Missing: false),
        };
    }

    /// <summary>
    /// A failed check the adapter says no check again can pass is Blocked (DQ-56); one it says only left a file it doesn't
    /// expect is Unexpected file (ADR 0060); any other is Check failed.
    /// </summary>
    private RuntimeTrust FailedTrust(string? code) => code switch
    {
        null => RuntimeTrust.PreflightFailed,
        _ when provider.PreflightBlocks(code) => RuntimeTrust.Blocked,
        _ when provider.PreflightLeftUnexpectedFile(code) => RuntimeTrust.UnexpectedFile,
        _ => RuntimeTrust.PreflightFailed,
    };

    /// <summary>
    /// The keychain first (nothing can be known about a credential without it), then the credential, then the
    /// runtime. A runtime whose preflight is merely due reads as connected: the next turn runs it first.
    /// </summary>
    private ProviderConnection Connection()
    {
        if (_storeProblem == SecretStoreProblem.Locked)
        {
            return ProviderConnection.SecretStoreLocked;
        }

        if (_storeProblem != SecretStoreProblem.None)
        {
            return ProviderConnection.SecretStoreUnavailable;
        }

        if (!_stored)
        {
            return ProviderConnection.NotConnected;
        }

        if (_rejected)
        {
            return ProviderConnection.CredentialRejected;
        }

        RuntimeView view = Evaluate();
        if (view.Missing)
        {
            return ProviderConnection.RuntimeMissing;
        }

        return view.Trust == RuntimeTrust.Trusted || view.PreflightDue ? ProviderConnection.Connected : ProviderConnection.RuntimeNotTrusted;
    }

    private static bool Same(ProviderCard left, ProviderCard right) =>
        left.Connection == right.Connection && left.StoreProblem == right.StoreProblem && left.Credential == right.Credential && left.Runtime == right.Runtime;

    /// <param name="Code">The refusal, check or preflight code behind a state other than Trusted.</param>
    /// <param name="PreflightDue">Nothing is wrong but no preflight has passed for this pin and contract: the next turn runs one.</param>
    /// <param name="Missing">Nothing was found on PATH (or nothing is known yet).</param>
    private readonly record struct RuntimeView(RuntimeTrust Trust, string? Code, bool PreflightDue, bool Missing);

    [LoggerMessage(EventId = 1020, Level = LogLevel.Information, Message = "Provider runtime: {Trust}, code {Code}, version {Version}, preflight due {PreflightDue}")]
    private static partial void RuntimeEvaluated(ILogger logger, RuntimeTrust trust, string code, string version, bool preflightDue);

    [LoggerMessage(EventId = 1022, Level = LogLevel.Information, Message = "Git chosen anyway by the user: {Code}, version {GitVersion}")]
    private static partial void GitConsentGiven(ILogger logger, string code, string gitVersion);

    [LoggerMessage(EventId = 1023, Level = LogLevel.Information, Message = "Git chosen anyway: the user withdrew the say-so")]
    private static partial void GitConsentWithdrawn(ILogger logger);

    [LoggerMessage(EventId = 1024, Level = LogLevel.Warning, Message = "The stored credential status could not be read; it is treated as none")]
    private static partial void AuthSettingUnreadable(ILogger logger);

    [LoggerMessage(EventId = 1025, Level = LogLevel.Warning, Message = "The stored git say-so could not be read; it is treated as none")]
    private static partial void GitConsentUnreadable(ILogger logger);

    [LoggerMessage(EventId = 1027, Level = LogLevel.Information, Message = "Unexpected file allowed by the user for the pinned runtime, version {Version}")]
    private static partial void UnexpectedFileAllowed(ILogger logger, string version);

    [LoggerMessage(EventId = 1026, Level = LogLevel.Information, Message = "A credential was found in the keychain again after it was seen gone; it is counted as a new one")]
    private static partial void CredentialSeenBack(ILogger logger);

    [LoggerMessage(EventId = 1021, Level = LogLevel.Information, Message = "Runtime preflight: passed {Passed}, code {Code}, {Milliseconds} ms")]
    private static partial void PreflightRan(ILogger logger, bool passed, string code, long milliseconds);
}
