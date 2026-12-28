using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Shells;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Terminal;

/// <summary>
/// The view of one of the user's shells (feature 0045, stream B): its text, cursor, selection and scroll bar, with the space round them that the frame has. It knows the shell's contracts only; a platform
/// draws it and tells it what the user does (<see cref="IShellSurface"/>). To show another shell, set <see cref="Shell"/>; a view that is no longer needed is let go of with <see cref="Release"/>.
/// It never takes the keys by itself but for a press on it (AC-10a). UI thread only.
/// </summary>
public sealed class ShellTerminal : View
{
    public static readonly BindableProperty ScreensProperty = BindableProperty.Create(
        nameof(Screens), typeof(IShellScreens), typeof(ShellTerminal), null, propertyChanged: (view, _, _) => ((ShellTerminal)view).ShowShell());

    public static readonly BindableProperty ShellProperty = BindableProperty.Create(
        nameof(Shell), typeof(ShellId?), typeof(ShellTerminal), null, propertyChanged: (view, _, _) => ((ShellTerminal)view).ShowShell());

    // Each role it is drawn in, as a property of its own that follows the theme.
    private static readonly Dictionary<string, BindableProperty> Colours = ShellInk.Roles.ToDictionary(
        role => role,
        role => BindableProperty.CreateAttached(role, typeof(Color), typeof(ShellTerminal), null));

    private static readonly HashSet<string> ColourNames = [.. ShellInk.Roles];

    private readonly TimeProvider _time;
    private readonly IUiDispatcher? _ui;
    private IShellSurface? _surface;
    private ShellLook? _look;
    private bool _isLookDue;
    private double _width;
    private double _height;
    private bool _hasKeys;
    private bool _isRead;

    public ShellTerminal()
        : this(null, TimeProvider.System)
    {
    }

    internal ShellTerminal(IUiDispatcher? ui, TimeProvider time)
    {
        (_ui, _time) = (ui, time);
        foreach ((string role, BindableProperty property) in Colours)
        {
            SetDynamicResource(property, role);
        }
    }

    /// <summary>Where the shells are.</summary>
    public IShellScreens? Screens
    {
        get => (IShellScreens?)GetValue(ScreensProperty);
        set => SetValue(ScreensProperty, value);
    }

