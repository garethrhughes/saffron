using Saffron.Contracts.Sandbox;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The package registries list for the fixtures (feature 0025): on, with two entries, so the Providers page draws the
/// placeholder card (DQ-234). The switch, Remove and Add change it in memory.
/// </summary>
public sealed class FakeRegistrySettings : IRegistrySettings
{
    private readonly Lock _gate = new();
    private readonly List<string> _entries = ["registry.npmjs.org", "api.nuget.org"];
    private bool _on = true;
    private bool _changed;

    public Task<RegistrySettingsList> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(List());

    public Task<RegistrySettingsList> SetOnAsync(bool allowed, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _on = allowed;
            return Task.FromResult(List());
        }
    }

    public Task<RegistrySettingsList> AddAsync(string entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            _changed = true;
            _entries.Add(entry);
            return Task.FromResult(List());
        }
    }

    public Task<RegistrySettingsList> RemoveAsync(string entry, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _changed = true;
            _entries.Remove(entry);
            return Task.FromResult(List());
        }
    }

    private RegistrySettingsList List()
    {
        lock (_gate)
        {
            return new RegistrySettingsList(_on, [.. _entries], Defaults: !_changed);
        }
    }
}
