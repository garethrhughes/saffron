using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Terminal;

/// <summary>
/// One line of a command's text (WsTerminal: Geist Mono 12 at 1.7): the command and Saffron's own words in the secondary ink, a printed line in its own
/// colours and weights, and a selected one in the title ink on <c>selection-bg</c>, as wide as its text. No line wraps; one that goes on past the view has
/// a mark at the view's edge (PLACEHOLDER), as its end can be far behind blanks.
/// </summary>
/// <param name="selection">The lines selected in the shown tab.</param>
public sealed class TerminalRowTemplate(Func<LineSelection?> selection) : IVirtualRowTemplate
{
    /// <summary>The design id of the mark on a line that goes on past the view.</summary>
    public const string MoreId = "span:more of the line";

    private const string MoreText = "›";

    /// <summary>How many of a line's runs are drawn in their colours: a program can print one per character, and each is a part of the label to lay out.</summary>
    public const int MostRuns = 200;

    private static readonly object Line = new();
    private static readonly object Note = new();

    private double _right = double.PositiveInfinity;

    private readonly List<RowView> _views = [];

    public object KeyOf(object row) => row is TerminalNoteRow ? Note : Line;

    public View Create(object key)
    {
        if (ReferenceEquals(key, Note))
        {
            return new NoteView();
        }

        RowView view = new(selection, () => _right);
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

    /// <summary>How far to the right the rows can be seen, in their own space: a line that goes on past it says so there.</summary>
    public void ShowEdge(double right)
    {
        if (_right != right)
        {
            _right = right;
            foreach (RowView view in _views)
            {
                view.ShowMore();
            }
        }
    }

    /// <summary>
    /// Saffron's own words (PLACEHOLDER: the frame draws the end as a printed line): in the text font under a rule as wide as the view, neither of which a
    /// program's output can have, and named as Saffron's to a screen reader.
    /// </summary>
    private sealed class NoteView : ContentView
    {
        private readonly Label _words = new() { VerticalOptions = LayoutOptions.Center, Margin = new Microsoft.Maui.Thickness(Metrics.Terminal.TextPaddingHorizontal, 0) };

        public NoteView()
        {
            BoxView rule = new() { HeightRequest = Metrics.Terminal.Border, VerticalOptions = LayoutOptions.Start, InputTransparent = true };
            rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
            _words.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _words.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            HeightRequest = Metrics.Terminal.LineHeight;
            AutomationProperties.SetIsInAccessibleTree(this, true);
            AutomationProperties.SetIsInAccessibleTree(_words, false);
            Content = new Grid { Children = { rule, _words } };
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (BindingContext is TerminalNoteRow note)
            {
                _words.Text = note.Text;
                SemanticProperties.SetDescription(this, TerminalSentences.OwnWords(note.Text));
            }
        }
    }

    private sealed class RowView : ContentView
    {
        private readonly Label _text = new() { VerticalOptions = LayoutOptions.Fill, HorizontalOptions = LayoutOptions.Start };
        private readonly Func<LineSelection?> _selection;
        private readonly Func<double> _right;
        private readonly Label _mark = new()
        {
            WidthRequest = Metrics.Terminal.MoreWidth,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Fill,
        };
        private readonly Border _more;
        private double _end;
        private bool _isSelected;

        /// <summary>Its parts are all there from the start, seen or not: a pooled row is measured once.</summary>
        public RowView(Func<LineSelection?> selection, Func<double> right)
        {
            _selection = selection;
            _right = right;
            _more = More(_mark);
            _text.SetDynamicResource(StyleProperty, TextStyles.DiffLine);
            HeightRequest = Metrics.Terminal.LineHeight;
            IsClippedToBounds = true;
            _text.Margin = new Microsoft.Maui.Thickness(Metrics.Terminal.TextPaddingHorizontal, 0);
            Content = new Grid { Children = { _text, _more } };
            AutomationProperties.SetIsInAccessibleTree(this, true);
            AutomationProperties.SetIsInAccessibleTree(_text, false);
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            _isSelected = IsSelected();
            Draw();
            ShowMore();
        }

        public void ShowMore()
        {
            double right = _right();
            bool goesOn = _end > right;
            _more.Opacity = goesOn ? 1 : 0;
            _more.TranslationX = goesOn ? right - Metrics.Terminal.MoreWidth - Metrics.Terminal.MoreMargin : 0;

            // With no text when it isn't drawn: a label that is only transparent is still read out on GTK.
            _mark.Text = goesOn ? MoreText : string.Empty;
        }

        // On a fill, which no output has: a program can't draw it. The fill goes on to the edge, under the scroll bar: none of the line comes out behind the mark.
        private static Border More(Label mark)
        {
            mark.SetDynamicResource(StyleProperty, TextStyles.Caption);
            mark.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            Border more = new()
            {
                StrokeThickness = 0,
                WidthRequest = Metrics.Terminal.MoreWidth + Metrics.Terminal.MoreMargin,
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Fill,
                InputTransparent = true,
                Opacity = 0,
                Content = mark,
            };
            more.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
            AutomationProperties.SetIsInAccessibleTree(more, false);
            AutomationProperties.SetIsInAccessibleTree(mark, false);
            DesignId.SetId(more, MoreId);
            return more;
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
            (StyledLine whole, string ink, string name) = BindingContext switch
            {
                CommandTextRow command => (new StyledLine(command.Text, []), "Color.TextSecondary", TerminalSentences.CommandLine(command.Text)),
                OutputRow row => (row.Line, _isSelected ? "Color.TitleInk" : "Color.TextPrimary", TerminalSentences.OutputLine(row.Line.Text)),
                _ => (new StyledLine(string.Empty, []), "Color.TextPrimary", string.Empty),
            };
            StyledLine line = DrawnText.Of(whole);
            _end = Metrics.Terminal.TextPaddingHorizontal + (DrawnText.Columns(whole.Text) * CommandOutput.ColumnWidth);
            SemanticProperties.SetDescription(this, name);
            _text.SetDynamicResource(Label.TextColorProperty, ink);
            // Always a role: a value taken from a resource stays when the resource is taken away.
            _text.SetDynamicResource(BackgroundColorProperty, _isSelected ? "Color.SelectionBg" : "Color.TermBgClear");
            if (line.Runs.Count > 0)
            {
                _text.FormattedText = Styled(line, coloured: !_isSelected);
                return;
            }

            // An empty line keeps its height, and shows that it is selected: a label with no text measures to nothing on GTK.
            _text.FormattedText = null;
            _text.Text = line.Text.Length > 0 ? line.Text : " ";
        }

        // Not every colour can be read on selection-bg, so a selected line keeps its weights and is drawn in the title ink.
        private static FormattedString Styled(StyledLine line, bool coloured)
        {
            FormattedString formatted = new();
            int at = 0;
            foreach (StyledRun run in line.Runs.Take(MostRuns))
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
