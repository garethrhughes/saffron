using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Hosting;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Threads;

namespace Saffron.Core.Providers;

/// <summary>
/// What is known about the one provider: whether its runtime is installed, whether a credential is in the
/// keychain, and whether the provider last refused it. The Providers screen, the side panel's footer and
/// every composer's block are read from here (feature brief 0001, sections 4.4 and 5.3). The credential
/// itself is never held: only whether one is stored.
/// </summary>
internal sealed partial class ProviderSettingsService(
    IProvider provider, ISecretStore secrets, IThreadStore store, EngineLifecycle lifecycle, TimeProvider time, ILogger<ProviderSettingsService> logger) : IProviderSettings
{
    private const string AuthRejected = "rejected";
    private const string AuthOk = "ok";

    private readonly Lock _gate = new();
    private readonly Broadcaster<IReadOnlyList<ProviderCard>> _cards = new();
    private readonly CredentialKind _credential = provider.Credentials.Kinds[0];
    private IReadOnlyList<ModelInfo> _models = [];
    private RuntimeProbe? _runtime;
    private bool _stored;
    private SecretStoreProblem _storeProblem;
    private bool _rejected;

    /// <summary>Raised after anything a composer, the footer or a card shows has changed.</summary>
    public event Action? Changed;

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

    /// <summary>Why a message cannot be sent now, as far as the provider goes. A busy thread is the thread's own reason.</summary>
    public SendBlock Block
    {
        get
        {
            lock (_gate)
            {
                return Connection() switch
                {
                    ProviderConnection.SecretStoreUnavailable => SendBlock.SecretStoreUnavailable,
                    ProviderConnection.SecretStoreLocked => SendBlock.SecretStoreLocked,
                    ProviderConnection.NotConnected => SendBlock.CredentialMissing,
                    ProviderConnection.CredentialRejected => SendBlock.CredentialRejected,
                    ProviderConnection.RuntimeMissing => SendBlock.RuntimeMissing,
                    _ => SendBlock.None,
                };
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

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ModelInfo> models = await provider.ModelsAsync(cancellationToken).ConfigureAwait(false);
        string? auth = await store.ReadSettingAsync(AuthKey, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _models = models;
            _rejected = auth is not null && JsonSerializer.Deserialize(auth, EventJson.Default.AuthSetting)?.Status == AuthRejected;
        }

        await RefreshCoreAsync(SecretPrompt.Never, probeRuntime: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Looks in the keychain again, without a prompt, and returns the block that follows from it.</summary>
    public async Task<SendBlock> RecheckAsync(CancellationToken cancellationToken)
    {
        await RefreshCoreAsync(SecretPrompt.Never, probeRuntime: false, cancellationToken).ConfigureAwait(false);
        return Block;
    }

    /// <summary>The provider refused the stored credential: the card says so until another is saved.</summary>
    public ValueTask MarkRejectedAsync(CancellationToken cancellationToken) => SetRejectedAsync(true, cancellationToken);

    /// <summary>A turn completed, so the stored credential works.</summary>
    public ValueTask MarkAcceptedAsync(CancellationToken cancellationToken) => SetRejectedAsync(false, cancellationToken);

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
                    // A rejection was about the credential that has just gone.
                    await SetRejectedAsync(false, cancellationToken).ConfigureAwait(false);
                }

                await RefreshCoreAsync(SecretPrompt.Never, probeRuntime: false, cancellationToken).ConfigureAwait(false);
                return problem;
            },
            cancellationToken);
    }

    public Task RefreshAsync(ProviderId provider, bool mayPrompt, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        EnsureKnown(provider);
        return Task.Run(() => RefreshCoreAsync(mayPrompt ? SecretPrompt.Allowed : SecretPrompt.Never, probeRuntime: true, cancellationToken), cancellationToken);
    }

    public Task ResolveRuntimeAsync(ProviderId provider, CancellationToken cancellationToken) => throw new NotSupportedException("Step 0 stub: built in workstream B.");

    public Task AllowUntestedRuntimeAsync(ProviderId provider, CancellationToken cancellationToken) => throw new NotSupportedException("Step 0 stub: built in workstream B.");

    /// <summary>Looks for the runtime again, after a turn found it missing.</summary>
    public Task ReprobeAsync(CancellationToken cancellationToken) => RefreshCoreAsync(SecretPrompt.Never, probeRuntime: true, cancellationToken);

    public void Complete() => _cards.CompleteAll();

    private string AuthKey => "provider." + provider.Id.Value + ".auth";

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
            await SetRejectedAsync(false, cancellationToken).ConfigureAwait(false);
        }

        await RefreshCoreAsync(SecretPrompt.Never, probeRuntime: false, cancellationToken).ConfigureAwait(false);
        return problem == SecretStoreProblem.None
            ? new CredentialSaveResult(CredentialSaveOutcome.Saved)
            : new CredentialSaveResult(CredentialSaveOutcome.StoreUnavailable, problem);
    }

    private async Task RefreshCoreAsync(SecretPrompt prompt, bool probeRuntime, CancellationToken cancellationToken)
    {
        RuntimeProbe? runtime = probeRuntime ? await provider.ProbeRuntimeAsync(cancellationToken).ConfigureAwait(false) : null;

        // Only whether it is there is asked: the value is not read into this process for a card or a block.
        SecretPresence presence = await secrets.ExistsAsync(_credential.Key, prompt, cancellationToken).ConfigureAwait(false);
        bool changed;
        lock (_gate)
        {
            ProviderCard before = Card();
            _runtime = runtime ?? _runtime;
            _stored = presence is SecretPresent;
            _storeProblem = presence is SecretPresenceUnknown unknown ? unknown.Problem : SecretStoreProblem.None;
            changed = !Same(before, Card());
        }

        if (probeRuntime && runtime is not null)
        {
            RuntimeProbed(logger, runtime.State, runtime.Version ?? string.Empty, runtime.IsTestedVersion);
        }

        if (changed)
        {
            Publish();
        }
    }

    private async ValueTask SetRejectedAsync(bool rejected, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_rejected == rejected)
            {
                return;
            }

            _rejected = rejected;
        }

        string value = JsonSerializer.Serialize(new AuthSetting(rejected ? AuthRejected : AuthOk, time.GetUtcNow().ToUnixTimeMilliseconds()), EventJson.Default.AuthSetting);
        await store.WriteAsync(new WriteCommand([new SetSetting(AuthKey, value, time.GetUtcNow())], Flush: false), cancellationToken).ConfigureAwait(false);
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

    private IReadOnlyList<ProviderCard> Cards() => [Card()];

    private ProviderCard Card() => new(
        provider.Id, provider.DisplayName, IsDefault: true, Connection(), _storeProblem,
        new CredentialCard(_credential.Id, _credential.Label, _credential.EntryHint, _stored),
        _runtime is null ? null : new RuntimeCard(_runtime.Name, _runtime.State, _runtime.Version, _runtime.IsTestedVersion),
        [.. _models.Select(model => new ModelChip(model.Alias, model.IsDefault))]);

    /// <summary>
    /// The keychain first (nothing can be known about a credential without it), then the credential, then the
    /// runtime. A runtime that is there and cannot be used reads as missing; the runtime card has the detail.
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

        return _runtime is { State: RuntimeState.Found } ? ProviderConnection.Connected : ProviderConnection.RuntimeMissing;
    }

    private static bool Same(ProviderCard left, ProviderCard right) =>
        left.Connection == right.Connection && left.StoreProblem == right.StoreProblem && left.Credential == right.Credential && left.Runtime == right.Runtime;

    [LoggerMessage(EventId = 1020, Level = LogLevel.Information, Message = "Provider runtime probed: {State}, version {Version}, tested {IsTestedVersion}")]
    private static partial void RuntimeProbed(ILogger logger, RuntimeState state, string version, bool isTestedVersion);
}
