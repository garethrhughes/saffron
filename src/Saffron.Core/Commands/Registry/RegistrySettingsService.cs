using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Contracts.Sandbox;
using Saffron.Core.Storage;

namespace Saffron.Core.Commands.Registry;

/// <summary>
/// Feature 0025, AC-1: the package registries agent commands may reach, and the switch, kept in Saffron's own settings (the
/// settings table of its database in the app-data folder) and nowhere else: no project file is read for them. Until the user
/// changes them, the switch is on and the list is <see cref="RegistryHosts.Defaults"/>. Each saved entry is checked again when it
/// is read; a stored value that cannot be read gives commands nothing (a list that cannot be read is empty, a switch is off),
/// with a problem the settings show, never the defaults. Every command's policy takes <see cref="Current"/>. Never logs an entry.
/// </summary>
internal sealed class RegistrySettingsService(IThreadStore store, TimeProvider time) : IRegistrySettings
{
    /// <summary>The switch: JSON <c>true</c> or <c>false</c>. Absent until the user changes it, which is on.</summary>
    public const string AccessKey = "sandbox.registry_access";

    /// <summary>The list: a JSON array of entries as Saffron compares them, in the user's order. Absent until the user changes it.</summary>
    public const string HostsKey = "sandbox.registry_hosts";

    private const string UnreadableList = "Saffron couldn't read the saved list of registries, so commands reach none of them. Add them again.";

    private const string UnreadableAccess = "Saffron couldn't read whether commands may reach package registries, so they can't. Turn it on again.";

    private readonly Lock _gate = new();

    /// <summary><see cref="Current"/> may be another now.</summary>
    public event Action? Changed;

    /// <summary>The last change: each waits for the one before it, so two changes never write over each other.</summary>
    private Task _changing = Task.CompletedTask;

    private volatile bool _on = true;

    /// <summary>The user's own list once changed; null while it is the defaults.</summary>
    private volatile string[]? _listed;

    private volatile string? _listProblem;

    private volatile string? _accessProblem;

    /// <summary>The entries every command is given now: none while the switch is off.</summary>
    public IReadOnlyList<string> Current => _on ? Entries : [];

    private IReadOnlyList<string> Entries => _listed ?? RegistryHosts.Defaults;

    /// <summary>Reads the stored switch and list, at the engine's start.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        string? access = await store.ReadSettingAsync(AccessKey, cancellationToken).ConfigureAwait(false);
        bool? on = access is null ? true : ParseAccess(access);
        _on = on ?? false;
        _accessProblem = on is null ? UnreadableAccess : null;

        string? hosts = await store.ReadSettingAsync(HostsKey, cancellationToken).ConfigureAwait(false);
        if (hosts is null)
        {
            _listed = null;
            _listProblem = null;
            return;
        }

        string[]? stored = ParseHosts(hosts);
        _listProblem = stored is null ? UnreadableList : null;
        _listed = stored ?? [];
    }

    public Task<RegistrySettingsList> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(List(problem: null));

    public Task<RegistrySettingsList> SetOnAsync(bool allowed, CancellationToken cancellationToken) =>
        ChangeAsync(async token =>
        {
            await WriteAsync(AccessKey, allowed ? "true" : "false", token).ConfigureAwait(false);
            _on = allowed;
            _accessProblem = null;
        }, cancellationToken);

    public Task<RegistrySettingsList> AddAsync(string entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        RegistryEntryCheck check = RegistryHosts.Check(entry);
        if (check.Entry is not string canonical)
        {
            return Task.FromResult(List(check.Refusal));
        }

        return ChangeListAsync(current => current.Contains(canonical, StringComparer.Ordinal) ? current : [.. current, canonical], cancellationToken);
    }

    public Task<RegistrySettingsList> RemoveAsync(string entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return ChangeListAsync(current => [.. current.Where(listed => !string.Equals(listed, entry, StringComparison.Ordinal))], cancellationToken);
    }

    private Task<RegistrySettingsList> ChangeListAsync(Func<string[], string[]> change, CancellationToken cancellationToken) =>
        ChangeAsync(async token =>
        {
            string[] changed = change([.. Entries]);
            await WriteAsync(HostsKey, JsonSerializer.Serialize(changed, RegistryJson.Default.StringArray), token).ConfigureAwait(false);
            _listed = changed;
            _listProblem = null;
        }, cancellationToken);

    private Task<RegistrySettingsList> ChangeAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Task<RegistrySettingsList> changed = ChangeAfterAsync(_changing, change, cancellationToken);
            _changing = changed;
            return changed;
        }
    }

    private async Task<RegistrySettingsList> ChangeAfterAsync(Task previous, Func<CancellationToken, Task> change, CancellationToken cancellationToken)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await change(cancellationToken).ConfigureAwait(false);
        Changed?.Invoke();
        return List(problem: null);
    }

    private async Task WriteAsync(string key, string json, CancellationToken cancellationToken) =>
        await store.WriteAsync(new WriteCommand([new SetSetting(key, json, time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);

    private RegistrySettingsList List(string? problem) =>
        new(_on, [.. Entries], Defaults: _listed is null, problem ?? _accessProblem ?? _listProblem);

    private static bool? ParseAccess(string json) => json.Trim() switch
    {
        "true" => true,
        "false" => false,
        _ => null,
    };

    /// <summary>The stored entries, or null when the value is not an array of entries Saffron would save now, as it saves them.</summary>
    private static string[]? ParseHosts(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, RegistryJson.Default.StringArray) is string[] entries
                && entries.All(entry => entry is not null && RegistryHosts.Check(entry).Entry == entry)
                ? entries
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

[JsonSerializable(typeof(string[]))]
internal sealed partial class RegistryJson : JsonSerializerContext;
