using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionFileView : ContentView
{
    private ConnectionFileViewModel? _file;

    public ConnectionFileView() => InitializeComponent();

    /// <param name="rest">What is left at the right of the column.</param>
    internal void FitColumn(double rest)
    {
        Thickness space = Metrics.Connections.DetailPadding;
        Column.Padding = new Thickness(space.Left, space.Top, space.Right + rest, space.Bottom);
    }

    /// <summary>
    /// Moves the keyboard to Not now when it is on Accept or on what shows more: they are about to go, or to be for something else. What has it
    /// elsewhere keeps it.
    /// </summary>
    internal void LeaveAccept()
    {
        if (KeyboardFocus.IsIn(AcceptButton) || KeyboardFocus.IsIn(MoreButton))
        {
            NotNowButton.Focus();
        }
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        _file?.Redrawn -= OnRedrawn;
        _file = BindingContext as ConnectionFileViewModel;
        _file?.Redrawn += OnRedrawn;
        OnRedrawn();
    }

    // Another question is read from its beginning.
    private void OnRedrawn() => _ = Page.ScrollToAsync(0, 0, animated: false);
}

/// <summary>Picks a line's look from its kind.</summary>
public sealed class QuestionLineTemplates : DataTemplateSelector
{
    public DataTemplate? Name { get; set; }

    public DataTemplate? Heading { get; set; }

    public DataTemplate? Word { get; set; }

    public DataTemplate? Warning { get; set; }

    public DataTemplate? Note { get; set; }

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) => ((QuestionLine)item).Kind switch
    {
        QuestionLineKind.Name => Name!,
        QuestionLineKind.Heading => Heading!,
        QuestionLineKind.Word => Word!,
        QuestionLineKind.Warning => Warning!,
        _ => Note!,
    };
}
