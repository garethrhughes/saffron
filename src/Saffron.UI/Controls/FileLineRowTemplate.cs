using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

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

    // Only the ink of the codes differs: the spans hold every character of the line, in its order.
    private static FormattedString WithCodes(FileLine line)
    {
        FormattedString words = new();
        int from = 0;
        foreach (TextMark code in line.Codes)
        {
            Add(from, code.Start, isCode: false);
            Add(code.Start, code.Start + code.Length, isCode: true);
            from = code.Start + code.Length;
        }

        Add(from, line.Text.Length, isCode: false);
        return words;

        void Add(int start, int end, bool isCode)
        {
            if (end <= start)
            {
                return;
            }

            Span span = new() { Text = line.Text[start..end] };
            if (isCode)
            {
                span.SetDynamicResource(Span.TextColorProperty, "Color.Warn");
            }

            words.Spans.Add(span);
        }
    }

    private sealed class RowView : LineView
    {
        private readonly SelectableLabel _text = new() { IsPartOfSelection = true, LineBreakMode = LineBreakMode.CharacterWrap };

        public RowView()
        {
            Padding = Metrics.FileView.LinePadding;
            _text.SetDynamicResource(StyleProperty, TextStyles.FileViewText);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");

            // GTK's label would draw a hyphen at a break inside a word that is not in the file (re-review of stream D, 6).
            _text.StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop];
            Content = _text;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();

            // An empty line keeps its height: a label with no text measures to nothing on GTK.
            FileLineRow? row = BindingContext as FileLineRow;
            if (row?.Line is not { Text.Length: > 0 } line)
            {
                _text.FormattedText = null;
                _text.Text = " ";
            }
            else if (line.Codes.Count == 0)
            {
                _text.FormattedText = null;
                _text.Text = line.Text;
            }
            else
            {
                _text.FormattedText = WithCodes(line);
            }

            Shows(row, row is null ? [] : [new PartLabel(LineTexts.Line, _text, row.Line.Text.Length)]);
        }
    }
}
