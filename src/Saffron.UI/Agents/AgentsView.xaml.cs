using System.ComponentModel;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Agents;

public partial class AgentsView : ContentView
{
    private AgentsViewModel? _agents;

    public AgentsView() => InitializeComponent();

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_agents is not null)
        {
            _agents.PropertyChanged -= OnAgentsChanged;
            _agents.Announced -= OnAnnounced;
        }

        _agents = BindingContext as AgentsViewModel;
        if (_agents is not null)
        {
            _agents.PropertyChanged += OnAgentsChanged;
            _agents.Announced += OnAnnounced;
        }
    }

    /// <summary>Export's path, said to a screen reader (DQ-117).</summary>
    private static void OnAnnounced(string text) => ScreenReader.Announce(text);

    /// <summary>A box that opens in an item's place takes the focus: Add a file's (DQ-109) and the Git address (DQ-116).</summary>
    private void OnAgentsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_agents is not { } agents)
        {
            return;
        }

        if (args.PropertyName == nameof(AgentsViewModel.IsAddingFile) && agents.IsAddingFile)
        {
            Dispatcher.Dispatch(() => AddFileBox.Focus());
        }
        else if (args.PropertyName == nameof(AgentsViewModel.IsEnteringGitAddress) && agents.IsEnteringGitAddress)
        {
            Dispatcher.Dispatch(() => GitAddressBox.Focus());
        }
    }

    /// <summary>Add a file's box has the focus: Esc there cancels it (DQ-109).</summary>
    private void OnAddFileFocused(object? sender, FocusEventArgs args) => _agents?.AddFileFocusGainedCommand.Execute(null);

    /// <summary>Focus left Add a file's box: an empty one cancels (DQ-109).</summary>
    private void OnAddFileUnfocused(object? sender, FocusEventArgs args) => _agents?.AddFileFocusLostCommand.Execute(null);
}
