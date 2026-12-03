using System.Runtime.InteropServices;
using CoreGraphics;
using Foundation;
using ObjCRuntime;

namespace Saffron.App;

/// <summary>
/// Places the macOS traffic lights inside the app's own 44px top bar (top-bar delta, section 3: 12px from the left,
/// centred in the bar), as Electron's trafficLightPosition does: the AppKit title-bar container is made as tall as
/// the bar and the three standard buttons are centred in it. AppKit lays them out again on resize, focus and full
/// screen, so they are placed again after each. Catalyst has no UIKit API for this; NSApplication, NSWindow and
/// NSView are reached through the Objective-C runtime by their public AppKit names.
/// </summary>
internal static class MacTrafficLights
{
    private const nint CloseButton = 0;
    private const nint MiniaturizeButton = 1;
    private const nint ZoomButton = 2;

    private static readonly string[] RelayoutNotifications =
    [
        "NSWindowDidResizeNotification",
        "NSWindowDidBecomeKeyNotification",
        "NSWindowDidResignKeyNotification",
        "NSWindowDidExitFullScreenNotification",
        "NSWindowDidEnterFullScreenNotification",
    ];

    private static readonly List<NSObject> Observers = [];
    private static double _barHeight;
    private static double _leading;

    /// <param name="barHeight">The top bar's height: the buttons are centred in it.</param>
    /// <param name="leading">From the window's left edge to the close button.</param>
    public static void Place(double barHeight, double leading)
    {
        _barHeight = barHeight;
        _leading = leading;
        if (Observers.Count == 0)
        {
            foreach (string name in RelayoutNotifications)
            {
                // After AppKit's own layout for the event, on the next turn of the main loop.
                Observers.Add(NSNotificationCenter.DefaultCenter.AddObserver(
                    new NSString(name),
                    _ => CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(PlaceInEveryWindow)));
            }
        }

        PlaceInEveryWindow();
    }

    private static void PlaceInEveryWindow()
    {
        NativeHandle appClass = Class.GetHandle("NSApplication");
        if (appClass == NativeHandle.Zero)
        {
            return;
        }

        IntPtr app = Msg.Send(appClass, Selector.GetHandle("sharedApplication"));
        if (Runtime.GetNSObject(Msg.Send(app, Selector.GetHandle("windows"))) is not NSArray windows)
        {
            return;
        }

        for (nuint i = 0; i < windows.Count; i++)
        {
            PlaceIn(windows.ValueAt(i));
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

        // The container sits at the top of the window in AppKit's bottom-up coordinates.
        CGRect windowFrame = Msg.SendRect(window, frameSelector);
        CGRect containerFrame = Msg.SendRect(container, frameSelector);
        containerFrame.Height = (nfloat)_barHeight;
        containerFrame.Y = windowFrame.Height - (nfloat)_barHeight;
        Msg.SendRectArg(container, Selector.GetHandle("setFrame:"), containerFrame);

        CGRect closeFrame = Msg.SendRect(close, frameSelector);
        nfloat spacing = Msg.SendRect(miniaturize, frameSelector).X - closeFrame.X;
        IntPtr setOrigin = Selector.GetHandle("setFrameOrigin:");
        IntPtr[] buttons = [close, miniaturize, zoom];
        for (int i = 0; i < buttons.Length; i++)
        {
            CGRect frame = Msg.SendRect(buttons[i], frameSelector);
            CGPoint origin = new((nfloat)_leading + (i * spacing), ((nfloat)_barHeight - frame.Height) / 2);
            Msg.SendPointArg(buttons[i], setOrigin, origin);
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
        public static extern void SendPointArg(IntPtr receiver, IntPtr selector, CGPoint arg);
    }
}
