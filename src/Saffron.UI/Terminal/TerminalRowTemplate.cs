using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Terminal;

/// <summary>
/// One line of a command's text (WsTerminal: Geist Mono 12 at 1.7): the command and Saffron's own words in the secondary ink, a printed line in its own
/// colours and weights, and a selected one in the title ink on <c>selection-bg</c>, as wide as its text. No line wraps.
/// </summary>
/// <param name="selection">The lines selected in the shown tab.</param>
public sealed class TerminalRowTemplate(Func<LineSelection?> selection) : IVirtualRowTemplate
{
    private static readonly object Line = new();

    private readonly List<RowView> _views = [];

    public object KeyOf(object row) => Line;

    public View Create(object key)
    {
        RowView view = new(selection);
        _views.Add(view);
        return view;
    }

    /// <summary>The selection changed: the rows that are drawn take their look again.</summary>
    public void ShowSelection()
    {
        foreach (RowView view in _views)
        {
            view.ShowSelection();
        }
    }

    private sealed class RowView : ContentView
    {
        private readonly Label _text = new() { VerticalOptions = LayoutOptions.Fill, HorizontalOptions = LayoutOptions.Start };
        private readonly Func<LineSelection?> _selection;
        private bool _isSelected;

        public RowView(Func<LineSelection?> selection)
        {
            _selection = selection;
            _text.SetDynamicResource(StyleProperty, TextStyles.DiffLine);
            Padding = new Microsoft.Maui.Thickness(Metrics.Terminal.TextPaddingHorizontal, 0);
            HeightRequest = Metrics.Terminal.LineHeight;
            IsClippedToBounds = true;
            Content = _text;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            _isSelected = IsSelected();
            Draw();
        }

        public void ShowSelection()
        {
            if (IsSelected() is var now && now != _isSelected)
            {
                _isSelected = now;
                Draw();
            }
        }

        private bool IsSelected() => BindingContext is OutputRow row && _selection() is { } lines && lines.Holds(row.Number);

        private void Draw()
        {
            (string text, string ink) = BindingContext switch
            {
                CommandTextRow command => (command.Text, "Color.TextSecondary"),
                TerminalNoteRow note => (note.Text, "Color.TextSecondary"),
                OutputRow row => (row.Line.Text, _isSelected ? "Color.TitleInk" : "Color.TextPrimary"),
                _ => (string.Empty, "Color.TextPrimary"),
            };
            _text.SetDynamicResource(Label.TextColorProperty, ink);
            if (_isSelected)
            {
                _text.SetDynamicResource(BackgroundColorProperty, "Color.SelectionBg");
            }
            else
            {
                _text.RemoveDynamicResource(BackgroundColorProperty);
                _text.ClearValue(BackgroundColorProperty);
            }

            if (BindingContext is OutputRow { Line: { Runs.Count: > 0 } line })
            {
                _text.FormattedText = Styled(line, coloured: !_isSelected);
                return;
            }

            // An empty line keeps its height, and shows that it is selected: a label with no text measures to nothing on GTK.
            _text.FormattedText = null;
            _text.Text = text.Length > 0 ? text : " ";
        }

        // Not every colour can be read on selection-bg, so a selected line keeps its weights and is drawn in the title ink.
        private static FormattedString Styled(StyledLine line, bool coloured)
        {
            FormattedString formatted = new();
            int at = 0;
            foreach (StyledRun run in line.Runs)
            {
                Add(at, run.Start - at, OutputColor.Default, bold: false);
                Add(run.Start, run.Length, run.Color, run.Bold);
                at = run.Start + run.Length;
            }

            Add(at, line.Text.Length - at, OutputColor.Default, bold: false);
            return formatted;

            void Add(int start, int length, OutputColor colour, bool bold)
            {
                if (length <= 0)
                {
                    return;
                }

                Span span = new() { Text = line.Text.Substring(start, length) };
                if (coloured && colour != OutputColor.Default)
                {
                    span.SetDynamicResource(Span.TextColorProperty, OutputColours.RoleOf(colour));
                }

                if (bold)
                {
                    span.FontFamily = Fonts.GeistMono600;
                }

                formatted.Spans.Add(span);
            }
        }
    }
}
