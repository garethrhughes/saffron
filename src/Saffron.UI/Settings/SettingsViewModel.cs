using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Providers;
using Saffron.UI.Threads;

namespace Saffron.UI.Settings;

/// <summary>One row of the Settings side panel.</summary>
public sealed partial class SettingsSection(string name, IRelayCommand<SettingsSection> select) : ObservableObject
{
    public string Name { get; } = name;

    public IRelayCommand<SettingsSection> SelectCommand { get; } = select;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>
/// Settings (docs/design/Providers.dc.html): six sections, of which Providers (slice 1), General (feature 0037) and
/// Connections (feature 0040) are built. The others open the "Not in this version yet." page.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    public const string ProvidersSection = "Providers";
    public const string GeneralSection = "General";
    public const string ConnectionsSection = "Connections";

    private readonly ProviderDirectory _directory;

    /// <param name="git">The Git line's view model; null draws no Git line.</param>
    /// <param name="toolchains">The toolchain folders commands may read (ADR 0059); null draws no list.</param>
    /// <param name="registries">The package registries commands may reach (feature 0025); null draws no card.</param>
    /// <param name="general">The General page (feature 0037, AC-16); null leaves it not built.</param>
    /// <param name="connections">The Connections page (feature 0040); null leaves it not built.</param>
    public SettingsViewModel(
        ProviderDirectory directory, GitLineViewModel? git = null, ToolchainFoldersViewModel? toolchains = null, RegistryAccessViewModel? registries = null,
        GeneralSettingsViewModel? general = null, ConnectionsViewModel? connections = null)
    {
        _directory = directory;
        Git = git;
        Toolchains = toolchains;
        Registries = registries;
        General = general;
        Connections = connections;
        RelayCommand<SettingsSection> select = new(section => Select(section!.Name));
        Sections = [.. new[] { GeneralSection, ProvidersSection, ConnectionsSection, "Projects", "Appearance", "Keyboard" }.Select(name => new SettingsSection(name, select))];
        Select(ProvidersSection);
        _directory.Changed += OnCardsChanged;
        OnCardsChanged();
    }

    public string PanelTitle { get; } = "SETTINGS";

    public string ProvidersTitle { get; } = ProvidersSection;

    public string ProvidersSubtitle { get; } = "Where models come from. Agents and workflow steps pick a provider and a model from this list.";

    public IReadOnlyList<SettingsSection> Sections { get; }

    public ObservableCollection<ProviderCardViewModel> Cards { get; } = [];

    /// <summary>
    /// The Git row, in its own card under the providers (feature 0004, section 9.6; DQ-53; delta 2026-12-07, item 8);
    /// null when the head gives none.
    /// </summary>
    public GitLineViewModel? Git { get; }

    public bool HasGit => Git is not null;

    /// <summary>
    /// The folders agent commands may read, read-only (ADR 0059): a placeholder under the Git card until the designer
    /// answers DQ-182; null when the head gives none.
    /// </summary>
    public ToolchainFoldersViewModel? Toolchains { get; }

    public bool HasToolchains => Toolchains is not null;

    /// <summary>The package registries agent commands may reach, and the switch (feature 0025): a placeholder until DQ-234; null when the head gives none.</summary>
    public RegistryAccessViewModel? Registries { get; }

    public bool HasRegistries => Registries is not null;

    /// <summary>The General page (SettingsGeneral); null when the head gives none.</summary>
    public GeneralSettingsViewModel? General { get; }

    public bool HasGeneral => General is not null;

    /// <summary>The Connections page (Connections); null when the head gives none.</summary>
    public ConnectionsViewModel? Connections { get; }

    public bool HasConnections => Connections is not null;

    /// <summary>The label above Git's card (ProvidersCard), upper case as the frame draws it.</summary>
    public string ToolsTitle { get; } = "TOOLS SAFFRON RUNS";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProviders), nameof(IsGeneral), nameof(IsConnections), nameof(IsBuilt))]
    public partial string SelectedSection { get; private set; } = ProvidersSection;

    public bool IsProviders => SelectedSection == ProvidersSection;

    public bool IsGeneral => HasGeneral && SelectedSection == GeneralSection;

    public bool IsConnections => HasConnections && SelectedSection == ConnectionsSection;

    /// <summary>False for a section that opens the "Not in this version yet." page.</summary>
    public bool IsBuilt => IsProviders || IsGeneral || IsConnections;

    public void Select(string name)
    {
        SelectedSection = name;
        if (IsGeneral)
        {
            _ = General!.RefreshAsync();
        }

        if (IsConnections)
        {
            Connections!.Show();
        }
        else
        {
            Connections?.Hide();
        }

        foreach (SettingsSection section in Sections)
        {
            section.IsSelected = section.Name == name;
        }
    }

    /// <summary>Settings was opened: the page it opens on is read again.</summary>
    public Task RefreshShownAsync()
    {
        if (IsConnections)
        {
            Connections!.Show();
        }

        return IsProviders ? RefreshAsync() : IsGeneral ? General!.RefreshAsync() : Task.CompletedTask;
    }

    /// <summary>Settings left the screen: the Connections page follows the engine only while it is on it, and keeps no value typed there.</summary>
    public void Leave() => Connections?.Hide();

    /// <summary>Providers was opened: look again for each provider's program and keychain, without a prompt.</summary>
    public Task RefreshAsync()
    {
        ProviderId[] providers = [.. Cards.Select(card => card.Id)];
        IProviderSettings settings = _directory.Settings;
        Task git = Git?.RefreshAsync() ?? Task.CompletedTask;
        Task toolchains = Toolchains?.RefreshAsync() ?? Task.CompletedTask;
        Task registries = Registries?.RefreshAsync() ?? Task.CompletedTask;
        Task cards = Task.Run(async () =>
        {
            foreach (ProviderId provider in providers)
            {
                await settings.RefreshAsync(provider, mayPrompt: false, CancellationToken.None).ConfigureAwait(false);
            }
        });
        return Task.WhenAll(cards, git, toolchains, registries);
    }

    public void Detach() => _directory.Changed -= OnCardsChanged;

    // A card keeps its view model across updates, so what is typed in its field survives a refresh.
    private void OnCardsChanged()
    {
        IReadOnlyList<ProviderCard> cards = _directory.Cards;
        for (int index = Cards.Count - 1; index >= 0; index--)
        {
            if (!cards.Any(card => card.Id == Cards[index].Id))
            {
                Cards.RemoveAt(index);
            }
        }

        foreach (ProviderCard card in cards)
        {
            if (Cards.FirstOrDefault(candidate => candidate.Id == card.Id) is { } existing)
            {
                existing.Update(card);
            }
            else
            {
                Cards.Add(new ProviderCardViewModel(_directory.Settings, card));
            }
        }
    }
}
