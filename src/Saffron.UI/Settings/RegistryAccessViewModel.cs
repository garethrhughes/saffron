using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Sandbox;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>One listed registry: the entry as Saffron compares it, and Remove. While the switch is off its name is at half strength.</summary>
public sealed partial class RegistryEntryItem(string entry, bool isReached, Func<string, Task> remove) : ObservableObject
{
    public string Entry { get; } = entry;

    public double Strength { get; } = isReached ? 1 : Metrics.SandboxPage.OffStrength;

    public string RemoveName => $"Remove {Entry}";

    [RelayCommand]
    private Task RemoveAsync() => remove(Entry);
}

/// <summary>
/// The package registries commands may reach (feature 0025, AC-1), on Settings, Sandbox (feature 0047, round D; DQ-234, SettingsSandbox): the switch, each entry with
/// Remove, and a field and Add for another, with the reason one is refused. Off keeps the entries. The engine is asked off the UI thread; its answer is applied on it.
/// </summary>
public sealed partial class RegistryAccessViewModel(IRegistrySettings settings, IUiDispatcher ui) : ObservableObject
{
    private const string CouldNotRead = "Couldn't read the list.";

    private const string CouldNotSave = "Couldn't save the change.";

    /// <summary>The request whose answer may be shown: an earlier one answering late is stale.</summary>
    private int _latest;

    public string Title { get; } = "PACKAGE REGISTRIES";

    public string SwitchName { get; } = "Let commands reach package registries";

    /// <summary>What off means, the same line whichever the switch says, so it is never read as the state it is in (infosec's words).</summary>
    public string SwitchDetail { get; } = "When this is off, new commands reach none of them, and a restore needs the network. One that is already running keeps them until it ends.";

    public string Sentence { get; } =
        "Agent commands and workflow checks can download packages from these hosts over HTTPS, through Saffron's own proxy, without asking for the network, and can send data to them too. Unless you allow a command the network, it can't reach anything else. An entry is a host name, or *. and a name for its subdomains. "
        + "Agents are told the names on this list, so they also go to the provider of the agent's model.";

    public string DefaultsText { get; } = "Saffron's defaults. Remove any you don't want commands to reach.";

    public string EmptyText { get; } = "No registries: commands reach none, and a restore needs the network.";

    public string FieldHint { get; } = "registry.example.com";

    public ObservableCollection<RegistryEntryItem> Entries { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial bool IsOn { get; private set; } = true;

    /// <summary>What assistive technology hears of the switch, after its name.</summary>
    public string StateText => IsOn ? "On" : "Off";

    [ObservableProperty]
    public partial string NewEntry { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    [ObservableProperty]
    public partial bool IsDefaults { get; private set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>Settings was opened: the switch and the list as they stand.</summary>
    public Task RefreshAsync() => ApplyAsync(() => settings.ReadAsync(CancellationToken.None), added: null, CouldNotRead);

    [RelayCommand]
    private Task ToggleAsync()
    {
        bool allowed = !IsOn;
        return ApplyAsync(() => settings.SetOnAsync(allowed, CancellationToken.None), added: null, CouldNotSave);
    }

    /// <summary>Add: the typed entry, kept in the field when it is not added, with the reason under it.</summary>
    [RelayCommand]
    private Task AddAsync()
    {
        string entry = NewEntry.Trim();
        return entry.Length == 0 ? Task.CompletedTask : ApplyAsync(() => settings.AddAsync(entry, CancellationToken.None), added: entry, CouldNotSave);
    }

    private Task RemoveAsync(string entry) => ApplyAsync(() => settings.RemoveAsync(entry, CancellationToken.None), added: null, CouldNotSave);

    /// <summary>
    /// Asks the engine off the UI thread and shows its answer, unless a later request was made meanwhile. A failure keeps what
    /// is shown and says so in <see cref="Problem"/>.
    /// </summary>
    private async Task ApplyAsync(Func<Task<RegistrySettingsList>> ask, string? added, string failed)
    {
        int request = Interlocked.Increment(ref _latest);
        RegistrySettingsList list;
        try
        {
            list = await Task.Run(ask).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // The engine's own failure (a store that could not be written or read): nothing of it is shown but the sentence.
            ui.Post(() =>
            {
                if (request == Volatile.Read(ref _latest))
                {
                    Problem = failed;
                }
            });
            return;
        }

        ui.Post(() =>
        {
            if (request != Volatile.Read(ref _latest))
            {
                return;
            }

            Entries.Clear();
            foreach (string entry in list.Entries)
            {
                Entries.Add(new RegistryEntryItem(entry, list.On, RemoveAsync));
            }

            IsOn = list.On;
            IsDefaults = list.Defaults && list.Entries.Count > 0;
            IsEmpty = list.Entries.Count == 0;
            Problem = list.Problem ?? string.Empty;
            if (added is not null && list.Problem is null && NewEntry.Trim() == added)
            {
                NewEntry = string.Empty;
            }
        });
    }
}
