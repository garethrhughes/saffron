using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Sandbox;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>One listed registry: the entry as Saffron compares it, and Remove.</summary>
public sealed partial class RegistryEntryItem(string entry, Func<string, Task> remove) : ObservableObject
{
    public string Entry { get; } = entry;

    [RelayCommand]
    private Task RemoveAsync() => remove(Entry);
}

/// <summary>
/// Feature 0025, AC-1: the package registries agent commands may reach, a placeholder card under the toolchain folders, built
/// from existing controls until the designer answers DQ-234. The switch, "Let commands reach package registries", is a state
/// line and a Turn off or Turn on button (there is no switch control yet); each entry with Remove; a field and Add for another,
/// with the reason one is refused. The engine is asked off the UI thread; its answer is applied on it.
/// </summary>
public sealed partial class RegistryAccessViewModel(IRegistrySettings settings, IUiDispatcher ui) : ObservableObject
{
    private const string CouldNotRead = "Couldn't read the list.";

    private const string CouldNotSave = "Couldn't save the change.";

    /// <summary>The request whose answer may be shown: an earlier one answering late is stale.</summary>
    private int _latest;

    public string Title { get; } = "PACKAGE REGISTRIES COMMANDS CAN REACH";

    public string SwitchName { get; } = "Let commands reach package registries";

    public string Sentence { get; } =
        "Agent commands and workflow checks can download packages from these hosts over HTTPS, through Saffron's own proxy, without asking for the network. A command can't reach anything else. An entry is a host name, or *. and a name for its subdomains.";

    public string DefaultsText { get; } = "Saffron's defaults. Remove any you don't want commands to reach.";

    public string EmptyText { get; } = "No registries: commands reach none, and a restore needs the network.";

    public string FieldHint { get; } = "registry.example.com";

    public ObservableCollection<RegistryEntryItem> Entries { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText), nameof(StateText), nameof(ToggleDescription))]
    public partial bool IsOn { get; private set; } = true;

    public string ToggleText => IsOn ? "Turn off" : "Turn on";

    public string StateText => IsOn
        ? "On: commands reach the registries listed here."
        : "Off: commands reach none of them, and a restore needs the network.";

    /// <summary>What assistive technology hears for the button: the switch's name, its state, and what the button does.</summary>
    public string ToggleDescription => SwitchName + ": " + (IsOn ? "on" : "off") + ". " + ToggleText;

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
                Entries.Add(new RegistryEntryItem(entry, RemoveAsync));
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
