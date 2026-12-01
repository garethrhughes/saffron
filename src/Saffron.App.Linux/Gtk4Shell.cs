using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Windowing;
using Saffron.Platform.Startup;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Infrastructure;
using Saffron.UI.Shell;

namespace Saffron.App.Linux;

/// <summary>
/// Joins the UI's declarations to the GTK4 platform code once the page has native widgets: the generated
/// stylesheet, the window buttons, the key controller and the drag regions. The UI marks elements
/// (<see cref="WindowRegion"/>); the platform code works on widgets; only this head sees both.
/// </summary>
public sealed partial class Gtk4Shell(Gtk4WindowChrome chrome, Gtk4KeyboardService keyboard, Gtk4FolderPicker folders, LaunchOptions options, IServiceProvider services, ILogger<Gtk4Shell> logger)
{
    private const double ChannelMax = 255;

#if SAFFRON_FIDELITY_HOOKS
    private const bool HasFidelityHooks = true;
#else
    private const bool HasFidelityHooks = false;
#endif

    // Read by the fidelity hooks, which a release build does not have.
    private readonly IServiceProvider _services = services;
    private bool _attached;
    private Gtk.Window? _window;
    private SaffronPalette _palette = Themes.Default;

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
        _palette = palette;
        _window = window;
        Gtk4SingleInstance.ServePresent(window);
        if (options.FidelityFixture is { } fixture && page.BindingContext is ShellViewModel shell)
        {
            shell.FixtureName = fixture;
        }
        Gtk4Stylesheet.Load(Gtk4Stylesheet.Build(StylesheetFor(palette)), error => StylesheetRejected(logger, error));
        chrome.Attach(window);
        keyboard.Attach(window);
        folders.Attach(window, page.Dispatcher);
        ScreenReader.Announce = text => ScreenReaderAnnouncementsAreNotWired.Announce(window, text);
        RegisterListKeys();
        AttachKeyboardStops(page);
        AttachDragRegions(page, window);
        if (options.FidelityOutputDirectory is not null && !HasFidelityHooks)
        {
            FidelityHooksAbsent(logger);
        }

