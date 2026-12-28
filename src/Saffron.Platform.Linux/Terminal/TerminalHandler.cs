using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Saffron.Contracts.Shells;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Windowing;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>
/// The user's shell as a GTK widget (feature 0045, stream B): <see cref="TerminalArea"/> with what the user does to it. Everything it connects is let go of when the handler is disconnected.
/// </summary>
public sealed class TerminalHandler<TView> : GtkViewHandler<TView, Gtk.DrawingArea>, ITerminalWidget, ITerminalAreaOwner
    where TView : View
{
    private const int WheelLines = 3;
    private const uint FirstNotAscii = 0x80;

    private readonly TerminalAdapter<TView> _adapter;
    private readonly TerminalTyping _typing = new();
    private readonly SpokenText _spoken = new();

    // Made with the widget and let go of with it.
    private ITerminalClient? _client;
    private Gtk4KeyboardService? _keyboard;
    private Gtk.IMMulticontext? _method;
    private Gtk.EventControllerKey? _keys;
    private Gtk.EventControllerFocus? _focus;
    private Gtk.GestureClick? _clicks;
    private Gtk.EventControllerMotion? _motion;
    private Gtk.EventControllerScroll? _wheel;
    private Gtk.DropTarget? _drop;

    // From the widget's being on a display until it isn't.
    private TerminalPainter? _painter;
    private Gdk.FrameClock? _clock;

    private TerminalPicture? _picture;
    private readonly PaintedPicture _painted = new();
    private bool _hasFailed;
    private bool _isRead;
    private ILogger? _logger;
    private uint _button;
    private (double X, double Y) _pointer;

    // The cursor's blinking: the timer's GLib source, whether it is seen, and for how long nothing happened.
    private uint _blink;
    private bool _showsCursor = true;
    private int _blinked;

    public TerminalHandler(TerminalAdapter<TView> adapter)
        : base(CreateMapper())
    {
        _adapter = adapter;
    }

    /// <summary>How many rows were drawn anew since the widget was shown: for the bench.</summary>
    public int RowsMade => _painter?.RowsMade ?? 0;

    /// <summary>It has the size it is given, and asks for none.</summary>
    public override Size GetDesiredSize(double widthConstraint, double heightConstraint) => Size.Zero;

    /// <summary>On a whole pixel, as a text field is: under parts of one, GTK leaves the lowest pixel of a cursor or a selection behind (gap 31).</summary>
    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        TextFieldRepaintsTooLittle.Place(VirtualView);
    }

    protected override Gtk.DrawingArea CreatePlatformView()
    {
        Gtk.DrawingArea area = TerminalArea.New(this);

        // Only while the user is in it, or asks for it: GTK gives the focus of what goes away (a dialog, a button hidden) to the nearest widget that takes one, and what is typed on would go to the
        // shell (feature 0045, AC-10a).
        area.SetFocusable(false);
        area.SetCursorFromName("text");
        return area;
    }

    protected override void ConnectHandler(Gtk.DrawingArea platformView)
    {
        base.ConnectHandler(platformView);
        _keyboard = MauiContext?.Services.GetService(typeof(Gtk4KeyboardService)) as Gtk4KeyboardService;
        _logger = (MauiContext?.Services.GetService(typeof(ILoggerFactory)) as ILoggerFactory)?.CreateLogger(typeof(TerminalArea));
        platformView.OnRealize += OnRealize;
        platformView.OnUnrealize += OnUnrealize;
        platformView.OnResize += OnResize;

        _method = Gtk.IMMulticontext.New();
        _method.InputPurpose = Gtk.InputPurpose.Terminal;

        // Learns nothing from what is typed, which can be a password.
        _method.InputHints = Gtk.InputHints.Private | Gtk.InputHints.NoSpellcheck;
        _method.OnCommit += OnCommit;
        _method.OnPreeditChanged += OnPreEditChanged;

        _keys = Gtk.EventControllerKey.New();
        _keys.OnKeyPressed += OnKeyPressed;
        _keys.OnKeyReleased += OnKeyReleased;
        platformView.AddController(_keys);

        _focus = Gtk.EventControllerFocus.New();
        _focus.OnEnter += OnFocusEnter;
        _focus.OnLeave += OnFocusLeave;
        platformView.AddController(_focus);

        _clicks = Gtk.GestureClick.New();
        _clicks.SetButton(0);
        _clicks.OnPressed += OnPressed;
        _clicks.OnReleased += OnReleased;
        _clicks.OnCancel += OnCancelled;
        platformView.AddController(_clicks);

        _motion = Gtk.EventControllerMotion.New();
        _motion.OnMotion += OnMotion;
        platformView.AddController(_motion);

        _wheel = Gtk.EventControllerScroll.New(Gtk.EventControllerScrollFlags.Vertical);
        _wheel.OnScroll += OnScroll;
        platformView.AddController(_wheel);

        // Text only: a file let go of here has no path the shell could be given safely.
        _drop = Gtk.DropTarget.New(GObject.Type.String, Gdk.DragAction.Copy);
        _drop.OnDrop += OnDrop;
        platformView.AddController(_drop);

        _client = _adapter.ClientOf(VirtualView!);
        _client.Attach(this);
    }

    protected override void DisconnectHandler(Gtk.DrawingArea platformView)
    {
        // First: nothing the rest does is the user's.
        ITerminalClient? client = _client;
        _client = null;
        client?.Attach(null);

        platformView.OnRealize -= OnRealize;
        platformView.OnUnrealize -= OnUnrealize;
        platformView.OnResize -= OnResize;
        LeaveDisplay();
        if (_method is { } method)
        {
            method.OnCommit -= OnCommit;
            method.OnPreeditChanged -= OnPreEditChanged;
            method.SetClientWidget(null!);
            _method = null;
        }

        if (_keys is { } keys)
        {
            keys.OnKeyPressed -= OnKeyPressed;
            keys.OnKeyReleased -= OnKeyReleased;
            platformView.RemoveController(keys);
            _keys = null;
        }

        if (_focus is { } focus)
        {
            focus.OnEnter -= OnFocusEnter;
            focus.OnLeave -= OnFocusLeave;
            platformView.RemoveController(focus);
            _focus = null;
        }

        if (_clicks is { } clicks)
        {
            clicks.OnPressed -= OnPressed;
            clicks.OnReleased -= OnReleased;
            clicks.OnCancel -= OnCancelled;
            platformView.RemoveController(clicks);
            _clicks = null;
        }

        if (_motion is { } motion)
        {
            motion.OnMotion -= OnMotion;
            platformView.RemoveController(motion);
            _motion = null;
        }

        if (_wheel is { } wheel)
        {
            wheel.OnScroll -= OnScroll;
            platformView.RemoveController(wheel);
            _wheel = null;
        }

        if (_drop is { } drop)
        {
            drop.OnDrop -= OnDrop;
            platformView.RemoveController(drop);
            _drop = null;
        }

        TerminalArea.Forget(platformView);
        _picture = null;
        _keyboard = null;
        base.DisconnectHandler(platformView);
    }

    private static PropertyMapper<TView, TerminalHandler<TView>> CreateMapper() => new(ViewMapper)
    {
        [SemanticProperties.DescriptionProperty.PropertyName] = MapAccessibleName,

        // Never the backend's reset of a cleared hint: it crashes the AT-SPI bridge.
        [nameof(IView.Semantics)] = (handler, view) => AccessibleTextResetCrashes.Map(handler, view),
        [nameof(IToolTipElement.ToolTip)] = (handler, view) => AccessibleTextResetCrashes.MapTooltip(handler, view),
    };

    private static void MapAccessibleName(TerminalHandler<TView> handler, TView view)
    {
        if (SemanticProperties.GetDescription(view) is { Length: > 0 } name)
        {
            Gtk4Accessibility.SetLabel(handler.PlatformView, name);
        }
    }

    // ---- What it shows ----

    void ITerminalWidget.Show(TerminalPicture picture)
    {
        ShellCursor? before = _picture?.Frame.Cursor;
        _picture = picture;
        if (picture.Frame.Cursor != before)
        {
            RestartBlink();
            PlaceMethod();
        }

        PlatformView.QueueDraw();
    }

    void ITerminalWidget.Clear()
    {
        _typing.Forget(() => _method?.Reset());
        _picture = null;
        _painted.Forget();
        _painter?.Forget();
        StopBlink();
        _spoken.Update(new ShellSpoken(string.Empty, 0), edit => TerminalArea.Tell(PlatformView, edit));
        PlatformView.QueueDraw();
    }

    void ITerminalAreaOwner.Snapshot(nint snapshot)
    {
        if (_painter is not { } painter || _picture is not { } picture)
        {
            return;
        }

        _painted.Draw(
            () => painter.Draw(snapshot, picture, new TerminalOverlay(_showsCursor, _typing.HasKeys, _typing.PreEdit), PlatformView.GetWidth(), PlatformView.GetHeight()),
            Failed);
    }

    // Once: what throws in one frame throws in the next.
    private void Failed(string type)
    {
        if (!_hasFailed && _logger is { } logger)
        {
            _hasFailed = true;
            TerminalLog.DrawingFailed(logger, type);
        }
    }

    void ITerminalWidget.WatchFailed(string type)
    {
        if (_logger is { } logger)
        {
            TerminalLog.WatchFailed(logger, type);
        }
    }

    void ITerminalWidget.NotReleased()
    {
        if (_logger is { } logger)
        {
            TerminalLog.NotReleased(logger);
        }
    }

    private void OnAfterPaint(Gdk.FrameClock sender, EventArgs args)
    {
        switch (_painted.Take())
        {
            case AfterPaint.Drawn:
                _client?.Drawn();
                break;
            case AfterPaint.Again:
                PlatformView.QueueDraw();
                break;
            default:
                break;
        }
    }

    private void OnRealize(Gtk.Widget sender, EventArgs args)
    {
        LeaveDisplay();
        _painter = new TerminalPainter(_adapter.Metrics, PlatformView.GetPangoContext().Handle.DangerousGetHandle(), TimeProvider.System, Failed);
        _clock = PlatformView.GetFrameClock();
        if (_clock is { } clock)
        {
            clock.OnAfterPaint += OnAfterPaint;
        }

        _method?.SetClientWidget(PlatformView);
    }

    private void OnUnrealize(Gtk.Widget sender, EventArgs args)
    {
        _method?.SetClientWidget(null!);
        LeaveDisplay();
    }

    private void LeaveDisplay()
    {
        StopBlink();
        if (_clock is { } clock)
        {
            clock.OnAfterPaint -= OnAfterPaint;
            _clock = null;
        }

        _painter?.Release();
        _painter = null;
        _painted.Forget();
    }

    private void OnResize(Gtk.DrawingArea sender, Gtk.DrawingArea.ResizeSignalArgs args) => _client?.Sized(args.Width, args.Height);

    // ---- The cursor's blinking, as the system has it ----

    private void RestartBlink()
    {
        StopBlink();
        if (!_typing.HasKeys || _picture?.Frame.Cursor is not { Blinks: true } || Gtk.Settings.GetDefault() is not { GtkCursorBlink: true } settings)
        {
            return;
        }

        const int least = 200, milliseconds = 1000;
        int half = Math.Max(least, settings.GtkCursorBlinkTime) / 2, most = Math.Max(1, settings.GtkCursorBlinkTimeout) * milliseconds / half;
        _blinked = 0;
        _blink = GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, (uint)half, () =>
        {
            _blinked++;
            _showsCursor = !_showsCursor || _blinked >= most;
            PlatformView.QueueDraw();
            if (_blinked < most)
            {
                return true;
            }

            _blink = 0;
            return false;
        });
    }

    private void StopBlink()
    {
        _showsCursor = true;
        if (_blink != 0)
        {
            TerminalCalls.StopTimer(_blink);
            _blink = 0;
        }
    }

    // ---- Keys ----

    bool ITerminalWidget.TakeFocus()
    {
        PlatformView.SetFocusable(true);
        bool taken = PlatformView.GrabFocus();
        if (!taken)
        {
            PlatformView.SetFocusable(false);
        }

        return taken;
    }

    private void OnFocusEnter(Gtk.EventControllerFocus sender, EventArgs args)
    {
        // The window is active again, and the user was here: GTK kept the place.
        PlatformView.SetFocusable(true);
        _typing.Enter();
        _method?.FocusIn();
        PlaceMethod();
        Focused();
    }

    private void OnFocusLeave(Gtk.EventControllerFocus sender, EventArgs args)
    {
        PlatformView.SetFocusable(false);
        _typing.Leave(() =>
        {
            _method?.FocusOut();
            _method?.Reset();
        });
        Focused();
    }

    private void Focused()
    {
        RestartBlink();
        PlatformView.QueueDraw();
        _client?.SetKeys(_typing.HasKeys);
    }

    private bool OnKeyPressed(Gtk.EventControllerKey sender, Gtk.EventControllerKey.KeyPressedSignalArgs args)
    {
        if (TerminalKeyMap.IsModifier(args.Keyval))
        {
            _method?.FilterKeypress(sender.GetCurrentEvent()!);
            return false;
        }

        // The desktop's own.
        if ((args.State & (Gdk.ModifierType.SuperMask | Gdk.ModifierType.MetaMask | Gdk.ModifierType.HyperMask)) != 0)
        {
            return false;
        }

        if (!_typing.IsOurs(args.Keycode, _keyboard?.IsRepeat ?? false))
        {
            return true;
        }

        RestartBlink();
        ShellModifiers modifiers = ModifiersOf(args.State);
        if (TerminalKeyMap.IsWayOut(args.Keyval, Gdk.Functions.KeyvalToUnicode(args.Keyval), args.Keycode, modifiers))
        {
            _client?.Pressed(ShellKey.Of("`", ShellModifiers.Control));
            return true;
        }

        ShellKey? key = KeyOf(args.Keyval, args.Keycode, modifiers);

        // Ctrl+Shift and a letter is Saffron's: an input method has uses of its own for some.
        if (key is { Name: ShellKeyName.Character, Modifiers: ShellModifiers.Control | ShellModifiers.Shift } saffrons && char.IsLetter(saffrons.Text, 0))
        {
            _client?.Pressed(saffrons);
            return true;
        }

        bool wasComposing = _typing.PreEdit.Length > 0;
        (bool isMethods, string? made) = _typing.Filter(() => _method?.FilterKeypress(sender.GetCurrentEvent()!) ?? false);
        if (made is { } typed)
        {
            // Most often the key's own character: then it is the key, which some programs are told more of.
            if (!wasComposing && key is { } own && typed == CharacterOf(args.Keyval))
            {
                _client?.Pressed(own);
            }
            else
            {
                _client?.Typed(typed);
            }

            return true;
        }

        if (isMethods)
        {
            return true;
        }

        if (args.Keyval == TerminalKeyMap.Menu)
        {
            _client?.MenuPressed();
            return true;
        }

        if (key is not { } pressed)
        {
            return false;
        }

        _client?.Pressed(pressed);
        return true;
    }

    private void OnKeyReleased(Gtk.EventControllerKey sender, Gtk.EventControllerKey.KeyReleasedSignalArgs args)
    {
        // An input method hears nothing of a key that was pressed elsewhere: what it made of the Escape that closed the menu would be typed here (feature 0047, H-S14).
        if ((_typing.Released(args.Keycode) || TerminalKeyMap.IsModifier(args.Keyval)) && sender.GetCurrentEvent() is { } released)
        {
            _method?.FilterKeypress(released);
        }
    }

    private void OnCommit(Gtk.IMContext sender, Gtk.IMContext.CommitSignalArgs args)
    {
        if (_typing.Commit(args.Str) is { } late)
        {
            // An input method that answers later.
            _client?.Typed(late);
        }
    }

    private void OnPreEditChanged(Gtk.IMContext sender, EventArgs args)
    {
        sender.GetPreeditString(out string text, out Pango.AttrList attributes, out _);
        attributes.Dispose();
        _typing.Compose(text);
        PlatformView.QueueDraw();
    }

    /// <summary>An input method's window comes beside the cursor.</summary>
    private void PlaceMethod()
    {
        if (_method is { } method && _painter is { } painter && _picture is { Frame.Cursor: { } cursor } picture)
        {
            Rect at = painter.CursorIn(cursor, picture.Top);
            using Gdk.Rectangle rectangle = new() { X = (int)at.X, Y = (int)at.Y, Width = (int)at.Width, Height = (int)at.Height };
            method.SetCursorLocation(rectangle);
        }
    }

    private ShellKey? KeyOf(uint keyValue, uint keycode, ShellModifiers modifiers)
    {
        if (modifiers.HasFlag(ShellModifiers.Control) && Gdk.Functions.KeyvalToUnicode(keyValue) >= FirstNotAscii && TerminalCalls.LatinOf(PlatformView.GetDisplay(), keycode, modifiers.HasFlag(ShellModifiers.Shift)) is { } latin)
        {
            // Ctrl+C is Ctrl+C where the key types another alphabet's letter.
            keyValue = latin;
        }

        return TerminalKeyMap.KeyOf(
            keyValue, Gdk.Functions.KeyvalToUnicode(keyValue), modifiers.HasFlag(ShellModifiers.Shift), modifiers.HasFlag(ShellModifiers.Alt), modifiers.HasFlag(ShellModifiers.Control));
    }

    private static string CharacterOf(uint keyValue) =>
        Gdk.Functions.KeyvalToUnicode(keyValue) is var character && character != 0 && System.Text.Rune.IsValid(character) ? new System.Text.Rune(character).ToString() : string.Empty;

    private static ShellModifiers ModifiersOf(Gdk.ModifierType state) =>
        (state.HasFlag(Gdk.ModifierType.ShiftMask) ? ShellModifiers.Shift : 0) | (state.HasFlag(Gdk.ModifierType.AltMask) ? ShellModifiers.Alt : 0)
        | (state.HasFlag(Gdk.ModifierType.ControlMask) ? ShellModifiers.Control : 0);

    // ---- The mouse ----

    private void OnPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
    {
        _button = sender.GetCurrentButton();
        _pointer = (args.X, args.Y);
        sender.SetState(Gtk.EventSequenceState.Claimed);
        ShellModifiers modifiers = ModifiersOf(sender.GetCurrentEventState());
        if (ButtonOf(_button) is var button and not ShellMouseButton.None
            && (button != ShellMouseButton.Middle || TerminalKeyMap.IsMiddleOurs(_picture?.Frame.Mouse ?? ShellMouseReports.None, modifiers, Gtk.Settings.GetDefault() is not { GtkEnablePrimaryPaste: false })))
        {
            _client?.PressedAt(args.X, args.Y, button, args.NPress, modifiers);
        }
    }

    private void OnReleased(Gtk.GestureClick sender, Gtk.GestureClick.ReleasedSignalArgs args) => LetGo(args.X, args.Y, ModifiersOf(sender.GetCurrentEventState()));

    private void OnCancelled(Gtk.Gesture sender, Gtk.Gesture.CancelSignalArgs args) => LetGo(_pointer.X, _pointer.Y, ShellModifiers.None);

    private void LetGo(double x, double y, ShellModifiers modifiers)
    {
        if (ButtonOf(_button) is var button and not ShellMouseButton.None)
        {
            _button = 0;
            _client?.LetGoAt(x, y, button, modifiers);
        }
    }

    private void OnMotion(Gtk.EventControllerMotion sender, Gtk.EventControllerMotion.MotionSignalArgs args)
    {
        // GTK tells of a pointer that didn't move when what is under it is drawn anew.
        if ((args.X, args.Y) != _pointer)
        {
            _pointer = (args.X, args.Y);
            _client?.MovedTo(args.X, args.Y, ModifiersOf(sender.GetCurrentEventState()));
        }
    }

    private bool OnScroll(Gtk.EventControllerScroll sender, Gtk.EventControllerScroll.ScrollSignalArgs args)
    {
        double lines = sender.GetUnit() == Gdk.ScrollUnit.Wheel ? args.Dy * WheelLines : args.Dy / _adapter.Metrics.LineHeight;
        _client?.Wheeled(lines, _pointer.X, _pointer.Y, ModifiersOf(sender.GetCurrentEventState()));
        return true;
    }

    private static ShellMouseButton ButtonOf(uint button) => button switch
    {
        1 => ShellMouseButton.Left,
        2 => ShellMouseButton.Middle,
        3 => ShellMouseButton.Right,
        _ => ShellMouseButton.None,
    };

    private bool OnDrop(Gtk.DropTarget sender, Gtk.DropTarget.DropSignalArgs args)
    {
        if (args.Value.GetString() is not { Length: > 0 } text)
        {
            return false;
        }

        _client?.Dropped(text);
        return true;
    }

    // ---- The clipboard ----

    Task<string?> ITerminalWidget.ReadAsync(bool selected, CancellationToken cancellationToken) => ClipboardText.ReadAsync(ClipboardOf(selected), cancellationToken);

    void ITerminalWidget.Write(bool selected, string text) => ClipboardOf(selected).Write(text);

    private Gdk.Clipboard ClipboardOf(bool selected) => selected ? PlatformView.GetDisplay().GetPrimaryClipboard() : PlatformView.GetDisplay().GetClipboard();

    // ---- A screen reader ----

    void ITerminalWidget.Speak(ShellSpoken spoken)
    {
        if (_spoken.Update(spoken, edit => TerminalArea.Tell(PlatformView, edit)))
        {
            TerminalArea.TellCaret(PlatformView);
        }
    }

    SpokenText ITerminalAreaOwner.Read()
    {
        if (!_isRead)
        {
            if (_picture is { } picture)
            {
                // The answer to this very question: nothing changed that would be told.
                _spoken.Update(SpokenText.Of(picture.Frame), static _ => { });
            }

            // Only now: had that thrown, the next question would find nothing and nobody asked.
            _isRead = true;

            // Not in GTK's call: the view does more than answer it.
            GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT, () =>
            {
                _client?.Read();
                return false;
            });
        }

        return _spoken;
    }
}

/// <summary>What a terminal's widget logs: never what is in it.</summary>
internal static partial class TerminalLog
{
    [LoggerMessage(EventId = 2320, Level = LogLevel.Warning, Message = "Drawing a shell failed ({Type}); what it was in is blank. Said once for each view")]
    public static partial void DrawingFailed(ILogger logger, string type);

    [LoggerMessage(EventId = 2321, Level = LogLevel.Error, Message = "Watching a shell failed ({Type}); it is shown as ended")]
    public static partial void WatchFailed(ILogger logger, string type);

    [LoggerMessage(EventId = 2322, Level = LogLevel.Error, Message = "A shell's view was taken out of the window and never released")]
    public static partial void NotReleased(ILogger logger);
}
