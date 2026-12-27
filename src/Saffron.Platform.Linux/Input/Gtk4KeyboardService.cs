using Saffron.Contracts.Input;
using Saffron.Core.Input;
using Saffron.Platform.Linux.Terminal;

namespace Saffron.Platform.Linux.Input;

/// <summary>
/// Backend gaps 18 and 19: <c>Editor</c> and <c>Entry</c> raise no key events and <c>Completed</c> never
/// fires, and MAUI has no cross-platform key API. A capture-phase GTK key controller on the window sees every
/// key before the focused widget, with modifiers, and can swallow it (so plain Enter can send while
/// Shift+Enter inserts a newline). Stays as the Linux implementation of <see cref="IKeyboardService"/> even
/// after the backend gaps close.
/// </summary>
public sealed class Gtk4KeyboardService : IKeyboardService
{
    private readonly Dictionary<KeyChord, List<Func<bool>>> _handlers = [];
    private readonly Dictionary<KeyChord, List<Func<bool>>> _first = [];
    private readonly List<Action> _shiftUp = [];

    // The keys that are down, by where they are on the keyboard: GTK 4 doesn't say that a press is a repeat.
    private readonly HashSet<uint> _held = [];

    private readonly PressClock _clock = new(static () => GLib.Functions.GetMonotonicTime() / 1000);
    private readonly PaintedFrames _frames = new();
    private bool _isHandling;
    private bool _mayScroll;
    private bool _isPointerDown;

    /// <summary>
    /// The user is scrolling at this moment: a wheel, a touch, or a pointer pressed, or moved while it is held (a scroll bar), is what is being handled. GTK moves the view in that same
    /// turn; a layout or Saffron moves it in another.
    /// </summary>
    public bool IsScrolling => _isHandling && _mayScroll;

    /// <summary>What was handled last moves the focus: Tab, an arrow, or a pointer going down.</summary>
    internal bool IsFocusMove { get; private set; }

    /// <summary>
    /// The user is moving the keyboard at this moment: Tab or an arrow, or a pointer that has just gone down, is what is being handled. GTK says that a widget got the
    /// focus in that same turn; at any other time it was Saffron's doing, or what had it went away.
    /// </summary>
    public bool IsMovingFocus => _isHandling && IsFocusMove;

    public bool IsRepeat { get; private set; }

    /// <summary>
    /// Which chords are still the window's while a terminal has the keys (feature 0045, AC-10); every other goes to the program in it, though something of the window's listens for it.
    /// Set by the head; without it all are the window's.
    /// </summary>
    public Func<KeyChord, bool>? IsWindowsInTerminal { get; set; }

    public TimeSpan PressAge => _clock.Age;

    public void AfterPaint(Action painted) => _frames.After(painted);

    public IDisposable Register(KeyChord chord, Func<bool> handler) => Register(_handlers, chord, handler);

    public IDisposable RegisterFirst(KeyChord chord, Func<bool> handler) => Register(_first, chord, handler);

    public void WhenShiftIsUp(Action released) => _shiftUp.Add(released);

    private static Registration Register(Dictionary<KeyChord, List<Func<bool>>> all, KeyChord chord, Func<bool> handler)
    {
        chord = KeyCapText.Resolve(chord, KeyCapStyle.Words);
        if (!all.TryGetValue(chord, out List<Func<bool>>? handlers))
        {
            handlers = [];
            all.Add(chord, handlers);
        }

        handlers.Add(handler);
        return new Registration(() => handlers.Remove(handler));
    }

    public string Describe(KeyChord chord) => Gtk4KeyMap.Describe(chord);

    /// <summary>Starts listening on <paramref name="window"/>. Call once, on the UI thread.</summary>
    public void Attach(Gtk.Window window)
    {
        _frames.Follow(window);

        // Before every other controller, and it claims nothing: when each event was made, for as long as it is handled.
        Gtk.EventControllerLegacy events = Gtk.EventControllerLegacy.New();
        events.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        events.OnEvent += (_, _) =>
        {
            Handling(events.GetCurrentEventTime());
            Handled(events.GetCurrentEvent()?.GetEventType());
            return false;
        };
        window.AddController(events);

        Gtk.EventControllerKey controller = Gtk.EventControllerKey.New();
        controller.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        controller.OnKeyPressed += (_, args) =>
        {
            Handling(controller.GetCurrentEventTime());
            Pressed(args.Keycode);
            HandledKey(args.Keyval);
            KeyChord? chord = Gtk4KeyMap.ToChord(
                args.Keyval,
                args.State.HasFlag(Gdk.ModifierType.ControlMask),
                args.State.HasFlag(Gdk.ModifierType.ShiftMask),
                args.State.HasFlag(Gdk.ModifierType.AltMask));
            return DispatchFrom(chord, TerminalArea.IsTerminal(window.GetFocus()));
        };
        controller.OnKeyReleased += (_, args) =>
        {
            Released(args.Keycode);
            if (args.Keyval is Gdk.Constants.KEY_Shift_L or Gdk.Constants.KEY_Shift_R)
            {
                ShiftIsUp();
            }
        };
        window.AddController(controller);

        // A key let go of in another window is never told of here: it must not look held at its next press.
        window.OnNotify += (_, args) =>
        {
            if (args.Pspec.GetName() == Gtk.Window.IsActivePropertyDefinition.UnmanagedName && !window.GetIsActive())
            {
                ReleasedAll();
            }
        };
    }

