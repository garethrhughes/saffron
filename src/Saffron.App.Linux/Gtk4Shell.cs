using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Windowing;
using Saffron.Platform.Startup;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;

namespace Saffron.App.Linux;

/// <summary>
/// Joins the UI's declarations to the GTK4 platform code once the page has native widgets: the generated
/// stylesheet, the window buttons, the key controller and the drag regions. The UI marks elements
/// (<see cref="WindowRegion"/>); the platform code works on widgets; only this head sees both.
/// </summary>
public sealed partial class Gtk4Shell(Gtk4WindowChrome chrome, Gtk4KeyboardService keyboard, LaunchOptions options, ILogger<Gtk4Shell> logger)
{
    private const double ChannelMax = 255;

#if SAFFRON_FIDELITY_HOOKS
    private const bool HasFidelityHooks = true;
#else
    private const bool HasFidelityHooks = false;
#endif

    private bool _attached;

    /// <summary>
    /// Call from the window's <c>Created</c> event: by then the backend has built the native widgets and
    /// shown the window (it raises no earlier public event, backend gap 20).
    /// </summary>
    public void Attach(Page page, SaffronPalette palette)
    {
        if (_attached)
        {
            return;
        }

        if ((page.Handler?.PlatformView as Gtk.Widget)?.GetRoot() is not Gtk.Window window)
        {
            NoNativeWindow(logger);
            return;
        }

        _attached = true;
        Gtk4Stylesheet.Load(Gtk4Stylesheet.Build(StylesheetFor(palette)), error => StylesheetRejected(logger, error));
        chrome.Attach(window);
        keyboard.Attach(window);
        AttachDragRegions(page, window);
        if (options.FidelityOutputDirectory is not null && !HasFidelityHooks)
        {
            FidelityHooksAbsent(logger);
        }

        AfterAttach(page, window);
    }

    /// <summary>Colours come from the generated palette and sizes from Metrics: nothing is written by hand.</summary>
    public static Gtk4StylesheetSpec StylesheetFor(SaffronPalette palette) => new(
        Buttons: [.. PlaceholderButtonStates.Shapes.Select(shape => new Gtk4ButtonStyle(shape.Name, shape.CornerRadius, Hex(palette.RailIconActive)))],
        FocusRingHex: Hex(palette.FocusRing),
        FocusRingAlpha: Math.Round(palette.FocusRing.Alpha, 2),
        FocusRingWidth: PlaceholderButtonStates.FocusRingWidth,
        HoverWashAlpha: PlaceholderButtonStates.HoverWashAlpha,
        PressedWashAlpha: PlaceholderButtonStates.PressedWashAlpha,
        DisabledOpacity: PlaceholderButtonStates.DisabledOpacity,
        WindowCornerRadius: Metrics.Window.CornerRadius);

    private static void AttachDragRegions(Page page, Gtk.Window window)
    {
        Dictionary<WindowRegionKind, List<Gtk.Widget>> widgets = new()
        {
            [WindowRegionKind.Drag] = [],
            [WindowRegionKind.Interactive] = [],
        };
        foreach (IVisualTreeElement element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
        {
            if (element is VisualElement visual && visual.Handler?.PlatformView is Gtk.Widget widget && WindowRegion.GetKind(visual) is not WindowRegionKind.None and var kind)
            {
                widgets[kind].Add(widget);
            }
        }

        foreach (Gtk.Widget region in widgets[WindowRegionKind.Drag])
        {
            Gtk4WindowDragRegion.Attach(region, window, widgets[WindowRegionKind.Interactive].Contains);
        }
    }

    private static string Hex(Color color) => string.Create(
        CultureInfo.InvariantCulture,
        $"#{Channel(color.Red):x2}{Channel(color.Green):x2}{Channel(color.Blue):x2}");

    private static int Channel(float value) => (int)Math.Round(value * ChannelMax, MidpointRounding.AwayFromZero);

    [LoggerMessage(EventId = 2000, Level = LogLevel.Error, Message = "The generated GTK stylesheet was rejected: {Error}")]
    private static partial void StylesheetRejected(ILogger logger, string error);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Error, Message = "The page has no native window; the window frame, keys and buttons are not wired")]
    private static partial void NoNativeWindow(ILogger logger);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Warning, Message = "A fidelity dump was asked for, but this build has no fidelity hooks")]
    private static partial void FidelityHooksAbsent(ILogger logger);

    /// <summary>The fidelity hooks, when this build has them.</summary>
    partial void AfterAttach(Page page, Gtk.Window window);
}