        AfterAttach(page, window);
    }

    /// <summary>Brings the app's window forward: what a second launch asks for.</summary>
    public void Present() => _window?.Present();

    /// <summary>Colours come from the generated palette and sizes from Metrics: nothing is written by hand.</summary>
    public static Gtk4StylesheetSpec StylesheetFor(SaffronPalette palette) => new(
        Buttons: [.. PlaceholderButtonStates.Shapes.Select(shape => new Gtk4ButtonStyle(shape.Name, shape.CornerRadius, Hex(InkOf(shape.Ink, palette))))],
        FocusRingHex: Hex(palette.FocusRing),
        FocusRingAlpha: Math.Round(palette.FocusRing.Alpha, 2),
        FocusRingWidth: PlaceholderButtonStates.FocusRingWidth,
        HoverWashAlpha: PlaceholderButtonStates.HoverWashAlpha,
        PressedWashAlpha: PlaceholderButtonStates.PressedWashAlpha,
        DisabledOpacity: PlaceholderButtonStates.DisabledOpacity,
        WindowCornerRadius: Metrics.Window.CornerRadius,
        TextButtons:
        [
            TextButton(TextButtonKind.Raised, Hex(palette.SurfaceRaised), palette.TitleInk, palette),
            TextButton(TextButtonKind.Ghost, null, palette.TitleInk, palette),
            TextButton(TextButtonKind.GhostDanger, null, palette.Danger, palette),
        ],
        Fields:
        [
            new Gtk4FieldStyle(
                ControlClasses.Field,
                Metrics.Providers.FieldPaddingVertical, Metrics.Providers.FieldPaddingHorizontal, Metrics.Providers.FieldRadius, Metrics.Providers.FieldBorder,
                BorderHex: Hex(palette.BorderColor), FillHex: Hex(palette.Surface), InkHex: Hex(palette.TitleInk), PlaceholderHex: Hex(palette.TextSecondary),
                CaretHex: Hex(palette.Accent), Selection(palette), FocusBorderHex: Hex(palette.Accent)),
        ],
        TextAreas:
        [
            new Gtk4TextAreaStyle(
                ControlClasses.ComposerInput,
                Metrics.Composer.InputInsetVertical, Metrics.Composer.InputInsetHorizontal,
                InkHex: Hex(palette.TitleInk), CaretHex: Hex(palette.Accent), Selection(palette),
                LineHeight: Factor(TextStyles.ComposerInputLineHeight)),
        ],
        EditorScrollBar: new Gtk4ScrollBarStyle(Hex(palette.SurfaceRaised), Metrics.Composer.ScrollBarWidth, Metrics.Composer.ScrollBarRadius));

    private const double InheritedLineHeight = 1.45;
    private const int FactorDecimals = 5;

    private static Gtk4TextButtonStyle TextButton(TextButtonKind kind, string? fillHex, Color ink, SaffronPalette palette) => new(
        PlaceholderButtonStates.ClassOf(kind),
        Metrics.TextButton.PaddingVertical, Metrics.TextButton.PaddingHorizontal, Metrics.TextButton.Radius, Metrics.TextButton.Border,
        BorderHex: Hex(palette.BorderColor), FillHex: fillHex, InkHex: Hex(ink), LabelLineHeight: Factor(InheritedLineHeight));

    private static Gtk4SelectionStyle Selection(SaffronPalette palette) =>
        new(Hex(palette.SelectionBg), Math.Round(palette.SelectionBg.Alpha, 2), Hex(palette.TitleInk));

    // Pango's factor multiplies the font's own line height, not the font size (backend gap 5).
    private static double Factor(double cssLineHeight) =>
        Math.Round(TextStyles.LineHeightFactor(cssLineHeight, TextRendering.Gtk4Pango), FactorDecimals);

    private static Color InkOf(ButtonInk ink, SaffronPalette palette) => ink switch
    {
        ButtonInk.Title => palette.TitleInk,
        ButtonInk.PrimaryFg => palette.PrimaryFg,
        _ => palette.RailIconActive,
    };

    // Page Up and Page Down page the thread; Home and End go to its ends with the primary modifier, so the
    // bare keys stay with the composer's text.
    private void RegisterListKeys()
    {
        (KeyChord Chord, ListKey Key)[] keys =
        [
            (new KeyChord(KeyModifiers.None, Gtk4KeyMap.PageUp), ListKey.PageUp),
            (new KeyChord(KeyModifiers.None, Gtk4KeyMap.PageDown), ListKey.PageDown),
            (new KeyChord(KeyModifiers.Primary, Gtk4KeyMap.Home), ListKey.Home),
            (new KeyChord(KeyModifiers.Primary, Gtk4KeyMap.End), ListKey.End),
        ];
        foreach ((KeyChord chord, ListKey key) in keys)
        {
            keyboard.Register(chord, () => VirtualList.KeyTarget?.HandleKey(key) ?? false);
        }
    }

    // The UI names its keyboard stops (KeyboardStop.Keys); the platform makes each one widget that takes focus and says
    // when it has it; the keys a stop may use are offered to the one in focus before anything else sees them. A stop
    // that uses none of them (no stop in focus, or not its key) leaves the key to the widget that has focus.
    private void AttachKeyboardStops(Page page)
    {
        ContainersAreNotKeyboardStops.LoadCss(
            ContainersAreNotKeyboardStops.BuildCss(Hex(_palette.FocusRing), Math.Round(_palette.FocusRing.Alpha, 2), PlaceholderButtonStates.FocusRingWidth),
            error => StylesheetRejected(logger, error));
        foreach (IVisualTreeElement element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
        {
            if (element is View view && KeyboardStop.GetKeys(view) is not null && view.Handler?.PlatformView is Gtk.Widget widget)
            {
                ContainersAreNotKeyboardStops.Attach(widget, focused => KeyboardStop.SetFocused(view, focused));
            }
        }

        KeyboardStop.FocusRequested = static view => view.Handler?.PlatformView is Gtk.Widget widget && widget.GrabFocus();
        foreach (string key in KeyboardStop.KeyNamesOffered)
        {
            KeyChord chord = new(KeyModifiers.None, key);
            keyboard.Register(chord, () => KeyboardStop.Offer(chord));
        }
    }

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