    /// <summary>From here until the main loop's next turn, which nothing goes before: GTK handles an event in one turn, and what an assistive technology asks for comes in another.</summary>
    internal void Handling(uint eventTime)
    {
        _clock.Handling(eventTime);
        if (_isHandling)
        {
            return;
        }

        _isHandling = true;
        GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_HIGH, () =>
        {
            _isHandling = false;
            _clock.Handled();
            return false;
        });
    }

    // A key press is told of here too, after its own controller was: that one says what the key does.
    internal void Handled(Gdk.EventType? type)
    {
        IsFocusMove = type is Gdk.EventType.ButtonPress or Gdk.EventType.TouchBegin || (type is Gdk.EventType.KeyPress && IsFocusMove);
        _isPointerDown = type is Gdk.EventType.ButtonPress || (_isPointerDown && type is not Gdk.EventType.ButtonRelease);

        // A pointer that only passes over scrolls nothing, and what is laid out in the same turn is not the user's.
        _mayScroll = type is Gdk.EventType.Scroll or Gdk.EventType.ButtonPress or Gdk.EventType.TouchBegin or Gdk.EventType.TouchUpdate
            || (type is Gdk.EventType.MotionNotify && _isPointerDown);
    }

    internal void HandledKey(uint keyval) => IsFocusMove = MovesFocus(keyval);

    /// <summary>The keys GTK moves the focus with.</summary>
    internal static bool MovesFocus(uint keyval) => keyval is
        Gdk.Constants.KEY_Tab or Gdk.Constants.KEY_KP_Tab or Gdk.Constants.KEY_ISO_Left_Tab
        or Gdk.Constants.KEY_Up or Gdk.Constants.KEY_Down or Gdk.Constants.KEY_Left or Gdk.Constants.KEY_Right
        or Gdk.Constants.KEY_KP_Up or Gdk.Constants.KEY_KP_Down or Gdk.Constants.KEY_KP_Left or Gdk.Constants.KEY_KP_Right;

    /// <summary>A key went down, or is held and came again.</summary>
    internal void Pressed(uint keycode) => IsRepeat = !_held.Add(keycode);

    internal void Released(uint keycode)
    {
        _held.Remove(keycode);
        IsRepeat = false;
    }

    internal void ReleasedAll()
    {
        _held.Clear();
        IsRepeat = false;
        ShiftIsUp();
    }

    internal void ShiftIsUp()
    {
        Action[] waiting = [.. _shiftUp];
        _shiftUp.Clear();
        foreach (Action released in waiting)
        {
            released();
        }
    }

    /// <summary>
    /// Offers the chord to its handlers, those registered to be first before the others and the newest first, until one consumes it. Returns true when consumed.
    /// </summary>
    public bool Dispatch(KeyChord? chord) => chord is not null && (Offer(_first, chord) || Offer(_handlers, chord));

    // A handler may dispose its own registration, so iterate a copy.
    private static bool Offer(Dictionary<KeyChord, List<Func<bool>>> all, KeyChord chord) =>
        all.TryGetValue(chord, out List<Func<bool>>? handlers) && handlers.AsEnumerable().Reverse().ToArray().Any(handler => handler());

    /// <summary>Offers a chord that was pressed with the keys in a terminal, or not.</summary>
    internal bool DispatchFrom(KeyChord? chord, bool isInTerminal) => !(isInTerminal && chord is not null && IsWindowsInTerminal?.Invoke(chord) == false) && Dispatch(chord);

    private sealed class Registration(Action remove) : IDisposable
    {
        private Action? _remove = remove;

        public void Dispose()
        {
            _remove?.Invoke();
            _remove = null;
        }
    }
}
