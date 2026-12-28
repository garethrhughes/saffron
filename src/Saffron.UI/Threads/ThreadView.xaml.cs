using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

public sealed partial class ThreadView : ContentView
{
    private readonly PanelViewSwitch _changesSwitch = new();
    private readonly PanelCloseButton _changesClose = new();
    private readonly PanelCloseButton _commitClose = new();
    private readonly Dictionary<string, double> _lastWidths = [];
    private ThreadViewModel? _thread;
    private bool _fitQueued;
    private bool _panelWasOpen;

    // Where focus was as the panel opened, for the panel its shortcut opened (DQ-114); null when it was nowhere known.
    private View? _focusBeforePanel;
    private readonly WaitingCardReveal _reveal;
    private readonly Selecting.ThreadSelector _selector;

    // How high the thread has to be for the waiting card the user asked for; 0 when none was, or the user set the drawer's height since.
    private double _cardNeeds;

    public ThreadView()
    {
        InitializeComponent();
        _reveal = new WaitingCardReveal(Transcript);
        _selector = new Selecting.ThreadSelector(Transcript);

        // Any press beside the thread's menu closes it, and is nothing else.
        Controls.SecondPress.SetPressed(TextMenuCover, _ =>
        {
            _thread?.TextMenu.Close();
            return true;
        });
        ChangesPanel.ViewSwitch = _changesSwitch;
        ChangesPanel.CloseButton = _changesClose;
        CommitPanel.CloseButton = _commitClose;
        OverlayShadowBox.Shadow = OverlayShadow();
        TextMenu.AcceptsKeyPress = () => _thread?.Keyboard.IsRepeat != true;
        ChangesPanel.LeaveRequested += LeavePanel;
        EventsPanel.LeaveRequested += LeavePanel;
        Drawer.LeaveRequested += () => Composer.FocusInput();
        foreach (VisualElement above in (VisualElement[])[Header, StripRow, ComposerRow])
        {
            above.SizeChanged += (_, _) => ShowTerminal();
        }
    }

    protected override void OnBindingContextChanged()
    {
        // While its view is still drawn and can say whether the keyboard is in it (feature 0048, AC-6c).
        if (!ReferenceEquals(_thread, BindingContext))
        {
            _thread?.TextMenu.Close();
        }

        base.OnBindingContextChanged();
        if (_thread is not null)
        {
            _thread.Composer.PropertyChanged -= OnComposerChanged;
            _thread.Dialogs.PropertyChanged -= OnDialogChanged;
            _thread.PropertyChanged -= OnThreadChanged;
            _thread.TextMenu.PropertyChanged -= OnTextMenuChanged;
            _thread.TextMenu.HasKeys = null;
            _thread.Announced -= OnAnnounced;
            _thread.PanelFocusReturns -= ReturnFocus;
            _thread.StagesFocusMoves -= MoveStagesFocus;
            _thread.HeaderTextChanged -= QueueFit;
            _thread.Terminal.FocusMoves -= MoveTerminalFocus;
            _thread.Terminal.Shells.KeysAreIn = null;
            _thread.Terminal.WaitingAsked -= BringWaitingCard;
            _thread.Terminal.PropertyChanged -= OnTerminalChanged;
            _thread.Terminal.Size.PropertyChanged -= OnTerminalSize;
        }

        _thread = BindingContext as ThreadViewModel;
        _panelWasOpen = false;
        _focusBeforePanel = null;
        LetWaitingCardGo();
        _selector.Follow(_thread?.Selectable);
        if (_thread is not null)
        {
            _thread.Composer.PropertyChanged += OnComposerChanged;
            _thread.Dialogs.PropertyChanged += OnDialogChanged;
            _thread.PropertyChanged += OnThreadChanged;
            _thread.TextMenu.PropertyChanged += OnTextMenuChanged;
            _thread.TextMenu.HasKeys = () => Controls.KeyboardFocus.IsIn(TextMenu);
            _thread.Announced += OnAnnounced;
            _thread.PanelFocusReturns += ReturnFocus;
            _thread.StagesFocusMoves += MoveStagesFocus;
            _thread.HeaderTextChanged += QueueFit;
            _thread.Terminal.FocusMoves += MoveTerminalFocus;
            _thread.Terminal.Shells.KeysAreIn = KeysAreIn;
            _thread.Terminal.WaitingAsked += BringWaitingCard;
            _thread.Terminal.PropertyChanged += OnTerminalChanged;
            _thread.Terminal.Size.PropertyChanged += OnTerminalSize;
        }

        // The switch sits inside the Changes panel, whose content is the thread's Changes, but it is the thread's.
        _changesSwitch.BindingContext = _thread;
        _changesClose.BindingContext = _thread;
        _commitClose.BindingContext = _thread;
        ShowPanel();
        ShowTerminal();
        QueueFit();
    }

