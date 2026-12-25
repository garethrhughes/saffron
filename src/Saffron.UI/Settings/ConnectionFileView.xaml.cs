using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

public sealed partial class ConnectionFileView : ContentView
{
    private ConnectionFileViewModel? _file;
    private bool _isToShowNow;

    public ConnectionFileView() => InitializeComponent();

    /// <param name="rest">What is left at the right of the column.</param>
    internal void FitColumn(double rest)
    {
        Thickness space = Metrics.Connections.DetailPadding;
        Column.Padding = new Thickness(space.Left, space.Top, space.Right + rest, space.Bottom);
    }

    /// <summary>
    /// Not now, when the keyboard is on Accept or on what shows more: they are about to go, or to be for something else. Null when it is elsewhere, and stays.
    /// </summary>
    internal VisualElement? AfterAccept() => KeyboardFocus.IsIn(AcceptButton) || KeyboardFocus.IsIn(MoreButton) ? NotNowButton : null;

    /// <summary>The keyboard is in the question, which goes when its content is another.</summary>
    internal bool IsInQuestion => KeyboardFocus.IsIn(Question);

    /// <summary>The keyboard is on what a file with no question doesn't have.</summary>
    internal bool IsInWhatWaits => IsInQuestion || KeyboardFocus.IsIn(ShowNowButton);

    /// <summary>The question is about to go: if the keyboard is in it, it goes to what takes its place, once that is there.</summary>
    internal void KeepKeyboard() => _isToShowNow = IsInQuestion;

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        _file?.Redrawn -= OnRedrawn;
        _file = BindingContext as ConnectionFileViewModel;
        _file?.Redrawn += OnRedrawn;
        OnRedrawn();
    }

    // Another question is read from its beginning.
    private void OnRedrawn()
    {
        _ = Page.ScrollToAsync(0, 0, animated: false);
        if (_isToShowNow)
        {
            _isToShowNow = false;
            ShowNowButton.Focus();
        }
    }
}

/// <summary>Picks a line's look from its kind.</summary>
public sealed class QuestionLineTemplates : DataTemplateSelector
{
    public DataTemplate? Name { get; set; }

    public DataTemplate? Heading { get; set; }

    public DataTemplate? Word { get; set; }

    /// <summary>For Import a config alone.</summary>
    public DataTemplate? Marked { get; set; }

    public DataTemplate? Warning { get; set; }

    public DataTemplate? Note { get; set; }

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) => ((QuestionLine)item).Kind switch
    {
        QuestionLineKind.Name => Name!,
        QuestionLineKind.Heading => Heading!,
        QuestionLineKind.Word => Word!,
        QuestionLineKind.Marked => Marked!,
        QuestionLineKind.Warning => Warning!,
        _ => Note!,
    };
}
