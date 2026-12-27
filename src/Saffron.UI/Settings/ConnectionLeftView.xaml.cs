using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionLeftView : ContentView
{
    public ConnectionLeftView() => InitializeComponent();

    /// <param name="rest">What is left at the right of the column.</param>
    internal void FitColumn(double rest)
    {
        Thickness space = Metrics.Connections.DetailPadding;
        Column.Padding = new Thickness(space.Left, space.Top, space.Right + rest, space.Bottom);
    }

    /// <summary>The button of the row that is <paramref name="item"/>; null when it has none, or isn't there.</summary>
    internal ContentButton? TargetOf(object item) =>
        ValueRows.GetVisualTreeDescendants().Concat(SignInRows.GetVisualTreeDescendants()).OfType<ContentButton>().FirstOrDefault(button => ReferenceEquals(button.BindingContext, item));

    // Each comes where the one before it was when that goes, so a press asks the row whether it counts.
    private void OnSignOutBound(object? sender, EventArgs args)
    {
        if (sender is ContentButton button)
        {
            ConnectionSignInLeftRow? row = button.BindingContext as ConnectionSignInLeftRow;
            button.AcceptsPointerPress = () => row?.Accepts(isPointer: true) == true;
            button.AcceptsKeyPress = () => row?.Accepts(isPointer: false) == true;
        }
    }
}
