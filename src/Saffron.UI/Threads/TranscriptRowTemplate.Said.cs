using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>What the views of cards, dividers, headers and returned blocks share (feature 0048, part 3).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>A label of a row that says something: it draws what of it is selected, and Tab passes it by, as it did before its text could be.</summary>
    private static SelectableLabel Said() => new() { StyleClass = [ControlClasses.NoStop] };

    private static SelectableLabel Said(string style, string colourRole)
    {
        SelectableLabel label = Said();
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, colourRole);
        return label;
    }

    /// <summary>
    /// A row's view that draws the row's text through <see cref="SaidLabels"/>: a label that isn't named there, a button's name, is neither selected nor copied.
    /// </summary>
    private abstract class SaidView : ContentView, IDrawsSelection
    {
        private readonly SaidLabels _said;

        protected SaidView()
        {
            _said = new SaidLabels(() => Width);
            SizeChanged += (_, _) => _said.Say();
        }

        public IEnumerable<PartLabel> Texts => _said.Texts;

        public virtual IEnumerable<ISelectionBox> Boxes => [];

        protected SelectableLabel Part(int id, SelectableLabel label) => _said.Part(id, label);

        protected SelectableLabel Drawn(int id, SelectableLabel label) => _said.Drawn(id, label);

        protected void DrawnFrom(int first, List<SelectableLabel> labels) => _said.DrawnFrom(first, ReturnedTexts.Most, labels);

        protected void DrawnReaches(IReadOnlyList<SelectableLabel> labels) => _said.DrawnFrom(CardTexts.Reaches, CardTexts.ReachesEnd, labels);

        protected void DrawnLines(IReadOnlyList<SelectableLabel> asked, IReadOnlyList<SelectableLabel> allowed)
        {
            _said.DrawnFrom(CardTexts.Lines, CardTexts.AllowedBefore, asked);
            _said.DrawnFrom(CardTexts.LinesAllowedBefore, CardTexts.AfterLines, allowed);
        }

        protected void DrawnRefusals(IReadOnlyList<SelectableLabel> labels) => _said.DrawnFrom(CardTexts.Refusals, CardTexts.RefusalsEnd, labels);

        protected void Say(TranscriptRow? row) => _said.Say(row);

        // A pooled view that loses its handler stops listening to its row; one that is given one again listens again.
        protected override void OnHandlerChanged()
        {
            base.OnHandlerChanged();
            _said.Listen(Handler is not null);
            _said.Say();
        }
    }
}
