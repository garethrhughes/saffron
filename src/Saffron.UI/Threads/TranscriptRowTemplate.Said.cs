using System.ComponentModel;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>What the views of cards, dividers, headers and returned blocks share (feature 0048, part 3).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>A label of a row that says something: it draws what of it is selected, and Tab passes it by, as it did before its text could be.</summary>
    private static SelectableLabel Said() => new() { IsPartOfSelection = true, StyleClass = [ControlClasses.NoStop] };

    private static SelectableLabel Said(string style, string colourRole)
    {
        SelectableLabel label = Said();
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, colourRole);
        return label;
    }

    /// <summary>
    /// A row's view that draws the row's text (feature 0048, AC-14 and AC-18): its labels are filled from what the row gives to a selection, so that what is copied is what is
    /// read. A label that isn't named here has no part, and is neither selected nor copied: a button's name.
    /// </summary>
    private abstract class SaidView : ContentView, IDrawsSelection
    {
        private readonly Dictionary<int, SelectableLabel> _labels = [];

        // Those that are shown or not with what they are in.
        private readonly HashSet<int> _drawn = [];
        private List<PartLabel> _texts = [];
        private TranscriptRow? _said;
        private bool _isListening;

        protected SaidView() => SizeChanged += (_, _) => Say();

        public IEnumerable<PartLabel> Texts => _texts;

        public virtual IEnumerable<ISelectionBox> Boxes => [];

        /// <summary><paramref name="label"/> shows this part of the row's text, and isn't there when the row has no such part.</summary>
        protected SelectableLabel Part(int id, SelectableLabel label) => _labels[id] = label;

        /// <summary>As <see cref="Part"/>, but the view says when the label is there.</summary>
        protected SelectableLabel Drawn(int id, SelectableLabel label)
        {
            _drawn.Add(id);
            return Part(id, label);
        }

        /// <summary>The labels made for the fields of the row before go, those of this one's come, in the order of their parts.</summary>
        protected void DrawnFrom(int first, List<SelectableLabel> labels)
        {
            foreach (int id in _labels.Keys.Where(id => id >= first && id < ReturnedTexts.Most).ToArray())
            {
                _labels.Remove(id);
            }

            for (int index = 0; index < labels.Count; index++)
            {
                Drawn(first + index, labels[index]);
            }
        }

        /// <summary>Another row is shown, or none. Called when the view has done its own.</summary>
        protected void Say(TranscriptRow? row)
        {
            Listen(false);
            _said = row;
            Listen(true);
            Say();
        }

        // A pooled view that loses its handler stops listening to its row; one that is given one again listens again.
        protected override void OnHandlerChanged()
        {
            base.OnHandlerChanged();
            Listen(Handler is not null);
            Say();
        }

        private void Listen(bool on)
        {
            if (_said is null || on == _isListening)
            {
                return;
            }

            _isListening = on;
            if (on)
            {
                _said.PropertyChanged += OnSaidChanged;
            }
            else
            {
                _said.PropertyChanged -= OnSaidChanged;
            }
        }

        private void OnSaidChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(TranscriptRow.Selected))
            {
                this.Draw(_said?.Selected);
            }
            else
            {
                Say();
            }
        }

        private void Say()
        {
            List<PartLabel> texts = [];
            HashSet<int> shown = [];
            foreach (RowPart part in _said?.TextAt(Width)?.Parts ?? [])
            {
                if (!_labels.TryGetValue(part.Id, out SelectableLabel? label))
                {
                    continue;
                }

                // One of several inks or fonts is filled by the view, with the same letters.
                if (label.FormattedText is null)
                {
                    label.Text = part.Text;
                }

                if (!_drawn.Contains(part.Id))
                {
                    label.IsVisible = true;
                }

                shown.Add(part.Id);
                texts.Add(new PartLabel(part.Id, label, part.Text.Length));
            }

            foreach (PartLabel before in _texts.Where(before => !texts.Exists(text => ReferenceEquals(text.Label, before.Label))))
            {
                before.Label.SelectedPart = null;
            }

            foreach ((int id, SelectableLabel label) in _labels)
            {
                if (shown.Contains(id))
                {
                    continue;
                }

                // Nothing of a row that is gone stays in it.
                if (label.FormattedText is null)
                {
                    label.Text = string.Empty;
                }

                if (!_drawn.Contains(id))
                {
                    label.IsVisible = false;
                }
            }

            _texts = texts;
            this.Draw(_said?.Selected);
        }
    }
}
