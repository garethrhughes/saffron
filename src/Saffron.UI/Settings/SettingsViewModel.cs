using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Providers;
using Saffron.UI.Controls;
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
/// Settings (docs/design/Providers.dc.html, SettingsSandbox): seven sections. Appearance and Keyboard are not built and open the
/// "Not in this version yet." page.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    public const string ProvidersSection = "Providers";
    public const string GeneralSection = "General";
    public const string ConnectionsSection = "Connections";
    public const string SandboxSection = "Sandbox";
    public const string ProjectsSection = "Projects";

    private readonly ProviderDirectory _directory;
    private readonly DialogPresenter? _dialogs;

    /// <param name="git">The Git line's view model; null draws no Git line.</param>
    /// <param name="projects">The Projects page (feature 0047, round D); null leaves it not built.</param>
    /// <param name="sandbox">The Sandbox page: the package registries and folders of commands (feature 0047, round D); null leaves it not built.</param>
    /// <param name="general">The General page (feature 0037, AC-16); null leaves it not built.</param>
    /// <param name="connections">The Connections page (feature 0040); null leaves it not built.</param>
    /// <param name="dialogs">Where the warning before an untested model is shown (feature 0046); without it, none can be chosen.</param>
    public SettingsViewModel(
        ProviderDirectory directory, GitLineViewModel? git = null, SandboxSettingsViewModel? sandbox = null,
        GeneralSettingsViewModel? general = null, ConnectionsViewModel? connections = null, ProjectsSettingsViewModel? projects = null, DialogPresenter? dialogs = null)
    {
        _directory = directory;
        _dialogs = dialogs;
        Git = git;
        Sandbox = sandbox;
        General = general;
        Connections = connections;
        Projects = projects;
        RelayCommand<SettingsSection> select = new(section => Select(section!.Name));
        Sections = [.. new[] { GeneralSection, ProvidersSection, ConnectionsSection, ProjectsSection, "Appearance", "Keyboard", SandboxSection }.Select(name => new SettingsSection(name, select))];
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

    /// <summary>The Sandbox page (SettingsSandbox); null when the head gives none.</summary>
    public SandboxSettingsViewModel? Sandbox { get; }

    public bool HasSandbox => Sandbox is not null;

    /// <summary>The General page (SettingsGeneral); null when the head gives none.</summary>
    public GeneralSettingsViewModel? General { get; }

    public bool HasGeneral => General is not null;

    /// <summary>The Connections page (Connections); null when the head gives none.</summary>
    public ConnectionsViewModel? Connections { get; }

    public bool HasConnections => Connections is not null;

    /// <summary>The Projects page (SettingsProjectCommands); null when the head gives none.</summary>
    public ProjectsSettingsViewModel? Projects { get; }

    public bool HasProjects => Projects is not null;

    /// <summary>The label above Git's card (ProvidersCard), upper case as the frame draws it.</summary>
    public string ToolsTitle { get; } = "TOOLS SAFFRON RUNS";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProviders), nameof(IsGeneral), nameof(IsConnections), nameof(IsSandbox), nameof(IsProjects), nameof(IsBuilt))]
    public partial string SelectedSection { get; private set; } = ProvidersSection;

    public bool IsProviders => SelectedSection == ProvidersSection;

    public bool IsGeneral => HasGeneral && SelectedSection == GeneralSection;

    public bool IsConnections => HasConnections && SelectedSection == ConnectionsSection;

    public bool IsSandbox => HasSandbox && SelectedSection == SandboxSection;

    public bool IsProjects => HasProjects && SelectedSection == ProjectsSection;

    /// <summary>False for a section that opens the "Not in this version yet." page.</summary>
    public bool IsBuilt => IsProviders || IsGeneral || IsConnections || IsSandbox || IsProjects;

    public void Select(string name)
    {
        SelectedSection = name;
        if (!IsProviders)
        {
            CloseLists();
        }

        if (IsGeneral)
        {
            _ = General!.RefreshAsync();
        }

        if (IsSandbox)
        {
            _ = Sandbox!.RefreshAsync();
        }

        if (IsProjects)
        {
            _ = Projects!.RefreshAsync();
        }
        else
        {
            Projects?.Leave();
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

        return IsProviders ? RefreshAsync() : IsGeneral ? General!.RefreshAsync() : IsSandbox ? Sandbox!.RefreshAsync() : IsProjects ? Projects!.RefreshAsync() : Task.CompletedTask;
    }

    /// <summary>Settings left the screen: the Connections page follows the engine only while it is on it, and neither it nor Projects keeps what was typed there.</summary>
    public void Leave()
    {
        Connections?.Hide();
        Projects?.Leave();
        CloseLists();
    }

    private void CloseLists()
    {
        foreach (ProviderCardViewModel card in Cards)
        {
            card.CloseAnswersMenu();
        }
    }

    /// <summary>Providers was opened: look again for each provider's program and keychain, without a prompt.</summary>
    public Task RefreshAsync()
    {
        ProviderId[] providers = [.. Cards.Select(card => card.Id)];
        IProviderSettings settings = _directory.Settings;
        Task git = Git?.RefreshAsync() ?? Task.CompletedTask;
        Task cards = Task.Run(async () =>
        {
            foreach (ProviderId provider in providers)
            {
                await settings.RefreshAsync(provider, mayPrompt: false, CancellationToken.None).ConfigureAwait(false);
            }
        });
        return Task.WhenAll(cards, git);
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
                Cards[index].CloseAnswersMenu();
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
                Cards.Add(new ProviderCardViewModel(_directory.Settings, card, _dialogs));
            }
        }
    }
}
