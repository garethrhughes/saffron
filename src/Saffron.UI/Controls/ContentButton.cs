using System.Windows.Input;
using Microsoft.Maui.Controls;

using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// Which button this is, for the platform's state styling (hover, pressed, focus ring). The resting look is
/// drawn by the button's own content from <c>Metrics</c> and the colour roles.
/// </summary>
public enum ButtonVariant
{
    /// <summary>The side-panel toggle in the top bar.</summary>
    TopBarToggle,

    /// <summary>The command field in the top bar: a button, not an input.</summary>
    CommandField,

    /// <summary>Minimise, maximise and close where the app draws them.</summary>
    WindowControl,

    /// <summary>A destination on the rail.</summary>
    Rail,

    /// <summary>The rail's "new thread" tile.</summary>
    RailAction,

    /// <summary>A thread row in the side panel, or a section row in Settings.</summary>
    SidePanelRow,

    /// <summary>A composer chip: a label and, when it has a menu, a chevron.</summary>
    Chip,

    /// <summary>Send, and Start thread: the 30px primary tile.</summary>
    Primary,

    /// <summary>A bordered button on the raised surface whose face is more than text: the approval card's Always allow and Deny.</summary>
    Raised,
    /// <summary>A ghost toggle in the thread header: Changes and ⋯ (frame ThreadHeader; DQ-7).</summary>
    /// <summary>A bordered toggle in the thread header with a key cap: Diff (Main.dc.html line 107).</summary>
    HeaderToggle,

    /// <summary>One of the buttons of a segmented group: This round, Whole thread (Main.dc.html lines 193 and 194).</summary>
    Segment,

    /// <summary>A row of the Changes panel's file list (Main.dc.html lines 198 to 200).</summary>
    FileRow,

    /// <summary>A file's header in the diff, which folds the file or opens it (ChangesWindow).</summary>
    DiffFileHeader,

    /// <summary>The top bar's needs-you pill: opens the thread that has waited longest (items 18, 19).</summary>
    TopBarPill,
    /// <summary>A row of a small menu drawn in the window: the thread's ⋯ menu (docs/design/Dialogs.dc.html).</summary>
    MenuRow,

    /// <summary>A button drawn as a link, its face a <see cref="LinkFace"/>: Why on the not-recorded row (DQ-101, Details).</summary>
    Link,

    /// <summary>A small bordered toggle on a block's header row: the returned block's { } JSON (DQ-100, Details).</summary>
    SmallToggle,

    /// <summary>A loop's earlier rounds folded into one bordered row, which opens (WsRounds).</summary>
    FoldRow,

    /// <summary>A card's button with no fill and no border, in title ink: the sign-off card's Stop (ThreadCards, DQ-10).</summary>
    CardGhost,

    /// <summary>A pill of the workflow strip: a step, which opens Stages at its latest execution (Main; StagesDetails).</summary>
    StripPill,

    /// <summary>A raised button with the full radius: Jump to the end, and Waiting for you (TerminalDrawer).</summary>
    RaisedPill,

    /// <summary>A row of a <see cref="Popover"/> list. One that can't be chosen dims its own words (WorkflowRows, DQ-124).</summary>
    PopoverRow,

    /// <summary>A command's tool row, its line and tail: pressed, it opens the command's output under it (feature 0022, AC-3).</summary>
    CommandRow,

    /// <summary>A small button in the primary fill: Send selection to thread (WsTerminal).</summary>
    SmallPrimary,

    /// <summary>A working switch, its face a <c>SwitchFace</c>: the Commit panel's Push the branch (feature 0035, AC-9; WsDone).</summary>
    Switch,
}

