using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionDetailView : ContentView
{
    private const double NarrowWidth = (2 * Metrics.Connections.FieldMinWidth) + Metrics.Connections.FieldGap;
    private const int HeaderColumns = 5;

    private ConnectionDetailViewModel? _connection;

    public ConnectionDetailView() => InitializeComponent();

    /// <summary>The fields of a value, just opened, come into view with what is said over them and their buttons.</summary>
    internal void BringEntry() => Page.Bring(ValueEntryBox, Metrics.Connections.NoticeGap);

    internal static bool IsNarrow(double width) => width < NarrowWidth;

    /// <param name="width">The column's width.</param>
    /// <param name="rest">What is left at its right.</param>
    internal void FitColumn(double width, double rest)
    {
        Column.Margin = new Thickness(0, 0, rest, 0);

        // The frame's header wraps, and its fields are at least 200 wide or one under the other.
        bool narrow = IsNarrow(width);
        Grid.SetRow(StateLine, narrow ? 1 : 0);
        Grid.SetColumn(StateLine, narrow ? 0 : 1);
        Grid.SetColumnSpan(StateLine, narrow ? HeaderColumns : 1);
        Grid.SetRow(ArgumentsField, narrow ? 1 : 0);
        Grid.SetColumn(ArgumentsField, narrow ? 0 : 1);
        Grid.SetColumnSpan(CommandField, narrow ? 2 : 1);
        Grid.SetColumnSpan(ArgumentsField, narrow ? 2 : 1);
        ArgumentsField.Margin = new Thickness(0, narrow ? Metrics.Connections.FieldGap : 0, 0, 0);
    }

    /// <summary>What <paramref name="focus"/> stands for here; null when this connection has no such thing to focus.</summary>
    internal VisualElement? TargetOf(ConnectionsFocus focus, string? value) => focus switch
    {
        ConnectionsFocus.ValueField => _connection?.ValueEntry is { AsksName: true } ? ValueNameBox : ValueBox,
        ConnectionsFocus.Value => ValueRows.Children.OfType<View>().FirstOrDefault(row => row.BindingContext is ConnectionValueLine line && line.Name == value) is { } found
            ? found.GetVisualTreeDescendants().OfType<ContentButton>().FirstOrDefault(button => button.IsEnabled) ?? AddValueButton
            : AddValueButton,
        ConnectionsFocus.AgentChip => AgentChips.GetVisualTreeDescendants().OfType<ContentButton>().LastOrDefault(),
        ConnectionsFocus.StartButton => _connection is { CanStart: true } ? StartButton : RemoveButton.IsVisible ? RemoveButton : null,
        _ => null,
    };

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        _connection = BindingContext as ConnectionDetailViewModel;
    }
}