    /// <summary>The shell shown; null for none.</summary>
    public ShellId? Shell
    {
        get => (ShellId?)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    /// <summary>The shell in the view, once a platform draws it.</summary>
    internal ShellSession? Session { get; private set; }

    /// <summary>Lines of the shell are selected, as the user sees them.</summary>
    public bool HasSelection => Session?.Frame?.Selection is not null;

    /// <summary>The view is at the end of what was printed and follows it.</summary>
    public bool IsAtEnd => Session?.Frame?.IsAtEnd != false;

    /// <summary>The user is typing here.</summary>
    public bool HasKeys => _hasKeys;

    /// <summary>The view the user is typing in, wherever it is in the window; null when no shell has the keys.</summary>
    public static ShellTerminal? Typing { get; private set; }

    // The view that had the keys last. The window's going to the back takes them for a while only.
    private static ShellTerminal? _last;

    /// <summary>As <see cref="Typing"/>, but also the view that gets the keys again by itself as the window comes to the front.</summary>
    public static ShellTerminal? Holder => Typing ?? (_last is { HoldsKeys: true } last ? last : null);

    /// <summary>The user is typing here, or will be again as the window comes to the front.</summary>
    public bool HoldsKeys => _hasKeys || KeyboardFocus.IsIn(this);

    /// <summary>The stop beside it that gets the keys when Saffron has to take them from it: one that does nothing with what is typed on. Set by its page.</summary>
    public View? Aside { get; init; }

    /// <summary>Takes the keys from the shell at once, before anything more can be typed in it: for a question the user asked for, and before the view shows something else.</summary>
    public void GiveKeysAway()
    {
        if (HoldsKeys && Aside is { } aside)
        {
            KeyboardStop.Focus(aside);
        }
    }

    /// <summary>Ctrl+` (AC-10): the keys go to the composer.</summary>
    public event Action? LeaveRequested;

    /// <summary>A paste to read and answer first (AC-14); yes is <see cref="ConfirmPaste"/>, and no is nothing. Its text is the user's.</summary>
    public event Action<ShellPasteQuestion>? PasteAsked;

    /// <summary>Nothing was pasted, and why.</summary>
    public event Action<ShellPasteFailure>? PasteRefused;

    /// <summary>There is a selection, or another, or none any more; also when another shell is shown.</summary>
    public event Action? SelectionChanged;

    /// <summary>The engine's stream of the shell ended with an error. The page says that it can't be shown any more, not that it ended: its last picture stays and doesn't change again.</summary>
    public event Action<ShellId>? WatchFailed;

    /// <summary>The menu was asked for at this point of the view: Copy (with <see cref="HasSelection"/>), Paste, Select all and Send selection to thread.</summary>
    public event Action<Point>? MenuAsked;

    /// <summary>A new picture of the shell is on the screen.</summary>
    public event Action? Painted;

    /// <summary>Whether the shell gets a key, or a text an input method made; without it, every one. Told whether the end of what was printed is in view, where the prompt is.</summary>
    public Func<ShellKey, bool, bool>? Takes { get; init; }

    /// <summary>Whether a press of the pointer on the view counts; without it, every one (IS-5: the rest of a double press on "Jump to the end").</summary>
    public Func<bool>? TakesPointer { get; init; }

    /// <summary>The keys came to the view or left it.</summary>
    public event Action? KeysChanged;

    public void Copy() => Session?.Copy();

    /// <summary>From the menu.</summary>
    public void Paste() => Session?.Paste(ShellClipboard.Copied);

    /// <summary>The user said yes to <see cref="PasteAsked"/>. Nothing when the view shows another shell by now.</summary>
    /// <param name="shell">The question's own (<see cref="ShellPasteQuestion.Shell"/>).</param>
    public void ConfirmPaste(ShellId shell, string question)
    {
        if (Session is { } session && session.Shell == shell)
        {
            session.ConfirmPaste(question);
        }
    }

    public void SelectAll() => Session?.SelectAll();

    /// <summary>The selected lines as they are attached to a message (AC-18), or null when the selection is no longer the one that is seen.</summary>
    public Task<ShellSelectionText?> ReadSelectionAsync() => Session?.ReadSelectionAsync(ShellTextFor.Message) ?? Task.FromResult<ShellSelectionText?>(null);

    /// <summary>Gives the view the keys: only for a press or a key of the user's that asks for it (AC-10a).</summary>
    public bool TakeKeys() => _surface?.TakeFocus() ?? false;

    /// <summary>The view is not needed again: it stops watching the shell and lets go of what the platform made for it.</summary>
    public void Release()
    {
        Shell = null;
        Handler?.DisconnectHandler();
    }

    // ---- What the platform tells ----

    /// <summary>A platform draws the view from now on, or, with null, no longer does.</summary>
    public void Attach(IShellSurface? surface)
    {
        _surface = surface;
        bool hadKeys = surface is null && ReferenceEquals(_last, this);
        if (surface is null)
        {
            _isRead = false;
            SetHolder(false);
        }

        if (hadKeys)
        {
            _last = null;
        }

        ShowShell();
        if (hadKeys)
        {
            KeysChanged?.Invoke();
        }
    }

    public void Drawn()
    {
        if (Session?.Drawn() == true)
        {
            Painted?.Invoke();
        }
    }

    public void Sized(double width, double height)
    {
        (_width, _height) = (width, height);
        Session?.Resize(width, height);
    }

    public void SetKeys(bool here)
    {
        if (_hasKeys != here)
        {
            SetHolder(here);
            Session?.SetFocus(here);
            KeysChanged?.Invoke();
        }
    }

    private void SetHolder(bool here)
    {
        _hasKeys = here;
        Typing = here ? this : ReferenceEquals(Typing, this) ? null : Typing;
        _last = here ? this : _last;
    }

    public void Pressed(ShellKey key)
    {
        switch (ShellKeys.UseOf(key))
        {
            // These are never the shell's, so they say nothing of what the user has read there (IS-3): Ctrl+M alone would be a Return.
            case ShellKeyUse.Menu:
                MenuPressed();
                return;
            case ShellKeyUse.Saffron:
                return;
        }

        if (key.Scrolls || Gets(key))
        {
            Session?.Press(key);
        }
    }

    public void Typed(string text)
    {
        if (Gets(ShellKey.Of(text)))
        {
            Session?.Type(text);
        }
    }

    // One that is held back with the prompt out of view brings it there: the user sees what the next Return would run (IS-13).
    private bool Gets(ShellKey key)
    {
        if (Takes is null || Takes(key, IsAtEnd))
        {
            return true;
        }

        if (!IsAtEnd)
        {
            ScrollToEnd();
        }

        return false;
    }

    /// <summary>"Jump to the end".</summary>
    public void ScrollToEnd() => Session?.ScrollToEnd();

    public void PressedAt(double x, double y, ShellMouseButton button, int presses, ShellModifiers modifiers)
    {
        if (TakesPointer?.Invoke() != false)
        {
            Session?.PressAt(x, y, button, presses, modifiers);
        }
    }

    public void MovedTo(double x, double y, ShellModifiers modifiers) => Session?.MoveTo(x, y, modifiers);

    public void LetGoAt(double x, double y, ShellMouseButton button, ShellModifiers modifiers) => Session?.LetGoAt(x, y, button, modifiers);

    public void Wheeled(double lines, double x, double y, ShellModifiers modifiers) => Session?.Wheel(lines, x, y, modifiers);

    public void Dropped(string text) => Session?.Drop(text);

    /// <summary>The key that opens a menu, on a keyboard that has one: at the cursor.</summary>
    public void MenuPressed()
    {
        if (Session?.Frame is { } frame)
        {
            ShellCursor at = frame.Cursor ?? default;
            MenuAsked?.Invoke(new Point(
                Design.Metrics.Terminal.TextPadding.Left + (at.Column * ShellGrid.ColumnWidth), ShellGrid.TopIn(_height) + ShellGrid.RowTop(at.Row + 1)));
        }
    }

    /// <summary>A screen reader asked what is in the view.</summary>
    public void Read()
    {
        _isRead = true;
        Session?.Listen();
    }

    private void ShowShell()
    {
        if (Session is { } before)
        {
            Session = null;
            before.Dispose();
            _surface?.Clear();
            SelectionChanged?.Invoke();
        }

        if (Screens is not { } screens || Shell is not { } shell || _surface is not { } surface)
        {
            return;
        }

        UseLook();
        ShellSession session = Session = new(screens, shell, surface, _look, _ui ?? new MauiUiDispatcher(Dispatcher), _time);
        session.LeaveRequested += () => LeaveRequested?.Invoke();
        session.PasteAsked += question => PasteAsked?.Invoke(question);
        session.PasteRefused += failure => PasteRefused?.Invoke(failure);
        session.SelectionChanged += () => SelectionChanged?.Invoke();
        session.WatchFailed += () => WatchFailed?.Invoke(shell);
        session.MenuAsked += at => MenuAsked?.Invoke(at);
        session.Resize(_width, _height);
        session.SetFocus(_hasKeys);
        if (_isRead)
        {
            session.Listen();
        }
    }

#if DEBUG
    /// <summary>Looks for a view that was taken out for good and never let go of: GTK's side of it would stay for as long as Saffron runs. One that is only moved has another parent by then.</summary>
    protected override void OnParentChanged()
    {
        base.OnParentChanged();
        if (Parent is null && _surface is not null)
        {
            // A later turn: GTK4's backend runs a plain Dispatch from the UI thread at once, before whoever took it out could let go of it.
            if (_ui is { } ui)
            {
                ui.Post(Look);
            }
            else
            {
                Dispatcher.DispatchDelayed(TimeSpan.Zero, Look);
            }
        }

        void Look()
        {
            if (Parent is null)
            {
                _surface?.NotReleased();
            }
        }
    }
#endif

    protected override void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);

        // A theme changes all of them, one after the other.
        if (propertyName is not null && ColourNames.Contains(propertyName) && Session is not null && !_isLookDue)
        {
            _isLookDue = true;
            (_ui ?? new MauiUiDispatcher(Dispatcher)).Post(UseLook);
        }
    }

    private void UseLook()
    {
        _isLookDue = false;
        ShellLook? look = ShellLook.From(role => (Color?)GetValue(Colours[role]));
        if (look is null)
        {
            return;
        }

        _look = look;
        Screens?.UseColours(new ShellColours(look.Inks, look.Foreground, look.Background, look.Cursor));
        Session?.UseLook(look);
    }
}
