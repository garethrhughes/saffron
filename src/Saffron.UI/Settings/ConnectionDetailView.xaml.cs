using System.ComponentModel;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionDetailView : ContentView
{
    private ConnectionDetailViewModel? _connection;

    public ConnectionDetailView() => InitializeComponent();

    internal void FitColumn(double width) => Column.WidthRequest = width;

    /// <summary>What <paramref name="focus"/> stands for here; null when this connection has no such thing to focus.</summary>
    internal VisualElement? TargetOf(ConnectionsFocus focus, string? value) => focus switch
    {
        ConnectionsFocus.ValueField => _connection?.ValueEntry is { AsksName: true } ? ValueNameBox : ValueBox,
        ConnectionsFocus.Value => ValueRows.Children.OfType<View>().FirstOrDefault(row => row.BindingContext is ConnectionValueLine line && line.Name == value) is { } found
            ? found.GetVisualTreeDescendants().OfType<ContentButton>().FirstOrDefault(button => button.IsEnabled) ?? AddValueButton
            : AddValueButton,
        ConnectionsFocus.AgentChip => AgentChips.GetVisualTreeDescendants().OfType<ContentButton>().LastOrDefault(),
        ConnectionsFocus.StartButton => _connection is { CanStart: true } ? StartButton : RemoveButton,
        _ => null,
    };

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_connection is not null)
        {
            _connection.PropertyChanged -= OnConnectionChanged;
        }

        _connection = BindingContext as ConnectionDetailViewModel;
        if (_connection is not null)
        {
            _connection.PropertyChanged += OnConnectionChanged;
            FitArguments();
        }
    }

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ConnectionDetailViewModel.ArgumentLines))
        {
            FitArguments();
        }
    }

    // The arguments are one on each line, so their box is as high as they are many, up to a point.
    private void FitArguments() => ArgumentsBox.HeightRequest = ArgumentsHeight(_connection?.ArgumentLines ?? 1);

    internal static double ArgumentsHeight(int lines) =>
        Metrics.Connections.FieldHeight + ((Math.Clamp(lines, 1, Metrics.Connections.ArgumentLinesMost) - 1) * Metrics.Connections.FieldLine);
}
