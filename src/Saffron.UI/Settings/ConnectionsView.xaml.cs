using Saffron.UI.Controls;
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
            FitContent();
        }
    }

    private static void OnAnnounced(string text) => ScreenReader.Announce(text);

    // Once the bindings have drawn what the focus goes to.
    private void OnFocusAsked(ConnectionsFocus focus, object? item)
    {
        if (focus == ConnectionsFocus.ValueField)
        {
            DetailView.BringEntry();
        }

        // At once, while what is about to go still has the keyboard.
        if (focus == ConnectionsFocus.NotNow)
        {
            FileView.AfterAccept()?.Focus();
            return;
        }

        if (focus == ConnectionsFocus.ShowNow)
        {
            FileView.KeepKeyboard();
            return;
        }

        if (focus == ConnectionsFocus.Replaced)
        {
            AfterReplaced((string)item!)?.Focus();
            return;
        }

        if (focus == ConnectionsFocus.ProjectGone)
        {
            AfterGone((string)item!)?.Focus();
            return;
        }

        Dispatcher.Dispatch(() => TargetOf(focus, item)?.Focus());
    }

    /// <summary>What gets the keyboard when the connections of <paramref name="project"/> go; null when it is on none of them, and stays.</summary>
    internal VisualElement? AfterReplaced(string project) =>
        KeyboardFocus.IsIn(DetailView)
        || FileView.IsInWhatWaits
        || List.GetVisualTreeDescendants().OfType<ContentButton>().Any(button => button.BindingContext is ConnectionListRow row && row.Ref.ProjectId == project && KeyboardFocus.IsIn(button))
            ? TargetOf(ConnectionsFocus.FileRow, project)
            : null;

    /// <summary>What gets the keyboard when all of <paramref name="project"/> leaves the list; null when it is on none of it, and stays.</summary>
    internal VisualElement? AfterGone(string project)
    {
        ContentButton[] rows = [.. List.GetVisualTreeDescendants().OfType<ContentButton>()];
        return (_connections?.File?.ProjectId == project && KeyboardFocus.IsIn(FileView)) || rows.Any(row => IsOf(row, project) && KeyboardFocus.IsIn(row))
            ? AddButton.IsEnabled ? AddButton : rows.FirstOrDefault(row => !IsOf(row, project)) ?? (VisualElement)AddButton
            : null;
    }

    private static bool IsOf(ContentButton row, string project) =>
        row.BindingContext is ConnectionListRow connection && connection.Row.Ref.ProjectId == project || row.BindingContext is ConnectionFileRow file && file.ProjectId == project;

    /// <summary>What has the keyboard after a press that took away what had it.</summary>
    internal VisualElement? TargetOf(ConnectionsFocus focus, object? item) => focus switch
    {
        ConnectionsFocus.AddForm => NameBox,
        ConnectionsFocus.AddButton => AddOrFirst,
        ConnectionsFocus.Leftover => item is null ? AddOrFirst : List.GetVisualTreeDescendants().OfType<Button>().FirstOrDefault(button => ReferenceEquals(button.BindingContext, item)) ?? AddOrFirst,
        ConnectionsFocus.FileRow => List.GetVisualTreeDescendants().OfType<ContentButton>().FirstOrDefault(button => button.BindingContext is ConnectionFileRow row && row.ProjectId == item as string) ?? AddOrFirst,
        _ => DetailView.TargetOf(focus, item as string) ?? AddButton,
    };

    // Add is dead while the file has a mistake; the list isn't.
    private VisualElement AddOrFirst => AddButton.IsEnabled ? AddButton : List.GetVisualTreeDescendants().OfType<ContentButton>().FirstOrDefault() ?? (VisualElement)AddButton;

    // The frame's column is 640 wide at most and starts at the left; a narrower window gets what there is.
    private void FitContent()
    {
        double column = DetailColumn(Width);
        if (column <= 0)
        {
            return;
        }

        // What is over goes in the space at the right. A width asked for would not do: the GTK backend measures what is inside at the width there
        // is, not at the one asked for, and a sentence that wraps only at the smaller one then lies over what is under it.
        double rest = Width - Metrics.Connections.ListWidth - (2 * Metrics.Connections.DetailPaddingHorizontal) - column;
        Notices.Margin = WithRest(Metrics.Connections.NoticesMargin, rest);
        None.Padding = AddForm.Padding = WithRest(Metrics.Connections.DetailPadding, rest);
        DetailView.FitColumn(column, rest);
        FileView.FitColumn(rest);
        if (_connections is not null)
        {
            _connections.IsNarrow = ConnectionDetailView.IsNarrow(column);
        }
    }

    private static Thickness WithRest(Thickness space, double rest) => new(space.Left, space.Top, space.Right + rest, space.Bottom);

    /// <summary>The width of the fields, the values and the tools in a page of <paramref name="width"/>.</summary>
    internal static double DetailColumn(double width) =>
        Math.Min(Metrics.Connections.ColumnMaxWidth, width - Metrics.Connections.ListWidth - (2 * Metrics.Connections.DetailPaddingHorizontal));
}
