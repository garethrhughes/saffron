using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// One line of the file view (infosec over 4c, M-3; DQ-198): the line's text in the Agents screen's Markdown view look,
/// wrapped, its cut marker on the line itself. Only the rows in and near the viewport have views, so a 2 MiB file never
/// becomes one label.
/// </summary>
public sealed class FileLineRowTemplate : IVirtualRowTemplate
{
    private static readonly object Line = new();

    public static FileLineRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => Line;

    public View Create(object key) => new RowView();

    private sealed class RowView : ContentView
    {
        private readonly SelectableLabel _text = new() { LineBreakMode = LineBreakMode.CharacterWrap };

        public RowView()
        {
            Padding = Metrics.FileView.LinePadding;
            _text.SetDynamicResource(StyleProperty, TextStyles.FileViewText);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");

            // GTK's label would draw a hyphen at a break inside a word that is not in the file (re-review of stream D, 6).
            _text.StyleClass = [ControlClasses.NoHyphens];
            Content = _text;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();

            // An empty line keeps its height: a label with no text measures to nothing on GTK.
            _text.Text = BindingContext is FileLine { Text.Length: > 0 } line ? line.Text : " ";
        }
    }
}
