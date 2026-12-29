using System.Runtime.InteropServices;
using CoreGraphics;
using Foundation;
using ObjCRuntime;

namespace Saffron.App;

/// <summary>
/// Places the macOS traffic lights inside the app's own 44px top bar (top-bar delta, section 3: 12px from the left,
/// centred in the bar), as Electron's trafficLightPosition does: the AppKit title-bar container is made as tall as
/// the bar and the three standard buttons are centred in it. AppKit puts them back at every step of a resize, so they
/// are placed again as each view says its frame changed, before anything is drawn. In full screen AppKit moves them to
/// a strip of its own, where they are left alone. Catalyst has no UIKit API for this; NSApplication, NSWindow and
/// NSView are reached through the Objective-C runtime by their public AppKit names.
/// </summary>
internal static class MacTrafficLights
{
    private const nint CloseButton = 0;
    private const nint MiniaturizeButton = 1;
    private const nint ZoomButton = 2;

    private const nint FullScreenStyle = 1 << 14;

    private static readonly List<NSObject> ViewObservers = [];
    private static readonly HashSet<IntPtr> Watched = [];
    private static double _barHeight;
    private static double _leading;
    private static Action<bool> _tellFullScreen = _ => { };
    private static bool _isListening;
    private static NSObject? _window;
    private static NSObject? _closed;
    private static nfloat _spacing;
    private static bool _isPlacing;

    /// <summary>Called as the scene connects: from then on the lights of its window are kept in place, and of no other (an About or open panel).</summary>
    /// <param name="barHeight">The top bar's height: the buttons are centred in it.</param>
    /// <param name="leading">From the window's left edge to the close button.</param>
    /// <param name="tellFullScreen">Told whether the window is in full screen each time that is looked at, changed or not.</param>
    public static void Place(double barHeight, double leading, Action<bool> tellFullScreen)
    {
        _barHeight = barHeight;
        _leading = leading;
        _tellFullScreen = tellFullScreen;
        if (!_isListening)
        {
            _isListening = true;

            // Sent often, also to a window opened behind another app; what is in place is left alone.
            Observe("NSWindowDidUpdateNotification", _ => PlaceNow());

            // A button can't be moved while it is saying that it moved: the next one's move puts it right, and this the last.
            Observe("NSWindowDidResizeNotification", _ => PlaceNow());
            Observe("NSWindowWillCloseNotification", told => Forget(told.Object));
        }

        PlaceNow();
    }

    private static NSObject Observe(string name, Action<NSNotification> then, NSObject? sender = null) =>
        NSNotificationCenter.DefaultCenter.AddObserver(new NSString(name), then, sender);

    /// <summary>The app's window closes: the next one the scene opens is looked for, and this one, which AppKit may list a while longer, is not taken again.</summary>
    private static void Forget(NSObject? window)
    {
        if (_window is null || window?.Handle != _window.Handle)
        {
            return;
        }

        foreach (NSObject observer in ViewObservers)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        }