/// <summary>
/// A button whose face is MAUI content: an icon, a label with a key cap, a label with a chevron. MAUI's
/// stock <see cref="Button"/> is text plus an image, so it cannot draw most buttons in the frames. Each head
/// maps this type to a native button (on Linux a <c>Gtk.Button</c>), which keeps keyboard focus, Tab order,
/// Space and Enter activation and the accessible role. Set <c>SemanticProperties.Description</c> on every
/// button that has no text: it becomes the accessible name.
/// </summary>
public sealed class ContentButton : ContentView
{
    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(ContentButton));

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(ContentButton));

    public static readonly BindableProperty DeleteCommandProperty =
        BindableProperty.Create(nameof(DeleteCommand), typeof(ICommand), typeof(ContentButton));

    public static readonly BindableProperty VariantProperty =
        BindableProperty.Create(nameof(Variant), typeof(ButtonVariant), typeof(ContentButton), ButtonVariant.Rail);

    public static readonly BindableProperty PointerStateProperty = BindableProperty.Create(
        nameof(PointerState), typeof(ButtonPointerState), typeof(ContentButton), ButtonPointerState.Rest,
        propertyChanged: (button, _, _) => ((ContentButton)button).ApplyFill());

    public ContentButton()
    {
        if (ActivatesOnTap)
        {
            TapGestureRecognizer tap = new();
            tap.Tapped += (_, _) => Activate();
            GestureRecognizers.Add(tap);
        }
    }

    /// <summary>Raised when the button is clicked or activated from the keyboard.</summary>
    public event EventHandler? Clicked;

    /// <summary>Space or Enter was pressed on the button, or an assistive technology activated it. The click comes a moment later, where the platform waits.</summary>
    public event EventHandler? KeyboardPressBegan;

    /// <summary>A key press, or an assistive technology's, did nothing: <see cref="AcceptsKeyPress"/> said so.</summary>
    public event EventHandler? KeyboardPressRefused;

    /// <summary>Called by the platform's native button, before <see cref="ActivateFromKeyboard"/>.</summary>
    public void BeginKeyboardPress()
    {
        _keyCounts = AcceptsKeyPress?.Invoke();
        KeyboardPressBegan?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Asked as Space or Enter goes down on the button; false ignores the press (feature 0044: a key held, or typed ahead, for what was there before).
    /// Null accepts every one.
    /// </summary>
    public Func<bool>? AcceptsKeyPress { get; set; }

    // What was settled as the key went down; null when that wasn't told, or the press has ended.
    private bool? _keyCounts;

    /// <summary>
    /// For a head that has no native button handler for this type yet (Windows and Mac Catalyst, until their
    /// fidelity pass): a tap on the content activates the button. Set once at startup, before any page is
    /// built. Such a head has no keyboard activation: that is what its native handler will add.
    /// </summary>
    public static bool ActivatesOnTap { get; set; }

    /// <summary>A screen reader is told that this is a link: a reply's (feature 0041, AC-14). Read once, as the native button is made.</summary>
    public bool IsLink { get; init; }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public ButtonVariant Variant
    {
        get => (ButtonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    /// <summary>
    /// Hovered or pressed, as the platform's native button reports it. A variant whose content draws its own fill
    /// (filled, raised, the New thread tile) takes the state's fill on its content (<see cref="ButtonStates.FillKeyOf"/>);
    /// any other variant's states are painted by the native button under its transparent content.
    /// </summary>
    public ButtonPointerState PointerState
    {
        get => (ButtonPointerState)GetValue(PointerStateProperty);
        set => SetValue(PointerStateProperty, value);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Content) || propertyName == nameof(Variant))
        {
            ApplyFill();
        }
    }

    private void ApplyFill()
    {
        if (Content is VisualElement face && ButtonStates.FillKeyOf(Variant, PointerState) is { } key)
        {
            face.SetDynamicResource(BackgroundColorProperty, key);
        }
    }

    /// <summary>
    /// What the Delete key does while this button has keyboard focus: a side-panel thread row deletes its thread, after
    /// asking (DQ-23). Null: the key is left to whatever else wants it.
    /// </summary>
    public ICommand? DeleteCommand
    {
        get => (ICommand?)GetValue(DeleteCommandProperty);
        set => SetValue(DeleteCommandProperty, value);
    }

    public static readonly BindableProperty KeyboardFocusVisibleProperty =
        BindableProperty.Create(nameof(KeyboardFocusVisible), typeof(bool), typeof(ContentButton), false);

    /// <summary>
    /// Keyboard focus is on this button and shown, as the platform reports it (GTK's focus-visible: reached with the
    /// keyboard, not a click). Its tooltip shows at once then (DQ-92).
    /// </summary>
    public bool KeyboardFocusVisible
    {
        get => (bool)GetValue(KeyboardFocusVisibleProperty);
        set => SetValue(KeyboardFocusVisibleProperty, value);
    }

    /// <summary>The button that has keyboard focus, as the platform last said; null when none of them has it.</summary>
    private static ContentButton? _keyboardFocused;

    /// <summary>The button that has keyboard focus, as the platform last said; null when none has it.</summary>
    public static ContentButton? KeyboardFocused => _keyboardFocused;

    /// <summary>Called by the platform when keyboard focus enters or leaves this button's native widget. UI thread only.</summary>
    /// <param name="byUser">False when no key or pointer press of the user's brought it: Saffron, or GTK where what had it went away.</param>
    public void SetKeyboardFocus(bool focused, bool byUser = true)
    {
        if (focused)
        {
            _keyboardFocused = this;
            if (!byUser)
            {
                FocusGiven?.Invoke();
            }
        }
        else if (ReferenceEquals(_keyboardFocused, this))
        {
            _keyboardFocused = null;
        }
    }

    /// <summary>The keyboard came to the button, and not because the user moved it there: a card's guard starts again, as a key may have been typed ahead (feature 0044).</summary>
    public Action? FocusGiven { get; set; }

    /// <summary>
    /// Offers the Delete key to the button that has keyboard focus. Returns true when its <see cref="DeleteCommand"/>
    /// ran, so nothing else must act on the key. The head calls this for every Delete pressed in the window.
    /// </summary>
    public static bool OfferDelete()
    {
        if (_keyboardFocused is not { IsVisible: true, IsEnabled: true, DeleteCommand: { } command } button || !command.CanExecute(button.CommandParameter))
        {
            return false;
        }

        command.Execute(button.CommandParameter);
        return true;
    }

    /// <summary>
    /// Asked before a pointer press activates the button; false ignores the press (feature 0027, infosec L-1: a card that
    /// just moved under the pointer). Null accepts every press. Keyboard activation asks <see cref="AcceptsKeyPress"/>.
    /// </summary>
    public Func<bool>? AcceptsPointerPress { get; set; }

    // What was settled as the pointer went down; null when that wasn't told, or the press has ended.
    private bool? _pressCounts;

    /// <summary>
    /// Called by the platform's native button as a pointer goes down on it, before <see cref="Activate"/>: a press that began too early doesn't count, however long it
    /// is held (infosec L-2 over the links).
    /// </summary>
    public void BeginPointerPress() => _pressCounts = AcceptsPointerPress?.Invoke();

    /// <summary>What a click does. Called by the platform's native button for a pointer press.</summary>
    public void Activate()
    {
        // Asked again as it ends: something else can have come under the pointer meanwhile.
        bool began = _pressCounts != false;
        _pressCounts = null;
        if (began && AcceptsPointerPress?.Invoke() != false)
        {
            Run();
        }
    }

    /// <summary>Space or Enter on the focused button, or an assistive technology's activate action.</summary>
    public void ActivateFromKeyboard()
    {
        bool counts = _keyCounts ?? AcceptsKeyPress?.Invoke() ?? true;
        _keyCounts = null;
        if (counts)
        {
            Run();
        }
        else
        {
            KeyboardPressRefused?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Run()
    {
        if (!IsEnabled)
        {
            return;
        }

        Clicked?.Invoke(this, EventArgs.Empty);
        if (Command?.CanExecute(CommandParameter) == true)
        {
            Command.Execute(CommandParameter);
        }
    }
}
