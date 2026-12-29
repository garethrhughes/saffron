using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Terminal;

/// <summary>
/// The terminal drawer's view (features 0044 and 0045). Its keyboard stops beside its buttons: the splitter, the tabs, the shown command's text, a shell's bar, and
/// the shell itself, which only the user's press or key goes into. How high it is, is the thread view's to say, which knows the window.
/// </summary>
public sealed partial class TerminalDrawer : ContentView
{
    private readonly TerminalRowTemplate _rows;
    private readonly ShellNoticeView _commandNotice;

    // For a command that runs while its end isn't followed (feature 0044, AC-11).
    internal ContentButton JumpButton { get; } = JumpToEndButton.Create();
    private TerminalViewModel? _terminal;
    private TerminalTab? _shown;
    private double _heldAt;
    private double _heldHeight;
    private bool _waitingByKey;
    private bool _hadShellSelection;
    private ShellPane? _menuPane;

    // Where the keys were as the menu opened: in a shell, or what else had them, and how to give them back there (H-S11).
    private (ShellTerminal Terminal, ShellId Shell)? _menuShell;
    private Func<bool>? _menuRestore;
    private KeyboardPlace? _menuKeys;

    public TerminalDrawer()
    {
        InitializeComponent();
        _rows = new TerminalRowTemplate(() => _terminal?.Selection);
        Lines.RowTemplate = _rows;
        Lines.FollowingChanged += OnFollowing;
        Lines.Scrolled += (_, _) => ShowEdge();
        Lines.SizeChanged += (_, _) => ShowEdge();
        SecondPress.SetPressed(MenuCover, _ =>
        {
            _terminal?.Shells.CloseMenu();
            return true;
        });
        BindableLayout.SetItemTemplate(CommandRow, new DataTemplate(() => new TerminalTabView(() => _terminal?.TabsGuard.AcceptsPointerPress() != false, () => _terminal?.TabsGuard.Restart())));
        BindableLayout.SetItemTemplate(ShellRow, new DataTemplate(() => new ShellTabView(() => _terminal?.Shells.CloseGuard.AcceptsPointerPress() != false)));
        TabScroll.Scrolled += (_, _) => ShowFades();
        TabRow.SizeChanged += (_, _) => Dispatcher.Dispatch(KeepShownTabInView);
        Bar.SizeChanged += (_, _) => Dispatcher.Dispatch(KeepShownTabInView);
        BarButtons.SizeChanged += (_, _) => Dispatcher.Dispatch(KeepShownTabInView);
        SizeChanged += (_, _) => PlaceSelection();
        Body.SizeChanged += (_, _) => ShowRoom();
        foreach (ShellPane pane in (ShellPane[])[LeftPane, RightPane])
        {
            pane.LeaveRequested += () => _terminal?.LeaveShell();
            pane.KeysChanged += () => ShowKeys(pane);
            pane.SelectionChanged += PlaceSelection;
            pane.MenuAsked += at => OpenMenu(pane, at);
        }

        KeyboardStop.FocusedChanged += OnStop;
        Loaded += (_, _) =>
        {
            KeyboardStop.FocusedChanged -= OnStop;
            KeyboardStop.FocusedChanged += OnStop;
            ShowPanes();
        };
        Unloaded += (_, _) =>
        {
            KeyboardStop.FocusedChanged -= OnStop;
            LetShellsGo();
        };
        JumpButton.SetBinding(IsVisibleProperty, BindingBase.Create(static (TerminalViewModel terminal) => terminal.ShowsJump));
        JumpButton.Clicked += (_, _) => JumpToEnd();
        CommandPane.Insert(CommandPane.IndexOf(SelectionRow), JumpButton);
        Grid.SetRow(JumpButton, 2);
        _commandNotice = new ShellNoticeView(() => FocusAside(), () => _terminal?.Shells.CopyRefused(), () => _terminal?.Shells.DismissNotice());
        CommandPane.Insert(0, _commandNotice);
        Grid.SetRow(_commandNotice, 1);

        // IS-12: a key held since before the menu came chooses nothing in it.
        Menu.AcceptsKeyPress = () => _terminal?.Shells.IsKeyHeld != true;
        WaitingButton.KeyboardPressBegan += (_, _) => _waitingByKey = true;
        WaitingButton.Clicked += (_, _) => ShowWaiting();
        WaitingButton.AcceptsPointerPress = () => _terminal?.WaitingGuard.AcceptsPointerPress() != false;
        SendButton.AcceptsPointerPress = () => _terminal?.SendGuard.AcceptsPointerPress() != false;
        FootSendButton.AcceptsPointerPress = () => _terminal?.SendGuard.AcceptsPointerPress() != false;
        FootSendButton.Clicked += (_, _) => SendFromFoot();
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
        (KeyboardStop.Focused is { } stop && (ReferenceEquals(stop, TabStop) || ReferenceEquals(stop, TextStop) || ReferenceEquals(stop, Splitter)
            || ReferenceEquals(stop, LeftPane.Bar) || ReferenceEquals(stop, RightPane.Bar)))
        || ShellWithKeys is not null || KeyboardFocus.IsIn(this);

    /// <summary>The shell the user is typing in here; null when it is none.</summary>
    public ShellTabItem? ShellWithKeys => PaneWithKeys?.Tab;

    public bool FocusText() => CommandPane.IsVisible && TextStop.IsVisible && KeyboardStop.Focus(TextStop);

    /// <summary>The shell in view, in Split the active one: only for what the user pressed for it (feature 0045, AC-10a).</summary>
    public bool FocusShell() => ActivePane?.TakeKeys() == true;

    /// <summary>The keys wait on the bar over that shell, where nothing typed does anything, until its terminal can have them. True too when they are in the terminal already.</summary>
    public bool FocusShellAside() => ActivePane is { } pane && (pane.HasKeys || pane.FocusBar());

    public bool FocusOpenShell() => CommandPane.IsVisible && OpenShellButton.IsVisible && OpenShellButton.Focus();

    /// <summary>The keyboard waits here, where Return and Space do nothing, until what it goes to is shown.</summary>
    public bool FocusAside() => FocusText() || ActivePane?.FocusBar() == true || (Splitter.IsVisible && KeyboardStop.Focus(Splitter));

    protected override void OnBindingContextChanged()
    {
        // Its menu would be there still when the thread is shown again. Before what is in it goes, with the keys.
        _terminal?.Shells.CloseMenu();
        base.OnBindingContextChanged();
        if (_terminal is not null)
        {
            _terminal.PropertyChanged -= OnTerminalChanged;
            _terminal.SelectionChanged -= _rows.ShowSelection;
            _terminal.Tabs.CollectionChanged -= OnTabs;
            _terminal.Shells.Tabs.CollectionChanged -= OnTabs;
            _terminal.Shells.Arranged -= ShowPanes;
            _terminal.Shells.MenuCloses -= LeaveMenu;
            _terminal.Shells.PropertyChanged -= OnShellsChanged;
            KeyboardFocus.Moved -= OnKeysMoved;
            LetShellsGo();
        }

        _terminal = BindingContext as TerminalViewModel;
        if (_terminal is not null)
        {
            _terminal.PropertyChanged += OnTerminalChanged;
            _terminal.SelectionChanged += _rows.ShowSelection;
            _terminal.Tabs.CollectionChanged += OnTabs;
            _terminal.Shells.Tabs.CollectionChanged += OnTabs;
            _terminal.Shells.Arranged += ShowPanes;
            _terminal.Shells.MenuCloses += LeaveMenu;
            _terminal.Shells.PropertyChanged += OnShellsChanged;
        }

        BindableLayout.SetItemsSource(CommandRow, _terminal?.Tabs);
        BindableLayout.SetItemsSource(ShellRow, _terminal?.Shells.Tabs);
        ShellRow.IsVisible = _terminal?.Shells.Tabs.Count > 0;
        ShowTopEdge();
        ShowTab();
        ShowPanes();
        ShowRoom();
        PlaceSelection();
    }

    // Where "Send selection to thread" would leave the text under two lines, it takes the branch's place at the foot: what is about to be sent is still in view. A shell's is always
    // there: its terminal must not get another size because the user selected something in it.
    private void PlaceSelection()
    {
        bool low = Height > 0 && Height < Metrics.Terminal.RoomySelectionHeight;
        ShellPane? shell = SelectedPane;
        bool lines = CommandPane.IsVisible && _terminal?.HasSelection == true;
        SelectionRow.IsVisible = lines && !low;
        FootSelectionRow.IsVisible = shell is not null || (lines && low);
        FootLabel.IsVisible = !FootSelectionRow.IsVisible;
        FootSelectionLabel.Text = shell?.Tab is { } tab ? ShellSentences.SelectedIn(tab.Label) : _terminal?.SelectionText ?? string.Empty;
        bool has = shell is not null;
        if (has && !_hadShellSelection)
        {
            // It came under the pointer as the lines were let go.
            _terminal?.SendGuard.Restart();
        }

        _hadShellSelection = has;
    }

    // The shell whose lines the foot offers; none while the commands are the active place and have lines of their own.
    private ShellPane? SelectedPane
    {
        get
        {
            if (_terminal is not { } terminal || (terminal is { HasSelection: true, Shells: { ShowsCommands: true, Active: DrawerPane.Right } }))
            {
                return null;
            }

            return ActivePane is { HasSelection: true } active ? active : LeftPane.HasSelection ? LeftPane : RightPane.HasSelection ? RightPane : null;
        }
    }

    private void SendFromFoot()
    {
        if (SelectedPane?.Terminal is { } shell)
        {
            _terminal?.SendShellSelection(shell.ReadSelectionAsync, shell.Shell);
        }
        else
        {
            _terminal?.SendSelection();
        }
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

    private void OnTabs(object? sender, NotifyCollectionChangedEventArgs args)
    {
        ShellRow.IsVisible = _terminal?.Shells.Tabs.Count > 0;
        Dispatcher.Dispatch(KeepShownTabInView);
    }

    private ShellPane? ActivePane =>
        RightPane.Tab is not null && (LeftPane.Tab is null || _terminal?.Shells.Active == DrawerPane.Right) ? RightPane : LeftPane.Tab is not null ? LeftPane : null;

    protected override void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsVisible) && _rows is not null)
        {
            ShowPanes();
        }
    }

    // What is in each of the two places. A terminal that isn't in view watches no shell.
    private void ShowPanes()
    {
        if (!IsVisible || _terminal?.Shells is not { } shells)
        {
            LetShellsGo();
            return;
        }

        bool split = shells.IsSplitShown;
        LeftPane.Show(shells.Left, shells);
        RightPane.Show(shells.Right, shells);
        LeftPane.IsVisible = shells.Left is not null;
        RightPane.IsVisible = shells.Right is not null;
        CommandPane.IsVisible = shells.ShowsCommands;
        Divider.IsVisible = split;

        // DQ-403: as Terminal's in the header, while it is on.
        SplitFace.SetDynamicResource(Border.StrokeProperty, split ? "Color.Accent" : "Color.BorderColor");
        const int right = 2, whole = 3;
        Grid.SetColumnSpan(LeftPane, split ? 1 : whole);
        Grid.SetColumn(CommandPane, split ? right : 0);
        Grid.SetColumnSpan(CommandPane, split ? 1 : whole);
        ShowNotice();
        ShowRoom();
        ShowAccent();
        PlaceSelection();
        ShowStripName();
        Dispatcher.Dispatch(KeepShownTabInView);
    }

    private void LetShellsGo()
    {
        LeftPane.Show(null, null);
        RightPane.Show(null, null);
    }

    // A new shell starts at the size it will be shown in.
    private void ShowRoom()
    {
        if (_terminal is { } terminal && Body.Width > 0 && Body.Height > 0)
        {
            double width = terminal.Shells.IsSplitShown ? (Body.Width - Metrics.Terminal.SplitGap) / 2 : Body.Width;
            double bar = LeftPane.Tab is not null ? LeftPane.Bar.Height : Metrics.Terminal.BarHeight;
            terminal.Shells.Room = ShellGrid.SizeIn(width, Body.Height - bar);
        }
    }

    private void OnStop()
    {
        if (_terminal is { } terminal && ReferenceEquals(KeyboardStop.Focused, TextStop))
        {
            terminal.Shells.Activate(DrawerPane.Right);
        }

        ShowAccent();
    }

    private void ShowKeys(ShellPane pane)
    {
        if (pane.HasKeys)
        {
            _terminal?.Shells.Activate(ReferenceEquals(pane, LeftPane) ? DrawerPane.Left : DrawerPane.Right);
        }

        ShowAccent();
        PlaceSelection();
    }

    // AC-20: the line over the place that has the keys, and only where there are two.
    private void ShowAccent()
    {
        bool split = _terminal?.Shells.IsSplitShown == true;
        LeftPane.ShowAccent(split && LeftPane.HasKeys);
        RightPane.ShowAccent(split && RightPane.HasKeys);
        CommandAccent.IsVisible = split && CommandPane.IsVisible && ReferenceEquals(KeyboardStop.Focused, TextStop);
    }

    private void OnShellsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ShellsViewModel.Said))
        {
            ShowNotice();
            if (_terminal?.Shells.Notice is { Length: > 0 } notice)
            {
                ScreenReader.Announce(notice);
            }
        }
        else if (args.PropertyName == nameof(ShellsViewModel.IsMenuOpen) && _terminal?.Shells.IsMenuOpen != true)
        {
            KeyboardFocus.Moved -= OnKeysMoved;
        }
    }

    // At the place of the shell it is about (IS-10).
    private void ShowNotice()
    {
        ShellNotice? said = _terminal?.Shells.Said;
        bool right = _terminal?.Shells.NoticePlace == DrawerPane.Right;
        LeftPane.ShowNotice(right ? null : said);
        RightPane.ShowNotice(right && RightPane.Tab is not null ? said : null);
        _commandNotice.Show(right && RightPane.Tab is null ? said : null);
    }

    // ---- A shell's menu ----

    private void OpenMenu(ShellPane pane, Microsoft.Maui.Graphics.Point at)
    {
        if (_terminal?.Shells is not { } shells || pane.Terminal is not { } terminal)
        {
            return;
        }

        // Before anything moves them. Opened again from itself, the menu has them.
        if (!shells.IsMenuOpen)
        {
            _menuShell = PaneWithKeys is { Terminal: { Shell: { } typed } keys } ? (keys, typed) : null;
            (_menuRestore, _menuKeys) = _menuShell is null ? (DialogHost.CaptureFocus?.Invoke(), KeyboardPlace.Around(this)) : (null, null);
        }

        _menuPane = pane;
        shells.Activate(ReferenceEquals(pane, LeftPane) ? DrawerPane.Left : DrawerPane.Right);
        shells.OpenMenu(
            terminal.HasSelection ? () => Do(terminal.Copy) : null,
            pane.Tab is { Tab.IsRunning: true, IsLost: false } ? () => Do(terminal.Paste) : null,
            pane.Tab is { IsLost: false } ? () => Do(terminal.SelectAll) : null,
            terminal.HasSelection ? Send : null);

        // It is laid out unseen first, as the thread's menu is: measured before that, it is higher than it will be, and opens away from the press.
        double x = pane.X + Body.X + at.X, y = pane.Y + Body.Y + at.Y;
        double most = Metrics.Terminal.MenuMargin;
        Menu.Opacity = 0;
        Menu.Margin = new Thickness(most, most, 0, 0);

        // The keys don't stay in the shell under an open menu: they wait here until it is seen, and for as long as it is open when every entry is dimmed.
        pane.FocusBar();
        KeyboardFocus.Moved -= OnKeysMoved;
        KeyboardFocus.Moved += OnKeysMoved;
        IReadOnlyList<PopupMenuItem> items = shells.Menu;
        shells.Frames.AfterPaint(() =>
        {
            // Closed since, or opened again.
            if (!shells.IsMenuOpen || !ReferenceEquals(shells.Menu, items))
            {
                return;
            }

            Menu.Margin = new Thickness(Math.Clamp(x, most, Math.Max(most, Width - Menu.Width - most)), Math.Clamp(y, most, Math.Max(most, Height - Menu.Height - most)), 0, 0);
            Menu.Opacity = 1;
            if (shells.MayHaveKeys)
            {
                // Not from a dialog that opened meanwhile.
                Menu.FocusFirst();
            }
        });

        void Do(Action act)
        {
            pane.TakeKeys();
            act();
        }

        // As the foot's button. The keys wait on the bar until the message has them: nothing held down since the choice reaches the shell.
        void Send()
        {
            pane.FocusBar();
            _terminal?.SendShellSelection(terminal.ReadSelectionAsync, terminal.Shell);
        }
    }

    // The user went on elsewhere, as with a press in the side panel: the menu goes, and the keys stay where they are now. A dialog gives them back to the menu.
    private void OnKeysMoved() => Dispatcher.Dispatch(() =>
    {
        if (_terminal?.Shells is { IsMenuOpen: true, MayHaveKeys: true } shells && AreKeysElsewhere)
        {
            shells.CloseMenu();
        }
    });

    // On the bar they wait for the menu.
    private bool HasMenuKeys => KeyboardFocus.IsIn(Menu) || (_menuPane is { } pane && KeyboardFocus.IsIn(pane.Bar));

    private bool AreKeysElsewhere => !HasMenuKeys && KeyboardFocus.HolderInPlatform?.Invoke() is not null;

    // Escape, the user's own key, gives the keys back to where they were (DQ-458): to a shell only if it had them, and is the same one, running, in view and under no dialog
    // (H-S12), and only from the menu: what the user has gone on in since keeps them, and a press that left them nowhere brings them into no shell. Otherwise they wait on the
    // bar, where nothing typed does anything, and so they do after a press beside the menu (H-S13).
    private void LeaveMenu(bool byEscape)
    {
        ((ShellTerminal Terminal, ShellId Shell)? shell, Func<bool>? restore, KeyboardPlace? place) = (_menuShell, _menuRestore, _menuKeys);
        (_menuShell, _menuRestore, _menuKeys) = (null, null, null);
        if (AreKeysElsewhere)
        {
            return;
        }

        if (byEscape && HasMenuKeys && _terminal?.Shells.MayHaveKeys == true)
        {
            if (shell is { } typed)
            {
                if (PaneOf(typed.Terminal, typed.Shell) is { } pane && pane.TakeKeys())
                {
                    return;
                }
            }
            else if (restore is not null && place is not { IsStill: false } && restore())
            {
                return;
            }
        }

        if (_menuPane is not { Tab: not null } over || !over.FocusBar())
        {
            FocusAside();
        }
    }

    private ShellPane? PaneWithKeys => LeftPane.HasKeys ? LeftPane : RightPane.HasKeys ? RightPane : null;

    private ShellPane? PaneOf(ShellTerminal terminal, ShellId shell) => !IsVisible ? null
        : new[] { LeftPane, RightPane }.FirstOrDefault(pane => pane is { IsVisible: true, Tab: { Tab.IsRunning: true, IsLost: false } } && ReferenceEquals(pane.Terminal, terminal) && terminal.Shell == shell);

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
        else if (args.PropertyName is nameof(TerminalViewModel.HasSelection) or nameof(TerminalViewModel.SelectionText))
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

    private void ShowStripName() => SemanticProperties.SetDescription(TabStop, $"{TerminalSentences.Tabs}, {_terminal?.ActiveName}");

    private void ShowNames()
    {
        ShowStripName();
        if (_shown is { } tab)
        {
            // In capitals here: GTK's label doesn't transform a text that comes later. A screen reader is given the words.
            RunByLabel.Text = tab.RunBy.ToUpperInvariant();
            SemanticProperties.SetDescription(RunByLabel, tab.RunBy);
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

        if (terminal.ActiveName is { } now)
        {
            ScreenReader.Announce(now);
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

        // The tabs have what they need, within what "+" and the buttons at the right leave. The box around the scroller takes the width, as the strip's does: once laid out,
        // GTK keeps the scroller itself at its content's width, over the buttons.
        double needed = ((IView)TabRow).Measure(double.PositiveInfinity, double.PositiveInfinity).Width;
        double room = Bar.Width - Bar.Padding.HorizontalThickness - BarButtons.Width - Bar.ColumnSpacing
            - (NewShellButton.IsVisible ? NewShellButton.Width + Bar.ColumnSpacing : 0) - Bar.ColumnSpacing;
        if (needed > 0 && room > 0 && Math.Min(needed, room) is var width && Math.Abs(TabStop.WidthRequest - width) > 0.5)
        {
            TabStop.WidthRequest = width;
        }

        object? tab = _terminal?.Shells is { ShowsCommands: false } shells ? (shells.Active == DrawerPane.Right ? shells.Right ?? shells.Left : shells.Left) : _shown;
        HorizontalStackLayout row = tab is ShellTabItem ? ShellRow : CommandRow;
        if (tab is not null && row.Children.OfType<View>().FirstOrDefault(view => ReferenceEquals(view.BindingContext, tab)) is { Width: > 0 } drawn && TabScroll.Width > 0)
        {
            double left = row.X + drawn.X;
            double fade = Metrics.Terminal.FadeWidth;
            double target = TabScroll.ScrollX;
            target = Math.Max(target, left + drawn.Width - TabScroll.Width + fade);
            target = Math.Clamp(Math.Min(target, left - fade), 0, Math.Max(0, TabRow.Width - TabScroll.Width));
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
