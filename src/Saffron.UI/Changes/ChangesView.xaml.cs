using System.ComponentModel;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Changes;
using Saffron.UI.Design;

namespace Saffron.UI.Changes;

public sealed partial class ChangesView : ContentView
{
    private ChangesViewModel? _changes;

    public ChangesView()
    {
        InitializeComponent();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_changes is not null)
        {
            _changes.PropertyChanged -= OnChangesChanged;
            _changes.SelectionMoved -= OnSelectionMoved;
        }

        _changes = BindingContext as ChangesViewModel;
        if (_changes is not null)
        {
            _changes.PropertyChanged += OnChangesChanged;
            _changes.SelectionMoved += OnSelectionMoved;
            SizeFileList(_changes);
        }
    }

    private void OnThisRound(object? sender, EventArgs args) => _changes?.SelectScope(ChangesScope.ThisRound);

    private void OnWholeThread(object? sender, EventArgs args) => _changes?.SelectScope(ChangesScope.WholeThread);

    private void OnChangesChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ChangesViewModel.VisibleFileRows) && _changes is { } changes)
        {
            SizeFileList(changes);
        }
    }

    // The list is as tall as its rows up to the eighth (DQ-66); XAML cannot multiply.
    private void SizeFileList(ChangesViewModel changes) => FileList.HeightRequest = Metrics.DiffPanel.FileListHeight(changes.VisibleFileRows);

    private void OnSelectionMoved(int index) => FileList.BringIntoView(index);
}
