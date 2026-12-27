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
        ConnectionAddressView.TellPresses(AddItButton, () => _connections?.Add.Web.AddressField);
        KeyboardFocus.SetLeft(CommandBox, OnFormFieldLeft);
        KeyboardFocus.SetLeft(ArgumentsBox, OnFormFieldLeft);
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

    /// <summary>What was typed there is looked at once the field is left (issue #86, AC-32).</summary>
    private void OnFormFieldLeft()
    {
        if (_connections is { IsAdding: true } page)
        {
            page.Add.Form.LookSoon();
        }
    }

    // The keyboard was in the connection's sign-in as its buttons were about to change.
    private bool _wasInSignIn;

    // What has it meanwhile, while the sign-in has no button, as a Sign out waits: it goes back once there is one, if the user left it there.
    private VisualElement? _standIn;

    // Once the bindings have drawn what the focus goes to.
    private void OnFocusAsked(ConnectionsFocus focus, object? item)
    {
        if (focus == ConnectionsFocus.ValueField)
        {
            DetailView.BringEntry();
        }

        if (focus == ConnectionsFocus.ClientId)
        {
            DetailView.BringClientId();
        }

        if (focus is ConnectionsFocus.FormShown or ConnectionsFocus.FormOffer or ConnectionsFocus.FormValue)
        {
            if (_connections is { IsAdding: true })
            {
                AddPage.Bring(PartOf(focus, item, LineView, FormView, _connections.Add.Form), Metrics.Connections.NoticeGap);
            }
            else
            {
                DetailView.BringForm(focus, item);
            }
        }

        if (focus == ConnectionsFocus.ImportRow)
        {
            ImportView.BringRow(item);
        }

        if (focus == ConnectionsFocus.FormShown)
        {
            return;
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

        if (focus is ConnectionsFocus.ImportRest or ConnectionsFocus.ImportNew)
        {
            AfterMore(focus, item)?.Focus();
            return;
        }

        if (focus == ConnectionsFocus.StartGone)
        {
            DetailView.LeaveStart();
            return;
        }

        if (focus == ConnectionsFocus.SignInChanging)
        {
            _wasInSignIn = DetailView.IsInSignIn || (_standIn is { } standIn && KeyboardFocus.IsIn(standIn));
            _standIn = null;
            return;
        }

        if (focus == ConnectionsFocus.SignInChanged)
        {
            if (!_wasInSignIn)
            {
                return;
            }

            _wasInSignIn = false;
            Dispatcher.Dispatch(() =>
            {
                VisualElement? target = TargetOf(ConnectionsFocus.SignIn, item);
                _standIn = _connections?.Detail?.SignIn is { HasButtons: false, IsEntering: false } ? target : null;
                target?.Focus();
            });
            return;
        }

        if (focus == ConnectionsFocus.ProjectGone)
        {
            AfterGone((string)item!)?.Focus();
            return;
        }

        Dispatcher.Dispatch(() => TargetOf(focus, item)?.Focus());
    }

    /// <summary>What gets the keyboard from a button of the import list that showed more and now goes; null when it isn't on that, and stays.</summary>
    internal VisualElement? AfterMore(ConnectionsFocus focus, object? item) => ImportView.AfterMore(focus, item);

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

    /// <summary>Of what stands under Command and what stands under Arguments, the one that <paramref name="focus"/> is about.</summary>
    internal static VisualElement PartOf(ConnectionsFocus focus, object? item, VisualElement line, VisualElement form, ConnectionCommandForm of) =>
        (focus == ConnectionsFocus.FormShown && of.HasLineOrProblem) || item is ConnectionSettingOffer { IsFromLine: true } ? line : form;

    /// <summary>What has the keyboard after a press that took away what had it.</summary>
    internal VisualElement? TargetOf(ConnectionsFocus focus, object? item) => focus switch
    {
        ConnectionsFocus.AddForm => NameBox,
        ConnectionsFocus.FormCommand when _connections is { IsAdding: true } => CommandBox,
        ConnectionsFocus.FormArguments when _connections is { IsAdding: true } => ArgumentsBox,
        ConnectionsFocus.FormOffer or ConnectionsFocus.FormSplit or ConnectionsFocus.FormValue or ConnectionsFocus.FormAddValue when _connections is { IsAdding: true } => LineView.TargetOf(focus, item) ?? FormView.TargetOf(focus, item) ?? CommandBox,
        ConnectionsFocus.FormAddress or ConnectionsFocus.FormKey when _connections is { IsAdding: true } => WebView.TargetOf(focus, item),
        ConnectionsFocus.ImportList or ConnectionsFocus.ImportRow => ImportView.TargetOf(focus, item),
        ConnectionsFocus.ImportButton => ImportButton.IsEnabled ? ImportButton : AddOrFirst,
        ConnectionsFocus.AddButton => AddOrFirst,
        ConnectionsFocus.Leftover => (item is null ? null : LeftView.TargetOf(item)) ?? AddOrFirst,
        ConnectionsFocus.FileRow => List.GetVisualTreeDescendants().OfType<ContentButton>().FirstOrDefault(button => button.BindingContext is ConnectionFileRow row && row.ProjectId == item as string) ?? AddOrFirst,
        _ => DetailView.TargetOf(focus, item) ?? AddButton,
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
        ImportView.FitColumn(rest);
        LeftView.FitColumn(rest);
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
