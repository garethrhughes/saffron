using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionImportView : ContentView
{
    public ConnectionImportView() => InitializeComponent();

    /// <param name="rest">What is left at the right of the column.</param>
    internal void FitColumn(double rest)
    {
        Thickness space = Metrics.Connections.DetailPadding;
        Column.Padding = new Thickness(space.Left, space.Top, space.Right + rest, space.Bottom);
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();

        // Another file is read from its beginning.
        _ = Page.ScrollToAsync(0, 0, animated: false);
    }

    /// <summary>The server that is <paramref name="item"/> comes into view.</summary>
    internal void BringRow(object? item)
    {
        if (RowOf(item) is { } row)
        {
            Page.Bring(row, Metrics.Connections.NoticeGap);
        }
    }

    /// <summary>What <paramref name="focus"/> stands for here.</summary>
    internal VisualElement TargetOf(ConnectionsFocus focus, object? item)
    {
        if (focus == ConnectionsFocus.ImportRow && item is ConnectionImportRow row && RowOf(item) is { } there)
        {
            // The first answer about a key, when that is what is missing; else its name.
            return (row.HasUndecided ? Answers(there).FirstOrDefault(button => button.BindingContext is ConnectionImportMark { CanMove: true, IsMoved: false } mark && button.Command == mark.MoveCommand)
                    ?? Answers(there).FirstOrDefault(button => button.IsVisible && button.Command == row.AsItIsCommand) : null)
                ?? (VisualElement?)there.GetVisualTreeDescendants().OfType<Entry>().FirstOrDefault() ?? CancelButton;
        }

        return Intro;
    }

    /// <summary>What gets the keyboard from the button that showed more and now goes; null when it isn't on that, and stays.</summary>
    internal VisualElement? AfterMore(ConnectionsFocus focus, object? item)
    {
        if (item is not ConnectionImportRow row || RowOf(item) is not { } there)
        {
            return null;
        }

        Button? pressed = focus == ConnectionsFocus.ImportNew ? MoreButton : there.GetVisualTreeDescendants().OfType<Button>().FirstOrDefault(button => button.Command == row.ShowRestCommand);
        return pressed is null || !KeyboardFocus.IsIn(pressed) ? null
            : row.CanChoose ? Buttons(there).First(button => button.Command == row.ChooseCommand)
            : row.IsUsable ? there.GetVisualTreeDescendants().OfType<Entry>().First()
            : there.GetVisualTreeDescendants().OfType<Border>().First(KeyboardStop.GetIsRead);
    }

    private View? RowOf(object? item) => ServerRows.Children.OfType<View>().FirstOrDefault(row => ReferenceEquals(row.BindingContext, item));

    private static IEnumerable<Button> Answers(View row) => row.GetVisualTreeDescendants().OfType<Button>();

    private static IEnumerable<ContentButton> Buttons(View row) => row.GetVisualTreeDescendants().OfType<ContentButton>();
}
