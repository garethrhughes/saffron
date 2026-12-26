using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Terminal;

/// <summary>
/// The terminal drawer's view (feature 0044). Three keyboard stops beside its buttons: the splitter, the tabs, the shown command's text. How high it is, is
/// the thread view's to say, which knows the window.
/// </summary>
public sealed partial class TerminalDrawer : ContentView
{
    // The rows of its grid that "Send selection to thread" can be in.
    private const int SelectionOwnRow = 5;
    private const int FootRow = 7;

    private readonly TerminalRowTemplate _rows;
    private TerminalViewModel? _terminal;
    private TerminalTab? _shown;
    private double _heldAt;
    private double _heldHeight;
    private bool _waitingByKey;

    public TerminalDrawer()
    {
        InitializeComponent();
        _rows = new TerminalRowTemplate(() => _terminal?.Selection);
        Lines.RowTemplate = _rows;
        Lines.FollowingChanged += OnFollowing;
        Lines.Scrolled += (_, _) => ShowEdge();
        Lines.SizeChanged += (_, _) => ShowEdge();
        BindableLayout.SetItemTemplate(TabRow, new DataTemplate(() => new TerminalTabView(() => _terminal?.TabsGuard.AcceptsPointerPress() != false, () => _terminal?.TabsGuard.Restart())));
        TabScroll.Scrolled += (_, _) => ShowFades();
        TabRow.SizeChanged += (_, _) => Dispatcher.Dispatch(KeepShownTabInView);
        SizeChanged += (_, _) => PlaceSelection();
        JumpButton.Clicked += (_, _) => JumpToEnd();
        WaitingButton.KeyboardPressBegan += (_, _) => _waitingByKey = true;
        WaitingButton.Clicked += (_, _) => ShowWaiting();
        WaitingButton.AcceptsPointerPress = () => _terminal?.WaitingGuard.AcceptsPointerPress() != false;
        SendButton.AcceptsPointerPress = () => _terminal?.SendGuard.AcceptsPointerPress() != false;
        KeyboardStop.SetKeys(TabStop, TabKeys);
        KeyboardStop.SetKeys(TextStop, TextKeys);
        KeyboardStop.SetKeys(Splitter, SplitterKeys);
        PointerDrag.SetDrag(TextStop, new PointerDrag { Began = PressLine, Moved = DragLines, Ended = LetLinesGo });
        PointerDrag.SetDrag(Splitter, new PointerDrag
        {
            ResizesRows = true,
            Began = HoldSplitter,
            Moved = spot => _terminal?.Size.Move(TerminalSize.Reach(_heldHeight + _heldAt - spot.WindowY, WindowHeight)),
            Ended = LetSplitterGo,
            DoublePressed = () => _terminal?.Size.Reset(),
        });
    }

    /// <summary>Escape: the keyboard goes back to the composer.</summary>
    public event Action? LeaveRequested;

    /// <summary>The window's height, which the thread view knows: the splitter goes no further than a part of it.</summary>
    public double WindowHeight { get; set; }

    public bool HasKeyboardFocus =>
        (KeyboardStop.Focused is { } stop && (ReferenceEquals(stop, TabStop) || ReferenceEquals(stop, TextStop) || ReferenceEquals(stop, Splitter))) || KeyboardFocus.IsIn(this);

    public bool FocusText() => TextStop.IsVisible && KeyboardStop.Focus(TextStop);

