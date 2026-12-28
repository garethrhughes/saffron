using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>
/// What a dialog says above its list or under it, as one row (feature 0048, AC-21 to AC-23). Each kind of thing a dialog draws puts its own words in, with the label that shows
/// them: what isn't put in, a field, its value and its placeholder first of all, can't be selected or copied. Nothing looks for texts in the views.
/// </summary>
internal sealed class DialogWords
{
    /// <summary>What stands by itself; what is under what it belongs to.</summary>
    public const string Alone = "\n\n";

    /// <inheritdoc cref="Alone"/>
    public const string Under = "\n";

    private readonly List<RowPart> _parts = [];

    public DialogWords() => Labels = new SaidLabels(static () => 0);

    public WordsRow Row { get; } = new();

    public SaidLabels Labels { get; }

    /// <summary>How many parts it has, which is the next one's number.</summary>
    public int Count => _parts.Count;

    /// <param name="part">Its number is given here.</param>
    /// <param name="cut">What the label has room for of it, by its width; null: it wraps.</param>
    public SelectableLabel Say(SelectableLabel label, RowPart part, Func<string, double, string>? cut = null)
    {
        int id = _parts.Count;
        string whole = part.Text;
        _parts.Add(part with { Id = id });
        label.StyleClass = [.. label.StyleClass ?? [], ControlClasses.NoStop];
        if (label.FormattedText is null)
        {
            label.Text = whole;
        }

        _ = Labels.Drawn(id, label);
        if (cut is not null)
        {
            label.SizeChanged += (_, _) =>
            {
                string shown = label.Width > 0 ? cut(whole, label.Width) : whole;
                if (_parts[id].Text != shown)
                {
                    _parts[id] = _parts[id] with { Text = shown };
                    Tell();
                }
            };
        }

        return label;
    }

    /// <summary>All of them are in, or one is drawn otherwise.</summary>
    public void Tell()
    {
        Row.Say([.. _parts]);
        Labels.Say(Row);
    }

    public override string ToString() => nameof(DialogWords);
}
