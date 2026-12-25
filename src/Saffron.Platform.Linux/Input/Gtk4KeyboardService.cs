using Saffron.Contracts.Input;
using Saffron.Core.Input;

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

    // The keys that are down, by where they are on the keyboard: GTK 4 doesn't say that a press is a repeat.
    private readonly HashSet<uint> _held = [];

    public bool IsRepeat { get; private set; }

    public IDisposable Register(KeyChord chord, Func<bool> handler)
    {
        chord = KeyCapText.Resolve(chord, KeyCapStyle.Words);
        if (!_handlers.TryGetValue(chord, out List<Func<bool>>? handlers))
        {
            handlers = [];
            _handlers.Add(chord, handlers);
        }

        handlers.Add(handler);
        return new Registration(() => handlers.Remove(handler));
    }

    public string Describe(KeyChord chord) => Gtk4KeyMap.Describe(chord);

    /// <summary>Starts listening on <paramref name="window"/>. Call once, on the UI thread.</summary>
    public void Attach(Gtk.Window window)
    {
        Gtk.EventControllerKey controller = Gtk.EventControllerKey.New();
        controller.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        controller.OnKeyPressed += (_, args) =>
        {
            Pressed(args.Keycode);
            return Dispatch(Gtk4KeyMap.ToChord(
                args.Keyval,
                args.State.HasFlag(Gdk.ModifierType.ControlMask),
                args.State.HasFlag(Gdk.ModifierType.ShiftMask),
                args.State.HasFlag(Gdk.ModifierType.AltMask)));
        };
        controller.OnKeyReleased += (_, args) => Released(args.Keycode);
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
    }

    /// <summary>
    /// Offers the chord to its handlers, newest first, until one consumes it. Returns true when consumed.
    /// </summary>
    public bool Dispatch(KeyChord? chord)
    {
        if (chord is null || !_handlers.TryGetValue(chord, out List<Func<bool>>? handlers))
        {
            return false;
        }

        // A handler may dispose its own registration, so iterate a copy.
        return handlers.AsEnumerable().Reverse().ToArray().Any(handler => handler());
    }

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
