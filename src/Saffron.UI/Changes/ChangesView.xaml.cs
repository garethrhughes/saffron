using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Changes;

public sealed partial class ChangesView : ContentView
{
    private const uint SpinTurnMilliseconds = 800;
    private const string SpinAnimation = "spin";
    private const double FullTurn = 360;

    // What the panel says around its lists, and the selection that goes through it all (feature 0048, AC-19 and AC-24).
    private readonly PageArea _status;
    private readonly PageArea _notes;
    private readonly PageArea _empty;
    private readonly ThreadSelector _selector;
    private ChangesViewModel? _changes;

    public ChangesView()
    {
        InitializeComponent();

        // Three stops in the Tab order (section 10.4): the scope group, the file list, the diff.
        KeyboardStop.SetKeys(ScopeGroup, chord => Leaves(chord) || (_changes is { } changes && ChangesKeys.ForScope(changes, chord)));
        KeyboardStop.SetKeys(FileStop, chord => Leaves(chord) || (_changes is { } changes && ChangesKeys.ForFiles(changes, chord, RowsSeen)));
        KeyboardStop.SetKeys(DiffStop, chord => Leaves(chord)
            || (ChangesKeys.ForDiff(chord) is { } move && DiffList.HandleKey(move))
            || (ChangesKeys.SidewaysFor(chord) is { } direction && DiffList.ScrollSideways(direction * Metrics.DiffPanel.SidewaysStep)));
        DiffList.CutAtRightChanged += () => Fade.IsVisible = DiffList.IsCutAtRight;
        _status = Page(Status, Status);
        _notes = Page(NoteStack);
        _empty = Page(EmptyStack, Empty);
        _selector = new ThreadSelector(new TextSurface(this, [_status, new ListArea(FileList), _notes, new ListArea(DiffList), _empty]));
    }

    /// <summary>
    /// What sits where the frame draws the title: the right-hand panel's view switch (DQ-16). Its binding context is
    /// its owner's, not this panel's.
    /// </summary>
    public View? ViewSwitch
    {
        get => ViewSwitchSlot.Content;
        set => ViewSwitchSlot.Content = value;
    }

    /// <summary>
    /// The close button of the panel over the thread (DQ-91), after the scope group. Its binding context is its owner's;
    /// it hides itself while the panel is docked.
    /// </summary>
    public View? CloseButton
    {
        get => HeaderEnd.Count > 1 ? (View)HeaderEnd[1] : null;
        set
        {
            while (HeaderEnd.Count > 1)
            {
                HeaderEnd.RemoveAt(1);
            }

            if (value is not null)
            {
                HeaderEnd.Add(value);
            }
        }
    }

    /// <summary>
    /// Raised when Escape was pressed in the panel: focus belongs in the composer; the docked panel stays open, the one
    /// over the thread closes (DQ-91).
    /// </summary>
    public event Action? LeaveRequested;

    /// <summary>What the panel has to read, as it is drawn; for a test and the fidelity hooks.</summary>
    internal TextSurface TextSurface => _selector.Surface;

    /// <summary>True while keyboard focus is in one of the panel's stops.</summary>
    public bool HasKeyboardFocus => KeyboardStop.Focused is { } stop && (ReferenceEquals(stop, ScopeGroup) || ReferenceEquals(stop, FileStop) || ReferenceEquals(stop, DiffStop));

    private static PageArea Page(View view, params SelectableLabel[] labels)
    {
        SaidLabels said = new(() => view.Width);
        for (int index = 0; index < labels.Length; index++)
        {
            said.Part(index, InSelection(labels[index]));
        }

        return new PageArea(view, said);
    }

    private static SelectableLabel InSelection(SelectableLabel label)
    {
        label.StyleClass = [ControlClasses.NoStop];
        return label;
    }

    // A line for each note: 12 px text-secondary after a 12 px info icon.
    private void ShowNotes()
    {
        NoteStack.Children.Clear();
        List<SelectableLabel> texts = [];
        foreach (string _ in _changes?.Notes ?? [])
        {
            Microsoft.Maui.Controls.Shapes.Path icon = new() { Margin = Metrics.DiffPanel.NoteIconMargin, VerticalOptions = LayoutOptions.Start };
            Icon.SetSize(icon, Metrics.DiffPanel.NoteIconSize);
            Icon.SetStrokeWidth(icon, Metrics.DiffPanel.NoteIconStroke);
            Icon.SetData(icon, IconPaths.Info);
            icon.SetDynamicResource(Shape.StrokeProperty, "Color.TextSecondary");
            SelectableLabel text = InSelection(new SelectableLabel());
            text.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            text.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            texts.Add(text);
            Grid line = new() { ColumnSpacing = Metrics.DiffPanel.NoteIconGap, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)] };
            line.Add(icon, 0);
            line.Add(text, 1);
            NoteStack.Children.Add(line);
        }

        _notes.Texts.DrawnFrom(0, int.MaxValue, texts);
        _notes.Texts.Say();
    }

    private bool Leaves(KeyChord chord)
    {
        if (!ChangesKeys.IsLeave(chord))
        {
            return false;
        }

        LeaveRequested?.Invoke();
        return true;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_changes is not null)
        {
            _changes.PropertyChanged -= OnChangesChanged;
            _changes.SelectionMoved -= OnSelectionMoved;
            _changes.FilePressed -= OnFilePressed;
        }

        _changes = BindingContext as ChangesViewModel;
        _selector.Follow(_changes?.Selectable);
        Notice.Selection = _changes?.Selectable?.Selection;
        _status.Show(_changes?.StatusWords);
        _notes.Show(_changes?.NoteWords);
        _empty.Show(_changes?.EmptyWords);
        ShowNotes();
        if (_changes is not null)
        {
            _changes.PropertyChanged += OnChangesChanged;
            _changes.SelectionMoved += OnSelectionMoved;
            _changes.FilePressed += OnFilePressed;
            SizeFileList(_changes);
            Spin(_changes.ShowsSpinner);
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
        else if (args.PropertyName == nameof(ChangesViewModel.Notes))
        {
            ShowNotes();
        }
        else if (args.PropertyName == nameof(ChangesViewModel.ShowsSpinner) && _changes is { } spinning)
        {
            Spin(spinning.ShowsSpinner);
        }
    }

    // The list is as tall as its rows up to the eighth (DQ-66); XAML cannot multiply.
    private void SizeFileList(ChangesViewModel changes) => FileStop.HeightRequest = Metrics.DiffPanel.FileListHeight(changes.VisibleFileRows);

    private int RowsSeen => (int)Math.Round(FileList.Height / Metrics.DiffPanel.FileRowSlot);

    private void OnFilePressed() => KeyboardStop.Focus(FileStop);

    private void OnSelectionMoved(int index) => FileList.BringIntoView(index);

    // The spinner turns once every 800 ms while it shows, as the composer's does (DQ-54, DQ-67).
    private void Spin(bool on)
    {
        Spinner.AbortAnimation(SpinAnimation);
        Spinner.Rotation = 0;
        if (on)
        {
            new Animation(turn => Spinner.Rotation = turn, 0, FullTurn).Commit(Spinner, SpinAnimation, length: SpinTurnMilliseconds, repeat: () => true);
        }
    }
}
