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
    private View? _close;
    private View? _whole;
    private View? _commit;
    private bool _isWhole;
    private bool _filesWanted;

    // The chosen file is to be in view again once the parts stand otherwise.
    private bool _showsChosen;

    // AC-13: how the diff is drawn here, and the header that stays at its top. End was pressed: the end is where the last file ends, also when that is read later.
    private DiffLook _look = new(isWhole: false);
    private DiffLineRowTemplate.FileHeaderView _topHeader = null!;
    private bool _seeksEnd;
    private bool _goesUp;
    private double _scrollY;
    private Stand? _before;

    public ChangesView()
    {
        InitializeComponent();

        // Three stops in the Tab order (section 10.4): the scope group, the file list, the diff.
        KeyboardStop.SetKeys(ScopeGroup, chord => Leaves(chord) || (_changes is { } changes && ChangesKeys.ForScope(changes, chord)));
        KeyboardStop.SetKeys(FileStop, chord => Leaves(chord) || (_changes is { } changes && ChangesKeys.ForFiles(changes, chord, RowsSeen)));
        KeyboardStop.SetKeys(DiffStop, chord => Leaves(chord)
            || (ChangesKeys.IsFold(chord) && _changes is { } changes && changes.ActOnMarked())
            || (ChangesKeys.ForDiff(chord) is { } move && MoveDiff(move))
            || (ChangesKeys.SidewaysFor(chord) is { } direction && DiffList.ScrollSideways(direction * Metrics.DiffPanel.SidewaysStep)));
        FileStop.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(IsVisible))
            {
                OnFilesShown();
            }
        };
        FileList.SizeChanged += OnFileListSized;
        WheelOver.SetList(TopHeader, DiffList);
        DrawDiff(_look);
        DiffList.SizeChanged += (_, _) => OnDiffSized();
        DiffList.UserScrolled += OnUserScrolled;
        DiffList.Scrolled += (_, args) => OnDiffScrolled(args.ScrollY);
        DiffList.RowsPlaced += Report;
        DiffList.CutAtRightChanged += () => Fade.IsVisible = DiffList.IsCutAtRight;
        _status = Page(Status, Status);
        _notes = Page(NoteStack);
        _empty = Page(EmptyStack, Empty);
        _selector = new ThreadSelector(new TextSurface(this, [_status, new ListArea(FileList), _notes, new ListArea(DiffList), _empty]) { IsCoveredAt = IsOnTopHeader });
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
        get => _close;
        set => ShowHeaderEnd(_close = value);
    }

    /// <summary>The header's last button, which fills the window with this view and brings it back (feature 0050, AC-6).</summary>
    public View? WholeButton
    {
        get => _whole;
        set => ShowHeaderEnd(_whole = value);
    }

    /// <summary>The whole window's Commit; it hides itself in the panel, and while there is nothing to commit.</summary>
    public View? CommitButton
    {
        get => _commit;
        set => ShowHeaderEnd(_commit = value);
    }

    /// <summary>The request that waits, under the whole window's header (AC-6a).</summary>
    public View? RequestBar
    {
        get => RequestSlot.Content;
        set => RequestSlot.Content = value;
    }

    /// <summary>The thread's name, in the whole window's header.</summary>
    public string ThreadName
    {
        get => ThreadLabel.Text;
        set => ThreadLabel.Text = value;
    }

    /// <summary>
    /// Where the parts stand (feature 0050, AC-6): in the panel, one under the other; in the whole window, the files in a column at the left and the diff beside them. They are
    /// the same views in both, so the file, the places and the focus stay.
    /// </summary>
    /// <param name="whole">The view fills the window beside the rail.</param>
    /// <param name="narrow">The window is a narrow one: the files get less.</param>
    /// <param name="hasRequest">A request waits: its bar shows in the whole window.</param>
    public void Arrange(bool whole, bool narrow, bool hasRequest)
    {
        ShowRequest(whole && hasRequest, whole);
        GridLength files = whole ? new GridLength(narrow ? Metrics.ChangesWindow.FilesWidthNarrow : Metrics.ChangesWindow.FilesWidth) : GridLength.Star;
        if (!FilesColumn.Width.Equals(files))
        {
            FilesColumn.Width = files;
        }

        if (_isWhole == whole)
        {
            return;
        }

        KeepPlaces();
        _isWhole = whole;
        DiffColumn.Width = whole ? GridLength.Star : new GridLength(0);
        FilesRow.Height = whole ? GridLength.Star : GridLength.Auto;
        DiffRow.Height = whole ? new GridLength(0) : GridLength.Star;
        LeftEdge.IsVisible = DiffLine.IsVisible = !whole;
        FilesEdge.IsVisible = HeaderLine.IsVisible = whole;
        ViewSwitchSlot.IsVisible = !whole;
        WholeTitle.IsVisible = whole;
        HeaderRow.Padding = whole ? Metrics.ChangesWindow.HeaderPadding : Metrics.DiffPanel.ChangesHeaderPadding;
        HeaderRow.RowDefinitions[0].Height = whole ? new GridLength(Metrics.ChangesWindow.HeaderRowHeight) : GridLength.Auto;
        HeaderRow.ColumnSpacing = whole ? Metrics.ChangesWindow.HeaderGap : Metrics.DiffPanel.HeaderGap;
        HeaderEnd.Spacing = whole ? Metrics.ChangesWindow.HeaderGap : Metrics.DiffPanel.HeaderButtonGap;
        ScopeGroup.VerticalOptions = whole ? LayoutOptions.Start : LayoutOptions.Center;
        Status.Padding = whole ? Metrics.ChangesWindow.StatusPadding : Metrics.DiffPanel.StatusPadding;
        FileStop.Margin = whole ? Metrics.ChangesWindow.FilesMargin : Metrics.DiffPanel.FileListMargin;
        Grid.SetRow(DiffArea, whole ? 2 : 6);
        Grid.SetRowSpan(DiffArea, whole ? 5 : 1);
        Grid.SetColumn(DiffArea, whole ? 1 : 0);
        Grid.SetColumnSpan(DiffArea, whole ? 1 : 2);
        if (_changes is { } changes)
        {
            SizeFileList(changes);
        }

        DrawDiff(new DiffLook(whole));
        GoToPlace();
        ShowScope();
        FitHeader();
    }

    // Hidden with the keyboard on its button, a platform gives that to the window's next one, where Enter does something else: the files take it first, or with the whole
    // window gone too nothing does, until it is given back to where it was.
    private void ShowRequest(bool shows, bool whole)
    {
        if (RequestSlot.IsVisible && !shows && KeyboardFocus.IsIn(RequestSlot))
        {
            if (whole)
            {
                FocusFiles();
            }
            else
            {
                KeyboardFocus.LeaveInPlatform?.Invoke();
            }
        }

        RequestSlot.IsVisible = shows;
    }

    // The same place (AC-6): the chosen file is in view again if it was, and the diff stays at its line until the user scrolls it. The whole window is higher, so that line can't
    // always be at its top; back in the panel it is again.
    private void KeepPlaces()
    {
        ChangedFileRow? chosen = _changes?.Selected;
        _showsChosen = chosen is not null && IsInView(chosen);
        _changes?.HoldPlace();
    }

    private void DrawDiff(DiffLook look)
    {
        _look = look;
        DiffFileRow? shown = _topHeader?.BindingContext as DiffFileRow;
        _topHeader?.BindingContext = null;
        _topHeader = new DiffLineRowTemplate.FileHeaderView(look, stays: true) { HeightRequest = Metrics.ChangesWindow.FileHeaderHeight, VerticalOptions = LayoutOptions.Start, BindingContext = shown };
        TopHeader.Content = _topHeader;
        See();

        // The next page begins under the header that stays, with the line that may have been cut at the foot of this one.
        DiffList.PageKeeps = Metrics.ChangesWindow.FileHeaderHeight + look.LineHeight;
        DiffList.Restyle(new DiffLineRowTemplate(look), look.HeightOf, look.LineHeight);
        TakeDiffWidth();
    }

    // The header at the top stands over the list, so it never goes sideways; what is in the list does.
    private void See() => _look.Seen = (DiffList.Width, DiffList.ScrollX);

    // The view model knows the panel's letters.
    private void TakeDiffWidth() => DiffList.ContentWidth = _changes is not { } changes ? 0 : _look.IsWhole ? Metrics.DiffPanel.WholeWidthOf(changes.DiffWidth) : changes.DiffWidth;

    private bool MoveDiff(ListKey key)
    {
        if (!DiffList.HandleKey(key))
        {
            return false;
        }

        _seeksEnd = key == ListKey.End;
        return true;
    }

    private void OnUserScrolled()
    {
        _seeksEnd = false;
        _changes?.UserMoved();
    }

    // After End the view goes on to the end as the last files are read, and no longer once the user does something else.
    private void OnFolding() => _seeksEnd = false;

    private void OnDiffScrolled(double y)
    {
        _goesUp = y < _scrollY || (y == _scrollY && _goesUp);
        _scrollY = y;
        See();
        Report();
    }

    private void OnDiffSized()
    {
        See();
        if (_changes is { HoldsPlace: true })
        {
            GoToPlace();
        }

        Report();
    }

    private void GoToPlace()
    {
        _seeksEnd = false;
        if (_changes?.PlacedAt() is { } place)
        {
            DiffList.Aim(place.Index, place.Over);
        }
    }

    // What is in the view or near it, where it is or is going: the view model reads that, and marks the file at the top.
    private void Report()
    {
        if (_changes is { Lines.Count: > 0 } changes && DiffList.Height > 0 && _before is null)
        {
            double at = DiffList.GoingTo;
            double ahead = DiffList.Height * Metrics.ChangesWindow.ReadsAhead;
            int top = DiffList.IndexAtOffset(at);
            changes.ShowsRows(DiffList.IndexAtOffset(at - ahead), DiffList.IndexAtOffset(at + DiffList.Height + ahead), top, at - DiffList.OffsetOfRow(top));
        }

        ShowTopHeader();
    }

    /// <summary>The header at the top is that of the file whose lines are under it, by where the diff is drawn now; the next file's pushes it out. At a header itself, that is it.</summary>
    private void ShowTopHeader()
    {
        if (_changes is not { Sections.Count: > 0 } changes || DiffList.Height <= 0 || DiffList.IndexAt(0) is not (>= 0 and int top) || top >= changes.Lines.Count
            || changes.FileAt(top) is not { } file || DiffList.ShownTopOf(file.First) >= 0)
        {
            TopHeader.IsVisible = false;
            return;
        }

        double room = file.First + file.Count < changes.Lines.Count ? DiffList.ShownTopOf(file.First + file.Count) : double.PositiveInfinity;
        if (room < 1)
        {
            TopHeader.IsVisible = false;
            return;
        }

        if (!ReferenceEquals(_topHeader.BindingContext, file))
        {
            _topHeader.BindingContext = file;
        }

        TopHeader.HeightRequest = Math.Min(Metrics.ChangesWindow.FileHeaderHeight, Math.Floor(room));
        TopHeader.IsVisible = true;
    }

    private bool IsOnTopHeader(Point point) => TopHeader.IsVisible && _selector.Surface.BoundsOf(TopHeader).Contains(point);

    /// <summary>Where the diff stood before what is under a file changed: the row at the top, as one of its file's, and how far the file and the next one were from the top.</summary>
    private sealed record Stand(DiffFileRow File, int Row, double Over, double ToHeader, double ToNext);

    private void OnBodyChanging(DiffFileRow changed)
    {
        double at = DiffList.GoingTo;
        int top = Math.Max(0, DiffList.IndexAtOffset(at));
        DiffFileRow file = _changes!.FileAt(top);
        _before = new Stand(file, top - file.First, at - DiffList.OffsetOfRow(top), at - DiffList.OffsetOfRow(changed.First), at - DiffList.OffsetOfRow(changed.First) - HeightOf(changed));
    }

    private double HeightOf(DiffFileRow file)
    {
        int last = file.First + file.Count - 1;
        return DiffList.OffsetOfRow(last) + _look.HeightOf(_changes!.Lines[last]) - DiffList.OffsetOfRow(file.First);
    }

    // What the user sees stays where it is (AC-13): a file above it was read, folded or opened, or the one they are in.
    private void OnBodyChanged(DiffFileRow changed)
    {
        Stand before = _before!;
        _before = null;
        if (_changes is { HoldsPlace: true })
        {
            GoToPlace();
        }
        else if (_seeksEnd)
        {
            DiffList.SeekEnd();
        }
        else if (!ReferenceEquals(before.File, changed) || before.Row == 0)
        {
            // The list keeps a row that is still there where it is.
        }
        else if (changed.IsFolded)
        {
            DiffList.Aim(changed.First, 0);
        }
        else if (_goesUp)
        {
            // Come to from below: what is under it stays, and its last lines are read first.
            DiffList.Aim(changed.First, HeightOf(changed) + before.ToNext);
        }
        else
        {
            DiffList.Aim(changed.First, before.ToHeader);
        }

        Report();
    }

    private int IndexOf(ChangedFileRow row) => _changes?.Files.LastIndexOf(file => ReferenceEquals(file, row)) ?? -1;

    private bool IsInView(ChangedFileRow row) =>
        IndexOf(row) is >= 0 and int index && FileList.ShownTopOf(index) is double top && top > -Metrics.DiffPanel.FileRowHeight && top < FileList.Height;

    private void OnFileListSized(object? sender, EventArgs args)
    {
        // GTK gives the new width first and the panel's few rows after it: until then the file is in view by the old height.
        if (_showsChosen && FileList.Height > 0 && (_isWhole || FileList.Height <= FileStop.HeightRequest + 1))
        {
            _showsChosen = false;

            // After this layout: GTK's scroll view still has its old height here, and would go no further than that allows.
            Dispatcher.DispatchDelayed(TimeSpan.Zero, () =>
            {
                if (_changes?.Selected is { } chosen)
                {
                    FileList.BringIntoView(IndexOf(chosen));
                }
            });
        }
    }

    // Medium for the scope that is chosen (Main); for both in the whole window (ChangesWindow).
    private void ShowScope()
    {
        ThisRoundLabel.SetDynamicResource(StyleProperty, _isWhole || _changes?.IsThisRound == true ? TextStyles.CaptionMedium : TextStyles.Caption);
        WholeThreadLabel.SetDynamicResource(StyleProperty, _isWhole || _changes?.IsWholeThread == true ? TextStyles.CaptionMedium : TextStyles.Caption);
    }

    /// <summary>The keyboard goes to the files, where the panel's keys begin; to the scope while there are none, and on to the files if it is still there as they come.</summary>
    public void FocusFiles()
    {
        _filesWanted = !FileStop.IsVisible;
        KeyboardStop.Focus(FileStop.IsVisible ? FileStop : ScopeGroup);
    }

    private void OnFilesShown()
    {
        if (_filesWanted && FileStop.IsVisible)
        {
            _filesWanted = false;
            if (ReferenceEquals(KeyboardStop.Focused, ScopeGroup))
            {
                Dispatcher.Dispatch(() => KeyboardStop.Focus(FileStop));
            }
        }
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        FitHeader();
    }

    // In the order drawn: Commit, the close button, Whole window. A button that hides leaves no gap.
    private void ShowHeaderEnd(View? _)
    {
        HeaderEnd.Clear();
        foreach (View button in new[] { _commit, _close, _whole }.OfType<View>())
        {
            HeaderEnd.Add(button);
        }
    }

    // A panel at its narrowest has no room for the switch, the scope and the buttons in one row: the scope goes under them (AC-5). It is never cut.
    private void FitHeader()
    {
        if (Width <= 0 || Handler is null)
        {
            return;
        }

        double needed = WidthOf(ViewSwitchSlot) + WidthOf(ScopeGroup) + WidthOf(HeaderEnd) + (2 * HeaderRow.ColumnSpacing) + HeaderRow.Padding.HorizontalThickness + Metrics.DiffPanel.BorderWidth;
        bool under = !_isWhole && needed > Width;
        if (Grid.GetRow(ScopeGroup) == (under ? 1 : 0))
        {
            return;
        }

        Grid.SetRow(ScopeGroup, under ? 1 : 0);
        Grid.SetColumn(ScopeGroup, under ? 0 : 1);
        ScopeGroup.HorizontalOptions = under ? LayoutOptions.Start : LayoutOptions.Fill;
        ScopeGroup.Margin = under ? Metrics.DiffPanel.ScopeUnderMargin : default;
    }

    private static double WidthOf(View view) => ((IView)view).Measure(double.PositiveInfinity, double.PositiveInfinity).Width;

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
            _changes.DiffPressed -= OnDiffPressed;
            _changes.PlaceWanted -= GoToPlace;
            _changes.Folding -= OnFolding;
            _changes.BodyChanging -= OnBodyChanging;
            _changes.BodyChanged -= OnBodyChanged;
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
            _changes.DiffPressed += OnDiffPressed;
            _changes.PlaceWanted += GoToPlace;
            _changes.Folding += OnFolding;
            _changes.BodyChanging += OnBodyChanging;
            _changes.BodyChanged += OnBodyChanged;

            // Back at this thread: where the diff was.
            _changes.HoldPlace();
            TakeDiffWidth();
            GoToPlace();
            ShowTopHeader();
            SizeFileList(_changes);
            ShowScope();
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
        else if (args.PropertyName == nameof(ChangesViewModel.DiffWidth))
        {
            TakeDiffWidth();
        }
        else if (args.PropertyName == nameof(ChangesViewModel.IsThisRound))
        {
            ShowScope();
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

    // The list is as tall as its rows up to the eighth (DQ-66), or as the whole window has room; XAML cannot multiply.
    private void SizeFileList(ChangesViewModel changes) => FileStop.HeightRequest = _isWhole ? -1 : Metrics.DiffPanel.FileListHeight(changes.VisibleFileRows);

    private int RowsSeen => (int)Math.Round(FileList.Height / Metrics.DiffPanel.FileRowSlot);

    private void OnFilePressed() => KeyboardStop.Focus(FileStop);

    private void OnDiffPressed() => KeyboardStop.Focus(DiffStop);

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
