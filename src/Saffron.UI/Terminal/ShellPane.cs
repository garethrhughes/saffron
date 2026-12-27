using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Shells;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Terminal;

/// <summary>
/// The place of one of the user's shells in the drawer (feature 0045; WsTerminal): the bar, which is Saffron's own and says whose terminal this is and where it was started (AC-13a), over
/// the terminal. The bar is a keyboard stop that does nothing with what is typed: where the keys go when Saffron has to take them from the shell (AC-10a). Each shell has a terminal view of its
/// own, which is let go of as soon as it isn't in view.
/// </summary>
public sealed class ShellPane : ContentView
{
    private readonly Grid _grid = new() { RowSpacing = 0, RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)] };
    private readonly ContentView _bar = new();
    private readonly Label _folder = Word(TextStyles.Mono11);
    private readonly Label _state = Word(TextStyles.Hint);
    private readonly BoxView _accent = new() { HeightRequest = Metrics.Terminal.SplitAccent, VerticalOptions = LayoutOptions.Start, InputTransparent = true, IsVisible = false };
    private readonly ContentButton _jump = JumpToEndButton.Create();
    private ShellsViewModel? _shells;
    private CardPointerGuard? _jumped;
    private bool _hadKeys;

    public ShellPane()
    {
        Label whose = Word(TextStyles.Eyebrow);
        whose.Text = ShellSentences.YourShell.ToUpperInvariant();
        SemanticProperties.SetDescription(whose, ShellSentences.YourShell);
        _folder.LineBreakMode = LineBreakMode.MiddleTruncation;
        Grid words = new()
        {
            Padding = Metrics.Terminal.HeaderPadding,
            ColumnSpacing = Metrics.Terminal.HeaderGap,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
        };
        words.Add(whose);
        words.Add(_folder, 1);
        words.Add(_state, 2);
        _bar.Content = words;
        AutomationProperties.SetIsInAccessibleTree(_bar, true);
        DesignId.SetId(_bar, "div:shell-bar");
        DesignId.SetId(_folder, "span:shell-folder");
        DesignId.SetId(_state, "span:shell-state");
        KeyboardStop.SetKeys(_bar, BarKeys);
        _accent.SetDynamicResource(BoxView.ColorProperty, "Color.Accent");
        DesignId.SetId(_accent, "div:split-accent");
        _grid.Add(_bar);
        _grid.Add(_accent);
        _jump.IsVisible = false;
        _jump.AcceptsPointerPress = () =>
        {
            // Asked first as the pointer goes down, before the button gets the keys.
            _hadKeys |= HasKeys;
            return true;
        };
        _jump.PropertyChanged += (_, args) => _hadKeys &= args.PropertyName != nameof(ContentButton.PointerState) || _jump.PointerState != ButtonPointerState.Rest;
        _jump.Clicked += (_, _) => JumpToEnd();
        _grid.Add(_jump, 0, 1);
        Grid.SetRowSpan(_accent, 2);
        Content = _grid;
    }

    /// <summary>Ctrl+` in the shell, or Escape on its bar.</summary>
    public event Action? LeaveRequested;

    /// <summary>The keys came to the shell or left it.</summary>
    public event Action? KeysChanged;

    public event Action? SelectionChanged;

    /// <summary>The menu was asked for at this point of the pane.</summary>
    public event Action<Point>? MenuAsked;

    public ShellTabItem? Tab { get; private set; }

    /// <summary>The terminal in view; null without a shell.</summary>
    internal ShellTerminal? Terminal { get; private set; }

    /// <summary>The neutral stop, for tests.</summary>
    internal View Bar => _bar;

    public bool HasKeys => Terminal?.HasKeys == true;

    public bool HasSelection => Terminal?.HasSelection == true;

    /// <summary>Marks the pane that has the keys, in Split.</summary>
    public void ShowAccent(bool on) => _accent.IsVisible = on;

    /// <summary>Shows this shell, or none. If the user typed in the one that goes, the keys wait on the bar: nothing but their own press gives them to the next (AC-10a).</summary>
    public void Show(ShellTabItem? tab, ShellsViewModel? shells)
    {
        if (ReferenceEquals(tab, Tab))
        {
            return;
        }

        Tab?.PropertyChanged -= OnTabChanged;
        Terminal?.GiveKeysAway();
        (Tab, _shells) = (tab, shells);
        LetGo();
        if (tab is null || shells?.Screens is not { } screens)
        {
            return;
        }

        tab.PropertyChanged += OnTabChanged;

        // A new view watches anew.
        tab.IsLost = false;
        ShellTerminal terminal = Terminal = new() { Aside = _bar, Takes = tab.Placed.Takes, TakesPointer = () => _jumped?.AcceptsPointerPress() != false };
        tab.Placed.ViewMade();
        terminal.Painted += tab.Placed.Painted;
        terminal.Painted += ShowJump;
        terminal.LeaveRequested += () => LeaveRequested?.Invoke();
        terminal.PasteAsked += question => shells.AskPaste(question.Shell, question.Asks, question.IsTypingDropped, mayTakeKeys => Pasted(terminal, question, mayTakeKeys));
        terminal.PasteRefused += failure => shells.PasteRefused(failure.Reason, failure.IsTypingDropped);
        terminal.WatchFailed += _ => tab.IsLost = true;
        terminal.KeysChanged += () =>
        {
            if (terminal.HasKeys)
            {
                tab.Placed.KeysCame();
            }

            KeysChanged?.Invoke();
        };
        terminal.SelectionChanged += () => SelectionChanged?.Invoke();
        terminal.MenuAsked += at => MenuAsked?.Invoke(new Point(at.X, at.Y + _bar.Height));
        SemanticProperties.SetDescription(terminal, tab.AccessibleName);
        DesignId.SetId(terminal, "pre:shell");
        ShowWords(tab);
        Grid.SetRow(terminal, 1);
        _grid.Insert(0, terminal);
        (terminal.Screens, terminal.Shell) = (screens, tab.Id);
    }

    /// <summary>The user's press or key asked for it.</summary>
    public bool TakeKeys() => Terminal?.TakeKeys() == true || (Terminal is not null && FocusBar());

    public bool FocusBar() => KeyboardStop.Focus(_bar);

    // Yes to the question: the text goes in, and what is typed next with it, if the user is still where the question left them.
    private void Pasted(ShellTerminal terminal, ShellPasteQuestion question, bool mayTakeKeys)
    {
        if (ReferenceEquals(terminal, Terminal))
        {
            terminal.ConfirmPaste(question.Shell, question.Asks.Id);
            Tab?.Placed.Arm();
            if (mayTakeKeys)
            {
                terminal.TakeKeys();
            }
        }
    }

    // Over the shell's text while the user has scrolled back on the ordinary screen. Saffron's own words alone, so nothing a program prints there can pass for it (IS-4).
    private void ShowJump()
    {
        bool shows = Terminal is { IsAtEnd: false, Session.Frame.IsAlternate: false } && Tab is { IsLost: false };
        if (!shows && _jump.IsVisible && KeyboardFocus.IsIn(_jump))
        {
            // It goes by itself: the platform would give what it had to whatever is next, which is the shell.
            FocusBar();
        }

        _jump.IsVisible = shows;
    }

    // IS-5: the program hears nothing of it, and neither does it of the rest of a double press, which falls on the text. The keys stay in the shell only if they were there.
    private void JumpToEnd()
    {
        if (Terminal is not { } terminal || _shells is not { } shells)
        {
            return;
        }

        _jumped = shells.NewGuard();
        _jumped.Arm(0);
        if (!_hadKeys || !terminal.TakeKeys())
        {
            FocusBar();
        }

        _hadKeys = false;
        terminal.ScrollToEnd();
        _jump.IsVisible = false;
    }

    private void LetGo()
    {
        if (Terminal is { } terminal)
        {
            Terminal = null;
            _jumped = null;
            _grid.Remove(terminal);
            terminal.Release();
            ShowJump();
            SelectionChanged?.Invoke();
        }
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ShellTabItem.State) && sender is ShellTabItem tab)
        {
            ShowWords(tab);
            ShowJump();
        }
    }

    private void ShowWords(ShellTabItem tab)
    {
        _folder.Text = tab.Tab.Folder;
        _state.Text = tab.State;
        SemanticProperties.SetDescription(_bar, $"{ShellSentences.YourShell}, {tab.Label}, {tab.Tab.Folder}, {tab.State}");
    }

    private bool BarKeys(KeyChord chord)
    {
        if (TerminalKeys.IsLeave(chord))
        {
            LeaveRequested?.Invoke();
            return true;
        }

        return false;
    }

    private static Label Word(string style)
    {
        Label label = new() { VerticalOptions = LayoutOptions.Center };
        label.SetDynamicResource(StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        return label;
    }
}
