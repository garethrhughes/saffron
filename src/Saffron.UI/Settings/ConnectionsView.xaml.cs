using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionsView : ContentView
{
    private ConnectionsViewModel? _connections;

    public ConnectionsView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitContent();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_connections is not null)
        {
            _connections.Announced -= OnAnnounced;
            _connections.FocusAsked -= OnFocusAsked;
        }

        _connections = BindingContext as ConnectionsViewModel;
        if (_connections is not null)
        {
            _connections.Announced += OnAnnounced;
            _connections.FocusAsked += OnFocusAsked;
        }
    }

    private static void OnAnnounced(string text) => ScreenReader.Announce(text);

    // Once the bindings have drawn what the focus goes to.
    private void OnFocusAsked(ConnectionsFocus focus, object? item) => Dispatcher.Dispatch(() => TargetOf(focus, item)?.Focus());

    /// <summary>What has the keyboard after a press that took away what had it.</summary>
    internal VisualElement? TargetOf(ConnectionsFocus focus, object? item) => focus switch
    {
        ConnectionsFocus.AddForm => NameBox,
        ConnectionsFocus.AddButton => AddButton,
        _ => DetailView.TargetOf(focus, item as string) ?? AddButton,
    };

    // The frame's column is 640 wide at most and starts at the left; a narrower window gets what there is.
    private void FitContent()
    {
        double column = DetailColumn(Width);
        if (column <= 0)
        {
            return;
        }

        double padded = column + (2 * Metrics.Connections.DetailPaddingHorizontal);
        Notices.WidthRequest = column;
        None.WidthRequest = padded;
        AddForm.WidthRequest = padded;
        DetailView.FitColumn(column);
    }

    /// <summary>The width of the fields, the values and the tools in a page of <paramref name="width"/>.</summary>
    internal static double DetailColumn(double width) =>
        Math.Min(Metrics.Connections.ColumnMaxWidth, width - Metrics.Connections.ListWidth - (2 * Metrics.Connections.DetailPaddingHorizontal));
}
