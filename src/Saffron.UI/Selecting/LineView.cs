using System.ComponentModel;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>One line of a file, a diff or a text to read, whose view fills its labels itself (feature 0048, AC-23 and AC-24): it draws which of its letters are selected.</summary>
public abstract class LineView : ContentView, IDrawsSelection
{
    private IReadOnlyList<PartLabel> _texts = [];
    private TextRow? _row;
    private bool _isListening;

    IEnumerable<PartLabel> IDrawsSelection.Texts => _texts;

    /// <summary>A label that is part of the selection of its place, and that Tab passes by.</summary>
    /// <param name="alsoClass">Another class of its own.</param>
    protected static SelectableLabel Said(string? alsoClass = null) =>
        new() { IsPartOfSelection = true, StyleClass = alsoClass is null ? [ControlClasses.NoStop] : [ControlClasses.NoStop, alsoClass] };

    /// <summary>The row that is shown now, and what of it each label draws.</summary>
    private protected void Shows(TextRow? row, params IReadOnlyList<PartLabel> texts)
    {
        foreach (PartLabel before in _texts)
        {
            before.Label.SelectedPart = null;
        }

        Listen(false);
        (_row, _texts) = (row, texts);
        Listen(true);
        this.Draw(_row?.Selected);
    }

    // A pooled view that loses its handler stops listening to its row; one that is given one again listens again.
    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        Listen(Handler is not null);
        this.Draw(_row?.Selected);
    }

    private void Listen(bool on)
    {
        if (_row is null || on == _isListening)
        {
            return;
        }

        _isListening = on;
        if (on)
        {
            _row.PropertyChanged += OnRowChanged;
        }
        else
        {
            _row.PropertyChanged -= OnRowChanged;
        }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TextRow.Selected))
        {
            this.Draw(_row?.Selected);
        }
    }
}
