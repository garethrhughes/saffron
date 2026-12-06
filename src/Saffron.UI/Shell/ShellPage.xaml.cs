using System.ComponentModel;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;
using Saffron.UI.Settings;

namespace Saffron.UI.Shell;

public sealed partial class ShellPage : ContentPage
{
    /// <summary>The words the Providers frame uses for its own unbuilt card.</summary>
    public const string NotBuiltYet = "Not in this version yet.";

    private const string WorkspacePanelId = "aside:Projects and threads";
    private const string SettingsPanelId = "aside:Settings sections";
    private const string AgentsPanelId = "aside:Agents and skills";

    private readonly ShellViewModel _shell;
    private SettingsViewModel? _settings;

    public ShellPage(ShellViewModel viewModel)
    {
        _shell = viewModel;
        BindingContext = viewModel;
        InitializeComponent();
        viewModel.PropertyChanged += OnShellChanged;
        Follow();
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ShellViewModel.SelectedDestination) or nameof(ShellViewModel.Settings) or nameof(ShellViewModel.Stage))
        {
            Follow();
        }
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SettingsViewModel.IsProviders))
        {
            Follow();
        }
    }

    // What XAML cannot say without a converter: the panel's design id follows the destination, and the
    // "not built" page is shown for every Settings section but Providers.
    private void Follow()
    {
        if (!ReferenceEquals(_settings, _shell.Settings))
        {
            if (_settings is not null)
            {
                _settings.PropertyChanged -= OnSettingsChanged;
            }

            _settings = _shell.Settings;
            if (_settings is not null)
            {
                _settings.PropertyChanged += OnSettingsChanged;
            }
        }

        string panel = _shell.SelectedDestination switch
        {
            RailDestination.Settings => SettingsPanelId,
            RailDestination.AgentsAndSkills => AgentsPanelId,
            _ => WorkspacePanelId,
        };
        DesignId.SetId(SidePanel, panel);
        SemanticProperties.SetDescription(SidePanel, panel[(panel.IndexOf(':', StringComparison.Ordinal) + 1)..]);
        SectionNotBuilt.IsVisible = _settings is { IsProviders: false };
    }
}
