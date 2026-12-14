using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// One line of the file view (infosec over 4c, M-3): the line's text, wrapped, and for a line cut at
/// <c>FileViewSentences.MaxLineCharacters</c> the marker under it in the secondary ink. Only the rows in and near the
/// viewport have views, so a 2 MiB file never becomes one label.
/// </summary>
public sealed class FileLineRowTemplate(bool isMarkdown) : IVirtualRowTemplate
{
    private static readonly object Whole = new();
    private static readonly object Cut = new();

    public object KeyOf(object row) => ((FileLine)row).CutCharacters > 0 ? Cut : Whole;

    public View Create(object key) => new RowView(isMarkdown ? TextStyles.FileViewMarkdown : TextStyles.FileViewText, ReferenceEquals(key, Cut));

    private sealed class RowView : ContentView
    {
        private readonly SelectableLabel _text = new() { LineBreakMode = LineBreakMode.CharacterWrap };
        private readonly Label? _marker;

        public RowView(string style, bool isCut)
        {
            Padding = Metrics.FileView.LinePadding;
            _text.SetDynamicResource(StyleProperty, style);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            if (!isCut)
            {
                Content = _text;
                return;
            }

            _marker = new Label();
            _marker.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _marker.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Content = new VerticalStackLayout { Spacing = 0, Children = { _text, _marker } };
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            FileLine? line = BindingContext as FileLine;

            // An empty line keeps its height: a label with no text measures to nothing on GTK.
            _text.Text = line is null || line.Text.Length == 0 ? " " : line.Text;
            _marker?.Text = line?.Marker ?? string.Empty;
        }
    }
}
