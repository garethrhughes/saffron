using System.ComponentModel;
using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>
/// The labels that draw a row's text (feature 0048, AC-14 and AC-18): filled from what the row gives to a selection, so that what is copied is what is read. A label that
/// isn't named here has no part, and is neither selected nor copied: a button's name, a field.
/// </summary>
/// <param name="width">How wide the place is that the row is drawn in.</param>
internal sealed class SaidLabels(Func<double> width) : IDrawsSelection
{
    private readonly Dictionary<int, SelectableLabel> _labels = [];

    // Those that are shown or not with what they are in.
    private readonly HashSet<int> _drawn = [];
    private List<PartLabel> _texts = [];
    private TextRow? _said;
    private bool _isListening;

    public IEnumerable<PartLabel> Texts => _texts;

    public IReadOnlyList<ISelectionBox> Scrolled { get; set; } = [];

    IEnumerable<ISelectionBox> IDrawsSelection.Boxes => Scrolled;

    /// <summary><paramref name="label"/> shows this part of the row's text, and isn't there when the row has no such part.</summary>
    public SelectableLabel Part(int id, SelectableLabel label) => _labels[id] = label;

    /// <summary>As <see cref="Part"/>, but the view says when the label is there.</summary>
    public SelectableLabel Drawn(int id, SelectableLabel label)
    {
        _drawn.Add(id);
        return Part(id, label);
    }

    /// <summary>The labels made for what was there before go, those of this come, in the order of their parts.</summary>
    /// <param name="end">The first part that isn't of these.</param>
    public void DrawnFrom(int first, int end, IReadOnlyList<SelectableLabel> labels)
    {
        foreach (int id in _labels.Keys.Where(id => id >= first && id < end).ToArray())
        {
            _labels.Remove(id);
        }

        for (int index = 0; index < labels.Count; index++)
        {
            Drawn(first + index, labels[index]);
        }
    }

    /// <summary>Another row is shown, or none. Called when the view has done its own.</summary>
    public void Say(TextRow? row)
    {
        Listen(false);
        _said = row;
        Listen(true);
        Say();
    }

    /// <summary>A pooled view that loses its handler stops listening to its row; one that is given one again listens again.</summary>
    public void Listen(bool on)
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

    /// <summary>Fills the labels again, as when the place has another width.</summary>
    public void Say()
    {
        List<PartLabel> texts = [];
        HashSet<int> shown = [];
        foreach (RowPart part in _said?.TextAt(width())?.Parts ?? [])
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
        FindLines();
        this.Draw(_said?.Selected);
    }

    // What plain text has beside each other, and not under it, stands in one line.
    private void FindLines()
    {
        RowText? said = _said?.TextAt(width());
        List<SelectableLabel> line = [];
        foreach (PartLabel text in _texts)
        {
            if (said?.Find(text.Part)?.Before is not { Length: > 0 } before || before.Contains('\n', StringComparison.Ordinal))
            {
                line = [];
            }

            line.Add(text.Label);
            text.Label.InItsLine = line;
        }
    }

    private void OnSaidChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TextRow.Selected))
        {
            this.Draw(_said?.Selected);
        }
        else
        {
            Say();
        }
    }
}
