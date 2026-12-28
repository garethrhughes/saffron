using System.Text.Json;
using Saffron.Contracts.Providers;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;
using Saffron.Core.Threads;

namespace Saffron.Core.Providers;

/// <summary>The model that answers approvals at a provider now.</summary>
/// <param name="Model">The exact model the adapter expects the alias to be; null when it doesn't know.</param>
internal sealed record CheckerModel(string Alias, string? Model, CheckerStanding Standing);

/// <summary>What the setting holds: a name the provider lists. Which exact model that is, and how it stands, is worked out each time.</summary>
public sealed record CheckerModelSetting(string Alias);

/// <summary>
/// Feature 0046, AC-9 (ADR 0086, point 11): the model that answers approvals, a setting of each provider in Saffron's own database, which only the user changes: no project file,
/// workflow, agent or import reaches it. With none set it is the provider's default model, if that exact one has passed Saffron's test; otherwise there is none.
/// </summary>
internal sealed class CheckerModels(IProvider provider, IThreadStore store, ProviderSettingsService settings, TimeProvider time)
{
    /// <summary>One change at a time. Never disposed: no wait handle is ever asked of it.</summary>
    private SemaphoreSlim Changing { get; } = new(1, 1);

    private volatile IReadOnlyList<ModelInfo> _listed = [];
    private volatile CheckerModelSetting? _set;
    private int _choices;

    public static string KeyFor(string provider) => "approvals.model." + provider;

    /// <summary>The model now; null when there is none, a stored one the provider no longer lists included: Saffron never falls back to another.</summary>
    public CheckerModel? Current =>
        provider.Checker is null ? null
        : _set is CheckerModelSetting set ? Find(set.Alias)
        : _listed.FirstOrDefault(model => model.IsDefault) is ModelInfo first && Find(first.Alias) is { Standing: CheckerStanding.Passed } passed ? passed : null;

    /// <summary>How often the user set it since Saffron started: what was learnt of a model before the last time says nothing any more.</summary>
    public int Choices => Volatile.Read(ref _choices);

    /// <summary>How the model a reply names stands (<see cref="CheckReply.Model"/>), on the program that gave it.</summary>
    public CheckerStanding StandingOf(string? reported, string? runtimeVersion) =>
        provider.Checker is CheckerSupport support ? CheckerStandings.Of(support, reported, CheckerQuestion.InstructionsId, runtimeVersion) : CheckerStanding.Untested;

    /// <summary>What Settings shows of it; null where the provider can't answer approvals.</summary>
    public CheckerCard? Card => provider.Checker is null ? null : new CheckerCard([.. _listed.Select(model => CardOf(model.Alias, model.Model)!)], Current?.Alias);

    /// <summary>As <see cref="Card"/>, for one model by the exact name that is known of it.</summary>
    public CheckerModelCard? CardOf(string alias, string? model) =>
        provider.Checker is CheckerSupport support ? CheckerStandings.CardOf(support, alias, model, CheckerQuestion.InstructionsId, settings.Pin?.Version) : null;

    /// <summary>At the engine's start. A setting that can't be read is no model, never the default: the user had set one.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await RefreshAsync(cancellationToken).ConfigureAwait(false);
        string? json = await store.ReadSettingAsync(KeyFor(provider.Id.Value), cancellationToken).ConfigureAwait(false);
        _set = json is null ? null : Read(json);
    }

    /// <summary>Reads the provider's list again. One that can't be read now changes nothing; with none read yet there is no model, and the user is asked.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (provider.Checker is null)
        {
            return;
        }

#pragma warning disable CA1031 // Whatever a provider's list fails with, the user answers instead.
        try
        {
            _listed = await provider.ModelsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
        }
#pragma warning restore CA1031
    }

    /// <param name="alias">As the provider lists it.</param>
    /// <param name="warned">The user went on after the warning that it hasn't passed Saffron's test.</param>
    public async Task<CheckerModelChange> SetAsync(string alias, bool warned, CancellationToken cancellationToken)
    {
        await Changing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RefreshAsync(cancellationToken).ConfigureAwait(false);
            CheckerModelChange change = provider.Checker is null || Find(alias) is not CheckerModel model ? CheckerModelChange.NotOffered
                : model.Standing == CheckerStanding.Failed ? CheckerModelChange.Failed
                : model.Standing == CheckerStanding.Untested && !warned ? CheckerModelChange.NeedsWarning
                : CheckerModelChange.Set;
            if (change == CheckerModelChange.Set)
            {
                CheckerModelSetting set = new(alias);
                string json = JsonSerializer.Serialize(set, EventJson.Default.CheckerModelSetting);
                try
                {
                    await store.WriteAsync(new WriteCommand([new SetSetting(KeyFor(provider.Id.Value), json, time.GetUtcNow())], Flush: true), CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is StoreWriteException or InvalidOperationException or System.Threading.Channels.ChannelClosedException)
                {
                    return CheckerModelChange.NotSaved;
                }

                _set = set;
                Interlocked.Increment(ref _choices);
            }

            return change;
        }
        finally
        {
            Changing.Release();
        }
    }

    private CheckerModel? Find(string alias) =>
        _listed.FirstOrDefault(model => model.Alias == alias) is ModelInfo found ? new CheckerModel(found.Alias, found.Model, StandingOf(found.Model, settings.Pin?.Version)) : null;

    private static CheckerModelSetting Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, EventJson.Default.CheckerModelSetting) is { Alias: not null } read ? read : new CheckerModelSetting(string.Empty);
        }
        catch (JsonException)
        {
            return new CheckerModelSetting(string.Empty);
        }
    }
}