        ViewObservers.Clear();
        Watched.Clear();
        _closed = _window;
        _window = null;
    }

    /// <summary>The app's one window: no panel, and not the one that closed.</summary>
    private static NSObject? AppWindow()
    {
        NativeHandle appClass = Class.GetHandle("NSApplication");
        if (appClass == NativeHandle.Zero)
        {
            return null;
        }

        IntPtr app = Msg.Send(appClass, Selector.GetHandle("sharedApplication"));
        if (Runtime.GetNSObject(Msg.Send(app, Selector.GetHandle("windows"))) is not NSArray windows)
        {
            return null;
        }

        Class panel = new("NSPanel");
        for (nuint i = 0; i < windows.Count; i++)
        {
            IntPtr window = windows.ValueAt(i);
            if (Msg.SendNint(window, Selector.GetHandle("standardWindowButton:"), CloseButton) != IntPtr.Zero
                && Runtime.GetNSObject(window) is { } candidate && !candidate.IsKindOfClass(panel)
                && candidate.Handle != _closed?.Handle)
            {
                return candidate;
            }
        }

        return null;
    }

    private static void PlaceNow()
    {
        // No window yet as the scene connected: the first that updates brings it.
        _window ??= AppWindow();

        // Placing changes frames too, which is told here again.
        if (_window is null || _isPlacing)
        {
            return;
        }

        // Read from the window, not kept from its messages: AppKit sends none when it gives up going in or out.
        bool isFullScreen = (Msg.Send(_window.Handle, Selector.GetHandle("styleMask")) & FullScreenStyle) != 0;
        _tellFullScreen(isFullScreen);
        if (isFullScreen)
        {
            return;
        }

        _isPlacing = true;
        try
        {
            PlaceIn(_window.Handle);
        }
        finally
        {
            _isPlacing = false;
        }
    }

    private static void PlaceIn(IntPtr window)
    {
        IntPtr buttonSelector = Selector.GetHandle("standardWindowButton:");
        IntPtr close = Msg.SendNint(window, buttonSelector, CloseButton);
        IntPtr miniaturize = Msg.SendNint(window, buttonSelector, MiniaturizeButton);
        IntPtr zoom = Msg.SendNint(window, buttonSelector, ZoomButton);
        if (close == IntPtr.Zero || miniaturize == IntPtr.Zero || zoom == IntPtr.Zero)
        {
            return;
        }

        IntPtr frameSelector = Selector.GetHandle("frame");
        IntPtr superview = Selector.GetHandle("superview");
        IntPtr container = Msg.Send(Msg.Send(close, superview), superview);
        if (container == IntPtr.Zero)
        {
            return;
        }

        // AppKit's own spacing, read before any is moved: in the middle of its layout only some of them have been.
        if (_spacing == 0)
        {
            _spacing = Msg.SendRect(miniaturize, frameSelector).X - Msg.SendRect(close, frameSelector).X;
        }

        // The container sits at the top of the window in AppKit's bottom-up coordinates.
        CGRect containerFrame = Msg.SendRect(container, frameSelector);
        CGRect wanted = containerFrame;
        wanted.Height = (nfloat)_barHeight;
        wanted.Y = Msg.SendRect(window, frameSelector).Height - (nfloat)_barHeight;
        if (containerFrame != wanted)
        {
            Msg.SendRectArg(container, Selector.GetHandle("setFrame:"), wanted);
        }

        IntPtr[] buttons = [close, miniaturize, zoom];
        for (int i = 0; i < buttons.Length; i++)
        {
            CGRect frame = Msg.SendRect(buttons[i], frameSelector);
            CGPoint origin = new((nfloat)_leading + (i * _spacing), ((nfloat)_barHeight - frame.Height) / 2);
            if (frame.Location != origin)
            {
                Msg.SendPointArg(buttons[i], Selector.GetHandle("setFrameOrigin:"), origin);
            }
        }

        Watch(container);
        Array.ForEach(buttons, Watch);
    }

    /// <summary>Has <paramref name="view"/> say when its frame changes, which it does at once, inside AppKit's own layout.</summary>
    private static void Watch(IntPtr view)
    {
        if (Watched.Add(view))
        {
            Msg.SendBool(view, Selector.GetHandle("setPostsFrameChangedNotifications:"), 1);
            ViewObservers.Add(Observe("NSViewFrameDidChangeNotification", _ => PlaceNow(), Runtime.GetNSObject(view)));
        }
    }

    private static class Msg
    {
        [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
        public static extern IntPtr Send(IntPtr receiver, IntPtr selector);

        [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
        public static extern IntPtr SendNint(IntPtr receiver, IntPtr selector, nint arg);

        // arm64 returns CGRect in registers: plain objc_msgSend, no _stret.
        [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
        public static extern CGRect SendRect(IntPtr receiver, IntPtr selector);

        [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
        public static extern void SendRectArg(IntPtr receiver, IntPtr selector, CGRect arg);

        [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
        public static extern void SendBool(IntPtr receiver, IntPtr selector, byte arg);

        [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
        public static extern void SendPointArg(IntPtr receiver, IntPtr selector, CGPoint arg);
    }
}