    /// <summary>The keyboard waits here, where Return and Space do nothing, until what it goes to is shown.</summary>
    public bool FocusAside() => FocusText() || (Splitter.IsVisible && KeyboardStop.Focus(Splitter));

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_terminal is not null)
        {
            _terminal.PropertyChanged -= OnTerminalChanged;
            _terminal.SelectionChanged -= _rows.ShowSelection;
            _terminal.Tabs.CollectionChanged -= OnTabs;
        }

        _terminal = BindingContext as TerminalViewModel;
        if (_terminal is not null)
        {
            _terminal.PropertyChanged += OnTerminalChanged;
            _terminal.SelectionChanged += _rows.ShowSelection;
            _terminal.Tabs.CollectionChanged += OnTabs;
        }

        BindableLayout.SetItemsSource(TabRow, _terminal?.Tabs);
        ShowTopEdge();
        ShowTab();
        PlaceSelection();
    }

    // Where "Send selection to thread" would leave the text under two lines, it takes the branch's place at the foot: what is about to be sent is still in view.
    private void PlaceSelection()
    {
        bool low = Height > 0 && Height < Metrics.Terminal.RoomySelectionHeight;
        Grid.SetRow(SelectionRow, low ? FootRow : SelectionOwnRow);
        SelectionRow.Padding = low ? Metrics.Terminal.FootSelectionPadding : Metrics.Terminal.SelectionPadding;
        FootLabel.IsVisible = !low || _terminal?.HasSelection != true;
    }

    // The button goes as it is pressed, and what had the keyboard with it: the text it moved has it next.
    private void JumpToEnd()
    {
        if (KeyboardFocus.IsIn(JumpButton))
        {
            FocusText();
        }

        _shown?.Output.Rows.RevealEnd();
    }

    private void ShowWaiting()
    {
        bool byKey = _waitingByKey;
        _waitingByKey = false;

        // The button goes with the maximised drawer, and the platform would put its focus on whatever comes next, where Return may do anything.
        bool had = ReferenceEquals(ContentButton.KeyboardFocused, WaitingButton);
        _terminal?.ShowWaiting(byKey);
        if (had && !byKey)
        {
            FocusAside();
        }
    }

    // Maximised, the drawer begins at the header's own line and can't be resized.
    private void ShowTopEdge() => Splitter.IsVisible = TopLine.IsVisible = _terminal?.IsMaximised != true;

    private void OnTabs(object? sender, NotifyCollectionChangedEventArgs args) => Dispatcher.Dispatch(KeepShownTabInView);

    private void OnTerminalChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TerminalViewModel.Selected))
        {
            ShowTab();
        }
        else if (args.PropertyName == nameof(TerminalViewModel.IsMaximised))
        {
            ShowTopEdge();
        }
        else if (args.PropertyName == nameof(TerminalViewModel.HasSelection))
        {
            PlaceSelection();
        }
    }

    private void ShowTab()
    {
        TerminalTab? tab = _terminal?.Selected;
        if (ReferenceEquals(tab, _shown))
        {
            return;
        }

        _shown?.PropertyChanged -= OnShownChanged;
        _shown?.Output.WidthChanged -= ShowWidth;
        _shown = tab;
        if (tab is not null)
        {
            tab.PropertyChanged += OnShownChanged;
            tab.Output.WidthChanged += ShowWidth;
        }

        ShowWidth();
        Lines.Source = tab?.Output.Rows;
        OnFollowing();
        ShowNames();
        Dispatcher.Dispatch(KeepShownTabInView);
    }

    private void OnShownChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TerminalTab.Run))
        {
            ShowNames();
        }
    }

    private void ShowNames()
    {
        if (_shown is { } tab)
        {
            // In capitals here: GTK's label doesn't transform a text that comes later. A screen reader is given the words.
            RunByLabel.Text = tab.RunBy.ToUpperInvariant();
            SemanticProperties.SetDescription(RunByLabel, tab.RunBy);
            SemanticProperties.SetDescription(TabStop, $"{TerminalSentences.Tabs}, {tab.AccessibleName}");
            SemanticProperties.SetDescription(TextStop, TerminalSentences.OutputOf(tab.Run));
            SemanticProperties.SetDescription(Lines, TerminalSentences.OutputOf(tab.Run));
        }
    }

    private void ShowWidth() => Lines.ContentWidth = _shown?.Output.ContentWidth ?? 0;

    private void ShowEdge()
    {
        if (Lines.Width > 0)
        {
            _rows.ShowEdge(Lines.ScrollX + Lines.Width);
        }
    }

    private void OnFollowing() => _terminal?.FollowsEnd = Lines.StickToBottom;

    private bool TabKeys(KeyChord chord)
    {
        if (TerminalKeys.IsLeave(chord))
        {
            LeaveRequested?.Invoke();
            return true;
        }

        if (_terminal is not { } terminal || !TerminalKeys.ForTabs(terminal, chord))
        {
            return false;
        }

        if (terminal.Selected is { } now)
        {
            ScreenReader.Announce(now.AccessibleName);
        }
        else
        {
            // The last one was closed, and the stop with it.
            LeaveRequested?.Invoke();
        }

        return true;
    }

    private bool TextKeys(KeyChord chord)
    {
        if (_terminal is not { } terminal || _shown is not { } tab)
        {
            return false;
        }

        if (TerminalKeys.IsLeave(chord))
        {
            if (!terminal.ClearSelection())
            {
                LeaveRequested?.Invoke();
            }

            return true;
        }

        if (chord == KeyboardStop.Copy || chord == KeyboardStop.CopyAsTerminal)
        {
            return terminal.Copy();
        }

        if (chord == KeyboardStop.SelectAll)
        {
            Lines.StopFollowing();
            return Told(terminal.SelectAll());
        }

        if (TerminalKeys.MoveOf(chord) is { } key)
        {
            if (chord.Modifiers == KeyModifiers.None)
            {
                return Lines.HandleKey(key);
            }

            Lines.StopFollowing();
            int page = Math.Max(1, (int)(Lines.Height / Metrics.Terminal.LineHeight) - 1);
            if (terminal.Extend(key, page, LineAt(Lines.Height)) is not { } line)
            {
                return false;
            }

            Lines.BringIntoView(tab.Output.IndexOf(line));
            return Told(true);
        }

        return Changes.ChangesKeys.SidewaysFor(chord) is { } direction && Lines.ScrollSideways(direction * Metrics.DiffPanel.SidewaysStep);

        bool Told(bool done)
        {
            if (done)
            {
                ScreenReader.Announce(terminal.SelectionText);
            }

            return done;
        }
    }

    private bool SplitterKeys(KeyChord chord)
    {
        if (TerminalKeys.IsLeave(chord))
        {
            LeaveRequested?.Invoke();
            return true;
        }

        if (_terminal is not { } terminal || TerminalKeys.StepOf(chord) is not { } step)
        {
            return false;
        }

        terminal.Size.MoveByKey(TerminalSize.Reach(Height + step, WindowHeight));
        return true;
    }

    // The number of the line drawn at y, from the top of the list; for the command and Saffron's own words, the nearest line's.
    private long LineAt(double y) => _shown is { } tab ? tab.Output.FirstLine + (Lines.IndexAt(y) - tab.Output.IndexOf(tab.Output.FirstLine)) : 0;

    private void PressLine(PointerSpot spot)
    {
        KeyboardStop.Focus(TextStop);
        if (_terminal is { } terminal && _shown is { Output.HasLines: true })
        {
            // Lines that come in must not move the ones being chosen.
            Lines.StopFollowing();
            terminal.Press(LineAt(spot.Y - Lines.Y), spot.Shift);
        }
    }

    private void DragLines(PointerSpot spot)
    {
        if (_terminal is not { Selection: { } lines } terminal || _shown is not { } tab)
        {
            return;
        }

        long line = Math.Clamp(LineAt(spot.Y - Lines.Y), tab.Output.FirstLine, tab.Output.LastLine);
        if (line != lines.Head)
        {
            terminal.DragTo(line);
            Lines.BringIntoView(tab.Output.IndexOf(line));
        }
    }

    // "Send selection to thread" has taken its room by now: the last line chosen is still in view.
    private void LetLinesGo() => Dispatcher.Dispatch(() =>
    {
        if (_terminal?.Selection is { } lines && _shown is { } tab)
        {
            Lines.BringIntoView(tab.Output.IndexOf(lines.Head));
        }
    });

    private void HoldSplitter(PointerSpot spot)
    {
        _heldAt = spot.WindowY;
        _heldHeight = Height;
        SplitterHeld.Opacity = 1;
    }

    private void LetSplitterGo()
    {
        SplitterHeld.Opacity = 0;
        _terminal?.Size.Keep();
    }

    private void KeepShownTabInView()
    {
        // A sideways scroll view on GTK asks for more height than its content (as the workflow strip's).
        double height = ((IView)TabRow).Measure(double.PositiveInfinity, double.PositiveInfinity).Height;
        if (height > 0 && TabScroll.HeightRequest != height)
        {
            TabScroll.HeightRequest = height;
        }

        if (_shown is { } tab && TabRow.Children.OfType<View>().FirstOrDefault(view => ReferenceEquals(view.BindingContext, tab)) is { Width: > 0 } drawn && TabScroll.Width > 0)
        {
            double fade = Metrics.Terminal.FadeWidth;
            double target = TabScroll.ScrollX;
            target = Math.Max(target, drawn.X + drawn.Width - TabScroll.Width + fade);
            target = Math.Clamp(Math.Min(target, drawn.X - fade), 0, Math.Max(0, TabRow.Width - TabScroll.Width));
            if (Math.Abs(target - TabScroll.ScrollX) > 0.5)
            {
                _ = TabScroll.ScrollToAsync(target, 0, animated: false);
            }
        }

        ShowFades();
    }

    private void ShowFades()
    {
        double more = TabRow.Width - TabScroll.Width;
        LeftFade.IsVisible = more > 0.5 && TabScroll.ScrollX > 0.5;
        RightFade.IsVisible = more > 0.5 && TabScroll.ScrollX < more - 0.5;
    }
}