    public bool FocusMessageBox() => Composer.FocusInput();

    // Feature 0031, AC-6: the allowance list opens upward from the permission chip.
    private void OnComposerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ComposerViewModel.IsAllowanceListOpen))
        {
            return;
        }

        ShowCover();
        if (_thread?.Composer.IsAllowanceListOpen == true && Composer.ChipButton(Saffron.Contracts.Threads.ComposerChipIds.Permissions) is { } chip)
        {
            AllowancePopover.Anchor = chip;
        }
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        ShowPanel();
        ShowTerminal();
        FitHeader();
    }

    private void OnTerminalSize(object? sender, PropertyChangedEventArgs args)
    {
        // The user's own height goes before the card's.
        _cardNeeds = 0;
        ShowTerminal();
    }

    private void OnTerminalChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(Terminal.TerminalViewModel.IsWaiting) or nameof(Terminal.TerminalViewModel.IsMaximised) && _thread is not { Terminal: { IsWaiting: true, IsMaximised: false } })
        {
            LetWaitingCardGo();
            ShowTerminal();
        }
    }

    private void LetWaitingCardGo()
    {
        _reveal.Cancel();
        _cardNeeds = 0;
    }

    // "Waiting for you" (AC-3): the card comes into view, the drawer giving way where it must, and only then, asked for by key, does the keyboard go to it: to the card
    // itself, which answers nothing, from its top when it is higher than the thread can be. Until then it waits on the drawer's text, so that a key typed ahead does nothing.
    private void BringWaitingCard(bool byKey)
    {
        if (_thread is not { } thread)
        {
            return;
        }

        bool aside = byKey && Drawer.FocusAside();
        _reveal.Bring(
            thread.Frames,
            needs =>
            {
                // A pixel more: the backend cuts a height down to whole ones.
                _cardNeeds = Math.Ceiling(needs) + 1;
                ShowTerminal();
            },
            card =>
            {
                thread.CardCameIntoView();
                if (byKey && (!aside || Drawer.HasKeyboardFocus))
                {
                    Controls.KeyboardStop.Focus(card);
                }
            });
    }

    // DQ-9: the drawer is as high as the user made it, within what the window has to give; maximised it has the thread's place. Neither can XAML say.
    private void ShowTerminal()
    {
        bool open = _thread is { ShowsTerminal: true };
        bool maximised = open && _thread is { Terminal.IsMaximised: true };
        if (Drawer.IsVisible && !open && _thread is { IsConversationShown: true } && Drawer.HasKeyboardFocus)
        {
            // Closed from inside it: the keyboard was on what goes away. The composer may be coming back in this same change.
            Dispatcher.Dispatch(() => Composer.FocusInput());
        }

        double window = WindowSize().Height;
        double room = Height - Header.Height - (StripRow.IsVisible ? StripRow.Height : 0) - ComposerRow.Height - Math.Max(Metrics.Terminal.TranscriptMinHeight, _cardNeeds);
        GridLength height = !open ? new GridLength(0)
            : maximised ? GridLength.Star
            : new GridLength(Terminal.TerminalSize.Drawn(_thread!.Terminal.Size.Chosen, window, Height > 0 ? room : double.PositiveInfinity));
        GridLength transcript = maximised ? new GridLength(0) : GridLength.Star;
        if (!TranscriptRow.Height.Equals(transcript))
        {
            TranscriptRow.Height = transcript;
        }

        if (!TerminalRow.Height.Equals(height))
        {
            TerminalRow.Height = height;
        }

        Drawer.WindowHeight = window;
        Drawer.IsVisible = open;
    }

    // A shell by its id: its view can be another by the time that is asked again. Else whatever stop, button or field has the keyboard.
    private object? KeysAreIn() => Drawer.ShellWithKeys?.Id
        ?? (Controls.KeyboardFocus.HolderInPlatform is { } holder ? holder() : Controls.KeyboardStop.Focused ?? Controls.ContentButton.KeyboardFocused ?? (Composer.HasInputFocus ? Composer : (object?)null));

    private void MoveTerminalFocus(Terminal.TerminalFocus target)
    {
        if (target == Terminal.TerminalFocus.Shell)
        {
            MoveIntoShell();
        }
        else
        {
            Dispatcher.Dispatch(() => MoveTo(target));
        }
    }

    // Its view is made in a later turn. Until then the keys wait on its bar; if they are no longer there, or a dialog has come, the user went elsewhere, and what they type next
    // is for that: the shell is only shown (feature 0045, AC-10a; infosec over stream C, P-1).
    private void MoveIntoShell()
    {
        if (_thread is not { } thread || !thread.Terminal.Shells.MayHaveKeys)
        {
            return;
        }

        Drawer.FocusShellAside();
        object? waits = KeysAreIn();
        Dispatcher.Dispatch(() =>
        {
            if (ReferenceEquals(thread, _thread) && thread.Terminal.Shells.MayHaveKeys && Equals(waits, KeysAreIn()))
            {
                Drawer.FocusShell();
            }
        });
    }

    private void MoveTo(Terminal.TerminalFocus target)
    {
        bool moved = target switch
        {
            Terminal.TerminalFocus.Text => Drawer.FocusText(),
            Terminal.TerminalFocus.OpenShell => Drawer.FocusOpenShell(),
            _ => false,
        };
        if (!moved)
        {
            Composer.FocusInput();
        }
    }

    // The panel is 360 to 640 (the frame's 420 until a splitter can change it) beside the thread, or over the thread's
    // right-hand side in a window under 1180 wide, so the composer keeps its width (DQ-71, DQ-81). XAML cannot say that,
    // nor a column that is 0 while hidden.
    private void ShowPanel()
    {
        // Set first: lying over the thread while a request waits closes the panel (M-1), so what is open is read after.
        RightPanelPlacement placement = Metrics.DiffPanel.Place(WindowSize().Width, Metrics.DiffPanel.Width);
        if (_thread is not null && Width > 0)
        {
            _thread.PanelOverlays = placement.Overlays;
        }

        // DQ-188: Stages takes the panel's place while it is open; the panel comes back as it was.
        bool stages = _thread is { IsStagesOpen: true };
        StagesPane.IsVisible = stages;
        bool commit = _thread is { ShowsCommit: true } && !stages;
        bool changes = _thread is { ShowsChangesList: true } && !stages;
        bool events = _thread is { IsEventsOpen: true } && !stages;
        bool open = changes || events || commit;
        if (open && !_panelWasOpen)
        {
            _focusBeforePanel = FocusedOutsidePanel();
        }

        _panelWasOpen = open;

        // Feature 0045, AC-20: two terminals side by side have no room under a panel that lies over the thread.
        _thread?.Terminal.Shells.SetFitsSplit(!(open && placement.Overlays));
        bool focusInside = (ChangesPanel.IsVisible && (ChangesPanel.HasKeyboardFocus || Controls.KeyboardFocus.IsIn(ChangesPanel)))
            || (EventsPanel.IsVisible && (EventsPanel.HasKeyboardFocus || Controls.KeyboardFocus.IsIn(EventsPanel)))
            || (CommitPanel.IsVisible && (Controls.KeyboardFocus.IsIn(CommitPanel) || (Controls.KeyboardStop.Focused is { } focused && IsInside(focused, CommitPanel))));
        if (focusInside && !open && _thread is not null)
        {
            // Closed from inside it (the chord): focus goes back to the control that opened it (DQ-114).
            ReturnFocus(_thread.PanelFocusTarget);
        }
        else if (focusInside && ((ChangesPanel.IsVisible && !changes) || (EventsPanel.IsVisible && !events) || (CommitPanel.IsVisible && !commit)))
        {
            // Switched from inside it (the chord): focus goes where it was before it came into the panel, the composer (X2c-C4).
            Composer.FocusInput();
        }

        double column = open && !placement.Overlays && Width > 0 ? placement.Width : 0;
        if (PanelColumn.Width.Value != column)
        {
            PanelColumn.Width = new GridLength(column);
        }

        Place(ChangesPanel, placement);
        Place(EventsPanel, placement);
        Place(CommitPanel, placement);
        OverlayShadowLayer.IsVisible = open && placement.Overlays;
        OverlayShadowBox.WidthRequest = placement.Width;
        ChangesPanel.IsVisible = changes;
        EventsPanel.IsVisible = events;
        CommitPanel.IsVisible = commit;
        ShowCover();
    }

    // The thread's menu, its corner where the press was or the keys are, moved in where it has no room; the keyboard goes into it. How high it is is known once it is laid out:
    // asked before that, GTK's rows say up to three times as much. So it is laid out unseen for a frame, where it has all the room there is.
    private void OnTextMenuChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Selecting.ThreadTextMenu.IsOpen))
        {
            ShowCover();
        }

        if (args.PropertyName != nameof(Selecting.ThreadTextMenu.IsOpen) || _thread is not { TextMenu: { IsOpen: true } menu } thread)
        {
            return;
        }

        const double most = Metrics.PopupMenu.WindowMargin;
        TextMenu.Opacity = 0;
        TextMenu.Margin = new Thickness(most, most, 0, 0);
        IReadOnlyList<Controls.PopupMenuItem> items = menu.Items;
        thread.Keyboard.AfterPaint(() =>
        {
            // Closed since, or opened again.
            if (!menu.IsOpen || !ReferenceEquals(menu.Items, items))
            {
                return;
            }

            (double x, double y) = (menu.At.X, menu.At.Y);
            for (VisualElement? at = menu.Over ?? Transcript; at is not null && !ReferenceEquals(at, this); at = at.Parent as VisualElement)
            {
                (x, y) = (x + at.X, y + at.Y);
            }

            TextMenu.Margin = new Thickness(
                Math.Clamp(x, most, Math.Max(most, Width - TextMenu.Width - most)), Math.Clamp(y, most, Math.Max(most, Height - TextMenu.Height - most)), 0, 0);
            TextMenu.Opacity = 1;
            TextMenu.FocusFirst();
        });
    }

    private void OnDialogChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Controls.DialogPresenter.Current))
        {
            ShowCover();
        }
    }

    // What a dialog, the ⋯ menu, the permission chip's list or a panel over the thread hides of a card hasn't been seen (infosec M-4, L-5): whatever else comes to open
    // over the transcript belongs here too. Stages and the maximised drawer take the thread's place instead.
    private void ShowCover() => Transcript.IsCovered = _thread is { } thread
        && (thread.Dialogs.Current is not null || thread.IsMoreMenuOpen || thread.Composer.IsAllowanceListOpen || OverlayShadowLayer.IsVisible
            || (thread.TextMenu is { IsOpen: true, Over: { } over } && !ReferenceEquals(over, Transcript)));

    // Over the thread (DQ-91): no scrim, so the thread stays live and a click on it leaves the panel open; a shadow on
    // the left edge only, beside the 1 px border (OverlayShadowLayer). Widening the window past 1180 docks it again at its width.
    private static void Place(View panel, RightPanelPlacement placement)
    {
        Grid.SetColumn(panel, placement.Overlays ? 0 : 1);
        Grid.SetColumnSpan(panel, placement.Overlays ? 2 : 1);
        panel.HorizontalOptions = placement.Overlays ? LayoutOptions.End : LayoutOptions.Fill;
        panel.WidthRequest = placement.Overlays ? placement.Width : -1;
    }

    /// <summary>The panel over the thread: a shadow on its left edge only, -12 0 32 in pop-shadow (DQ-91).</summary>
    public static Shadow OverlayShadow()
    {
        Shadow shadow = new()
        {
            Offset = new Microsoft.Maui.Graphics.Point(Metrics.DiffPanel.OverlayShadowOffsetX, 0),
            Radius = (float)Metrics.DiffPanel.OverlayShadowBlur,
            Opacity = 1,
        };
        shadow.SetDynamicResource(Shadow.BrushProperty, "Color.PopShadow");
        return shadow;
    }

    // Escape in the panel: the panel over the thread closes and focus goes back as DQ-114 says (the view model raises
    // PanelFocusReturns); the docked panel stays open and focus goes back to the composer (DQ-91).
    private void LeavePanel()
    {
        if (_thread?.LeavePanel() != true)
        {
            Composer.FocusInput();
        }
    }

    // DQ-114: the Changes button, ⋯, or where focus was when the panel's shortcut opened it; the composer when that is gone.
    private void ReturnFocus(PanelFocusReturn target)
    {
        View? to = target switch
        {
            PanelFocusReturn.ChangesButton => ChangesButton,
            PanelFocusReturn.MoreButton => MoreButton,
            _ => _focusBeforePanel,
        };
        if (to is not { IsVisible: true, IsEnabled: true } || !Controls.KeyboardStop.Focus(to))
        {
            Composer.FocusInput();
        }
    }

    // What had focus outside the panel as it opened: a keyboard stop, the composer's input or a header button; null otherwise. A button is asked for
    // through KeyboardFocus: MAUI doesn't know of a button's focus on Linux.
    private View? FocusedOutsidePanel()
    {
        if (Controls.KeyboardStop.Focused is { } stop && !IsInside(stop, ChangesPanel) && !IsInside(stop, EventsPanel) && !IsInside(stop, CommitPanel))
        {
            return stop;
        }

        if (Composer.HasInputFocus)
        {
            return null;
        }

        return new View[] { ChangesButton, TerminalButton, MoreButton, PauseButton }.FirstOrDefault(Controls.KeyboardFocus.IsIn);
    }

    private static bool IsInside(Element element, Element panel)
    {
        for (Element? at = element; at is not null; at = at.Parent)
        {
            if (ReferenceEquals(at, panel))
            {
                return true;
            }
        }

        return false;
    }

    // The window's size: the page's, the outermost element that has one.
    private Microsoft.Maui.Graphics.Size WindowSize()
    {
        VisualElement outermost = this;
        while (outermost.Parent is VisualElement parent)
        {
            outermost = parent;
        }

        return outermost.Width > 0 ? new(outermost.Width, outermost.Height) : new(Width, Height);
    }

    private void QueueFit()
    {
        if (_fitQueued)
        {
            return;
        }

        _fitQueued = true;
        Dispatcher.Dispatch(() =>
        {
            _fitQueued = false;
            FitHeader();
        });
    }

    // DQ-80: measures each part of the header as drawn in full and asks ThreadHeaderFit how far it must give way. A part
    // that has given way is not measured (a view whose parent is hidden does not measure reliably on GTK): the width it
    // had while it showed stands. One never seen with its text brings everything back for one pass.
    private void FitHeader()
    {
        if (_thread is null || Handler is null || Width <= 0)
        {
            return;
        }

        ThreadViewModel thread = _thread;
        double? title = Measured("title", TitleLabel, thread.Title, shown: true);
        double? chip = ChipWidth(thread);
        double? activity = thread.HasActivity ? Measured("activity", ActivityLabel, thread.ActivityText, thread.ShowsActivityText) : 0;
        double? changes = Measured("changes", ChangesLabel, thread.ChangesButtonText, thread.ShowsChangesText);
        double? pause = thread.CanPause ? Measured("pause", PauseButton, PauseButton.Text, shown: true) : 0;
        double? terminal = Measured("terminal", TerminalLabel, TerminalLabel.Text, thread.ShowsTerminalButton);
        if (title is not > 0 || terminal is null || chip is null || activity is null || changes is null || pause is null)
        {
            if (title is > 0 && thread.HeaderFit != HeaderFit.Full)
            {
                thread.HeaderFit = HeaderFit.Full;
                QueueFit();
            }

            return;
        }

        HeaderWidths widths = new(
            Title: title.Value,
            Chip: chip.Value,
            ChipIcon: Metrics.ThreadHeader.ChipIconWidth,
            Activity: activity.Value > 0 ? Metrics.Streaming.HeaderDot + Metrics.Streaming.HeaderGap + activity.Value : 0,
            ActivityDot: thread.HasActivity ? Metrics.Streaming.HeaderDot : 0,
            Pause: pause.Value,
            Changes: (2 * Metrics.ThreadHeader.ButtonBorder) + (2 * Metrics.ThreadHeader.ToggleButtonPaddingHorizontal) + changes.Value,
            ChangesIcon: Metrics.ThreadHeader.ChangesIconButtonWidth,
            More: Metrics.ThreadHeader.MoreButtonSize,
            Terminal: (2 * Metrics.ThreadHeader.ButtonBorder) + (2 * Metrics.ThreadHeader.ToggleButtonPaddingHorizontal) + terminal.Value);
        HeaderFitResult fit = ThreadHeaderFit.Choose(widths, Width - HeaderRow.Padding.HorizontalThickness);
        thread.HeaderFit = fit.Fit;
        GridLength column = fit.Fit == HeaderFit.Full ? GridLength.Auto : new GridLength(fit.TitleWidth);
        if (!TitleColumn.Width.Equals(column))
        {
            TitleColumn.Width = column;
        }
    }

    // The chip in full: its padding, its icon and the gap after it, the branch, and "· worktree" after another gap.
    private double? ChipWidth(ThreadViewModel thread)
    {
        double icon = thread.ShowsBranchIcon ? Metrics.ThreadHeader.BranchIconSize + Metrics.ThreadHeader.BranchPillGap
            : thread.ShowsFolderIcon ? Metrics.ThreadHeader.CheckoutIconSize + Metrics.ThreadHeader.BranchPillGap
            : 0;
        double? text = Measured("chip", ChipLabel, thread.LocationChipText, thread.ShowsFullChip);
        double? suffix = thread.HasLocationChipSuffix ? Measured("suffix", ChipSuffixLabel, thread.LocationChipSuffix, thread.ShowsFullChip) : 0;
        if (text is null || suffix is null)
        {
            return null;
        }

        double suffixGap = suffix.Value > 0 ? Metrics.ThreadHeader.BranchPillGap : 0;
        return (2 * Metrics.ThreadHeader.BranchPillPaddingHorizontal) + icon + text.Value + suffixGap + suffix.Value;
    }

    // A part's natural width with this text: measured while it shows, else the width it had then; null if never seen.
    private double? Measured(string part, View view, string text, bool shown)
    {
        string key = $"{part}\n{text}";
        if (shown)
        {
            double width = ((IView)view).Measure(double.PositiveInfinity, double.PositiveInfinity).Width;
            if (width > 0)
            {
                _lastWidths[key] = width;
                return width;
            }
        }

        return _lastWidths.TryGetValue(key, out double last) ? last : null;
    }

    // Stages opened or closed by its key or ⋯: focus into the list once it shows, or back to the composer once it is back.
    private void MoveStagesFocus(StagesFocus target) => Dispatcher.Dispatch(() =>
    {
        if (target == StagesFocus.List)
        {
            StagesPane.FocusList();
        }
        else
        {
            Composer.FocusInput();
        }
    });

    // "The agent is waiting for you", once when the approval card appears. The card itself never takes focus (D-19).
    private static void OnAnnounced(string text) => ScreenReader.Announce(text);

    private void OnThreadChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ThreadViewModel.IsChangesOpen) or nameof(ThreadViewModel.IsEventsOpen)
            or nameof(ThreadViewModel.IsStagesOpen) or nameof(ThreadViewModel.ShowsCommit))
        {
            ShowPanel();
        }
        else if (args.PropertyName is nameof(ThreadViewModel.ShowsTerminal) or nameof(ThreadViewModel.ShowsThread))
        {
            ShowTerminal();
        }
        else if (args.PropertyName is nameof(ThreadViewModel.Title) or nameof(ThreadViewModel.LocationChipText)
                 or nameof(ThreadViewModel.LocationChipSuffix) or nameof(ThreadViewModel.HasActivity)
                 or nameof(ThreadViewModel.ActivityText) or nameof(ThreadViewModel.CanPause))
        {
            QueueFit();
        }
        else if (args.PropertyName == nameof(ThreadViewModel.IsMoreMenuOpen) && _thread is not null)
        {
            ShowCover();

            // Focus goes into the menu when it opens, and back to the ⋯ button when it closes.
            Dispatcher.Dispatch(() =>
            {
                if (_thread is null)
                {
                    return;
                }

                if (_thread.IsMoreMenuOpen)
                {
                    MoreMenu.FocusFirst();
                }
                else
                {
                    MoreButton.Focus();
                }
            });
        }
    }
}
