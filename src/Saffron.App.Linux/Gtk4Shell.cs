using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Core.Hosting;
using Saffron.Core.Notifications;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Notifications;
using Saffron.Platform.Linux.Windowing;
using Saffron.Platform.Startup;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Infrastructure;
using Saffron.UI.Shell;
using Saffron.UI.Terminal;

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

    // Read by the fidelity hooks, which a release build does not have, and for the link opener (feature 0036).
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
        if (_services.GetService<IUserNotifier>() is { } notifier && Gio.Application.GetDefault() is { } application)
        {
            // Feature 0037, AC-14: the main loop has just ended and the session bus is still there. A signal's quit goes through the engine's stop.
            application.OnShutdown += (_, _) => notifier.Close();
        }

        if (page.BindingContext is ShellViewModel shell)
        {
            // Feature 0037, AC-15: GTK activates an application's actions on its main loop, which is the UI thread.
            OpenThreadAction.Serve(window.Present, thread => _ = shell.OpenThreadAsync(thread));
            UserInput.Watch(window, shell.UserActed);
            if (options.FidelityFixture is { } fixture)
            {
                shell.FixtureName = fixture;
            }
        }

        Gtk4Stylesheet.Load(Gtk4Stylesheet.Build(StylesheetFor(palette)), error => StylesheetRejected(logger, error));
        chrome.Attach(window);
        if (_services.GetService<SaffronEngine>() is { } engine)
        {
            // Feature 0037, AC-4: a keychain unlocked in another program tells Saffron nothing, so a queue it holds looks again when the
            // user comes back. It returns at once, looks off this thread, never prompts and never throws. A fixture may have no engine.
            chrome.FocusGained = () => _ = engine.LookAgainForQueueAsync();
        }

        keyboard.IsWindowsInTerminal = static chord => ShellKeys.IsSaffrons(chord);
        FocusStaysWithWhatIsGone.Follow(window, KeyboardFocus.HasMoved); // feature 0047: Tab passed by what was beside a row that went
        keyboard.Attach(window);
        folders.Attach(window, page.Dispatcher);

        // Feature 0036, AC-14: the pull request's link opens through GTK's URI launcher, parented to this window. A fixture has none.
        _services.GetService<Saffron.Platform.Linux.Links.Gtk4LinkOpener>()?.Attach(window, page.Dispatcher);
        _services.GetService<Saffron.Platform.Linux.Links.Gtk4SignInPageOpener>()?.Attach(window, page.Dispatcher);
        _services.GetRequiredService<Saffron.Platform.Linux.Links.Gtk4FileOpener>().Attach(window, page.Dispatcher);
        _services.GetRequiredService<Saffron.Platform.Linux.Links.Gtk4ReplyLinkOpener>().Attach(window, page.Dispatcher);
        ScreenReader.Announce = text => ScreenReaderAnnouncementsAreNotWired.Announce(window, text);
        RegisterListKeys();
        AttachKeyboardStops(page);
        AttachPointerDrags(page);
        SelectionEndsWithItsLabel.SetColours(Rgba(palette.SelectionBg), Rgba(palette.TitleInk));
        AttachTextDrags(page);
        AttachDialogs(window);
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
        Buttons: [.. ButtonStates.Shapes.Select(shape => ButtonStyle(shape, palette))],
        FocusRingColour: Css(palette.FocusRing),
        FocusRingWidth: ButtonStates.FocusRingWidth,
        FocusRingGap: ButtonStates.FocusRingGap,
        DisabledOpacity: ButtonStates.DisabledOpacity,
        WindowCornerRadius: Metrics.Window.CornerRadius,
        WindowEdgeColour: Css(palette.WindowEdge),
        TextButtons:
        [
            TextButton(TextButtonKind.Raised, Hex(palette.SurfaceRaised), palette.TitleInk, palette),
            TextButton(TextButtonKind.Ghost, null, palette.TitleInk, palette),
            TextButton(TextButtonKind.GhostDanger, null, palette.Danger, palette),
            TextButton(TextButtonKind.GhostWarn, null, palette.Warn, palette, border: Transparent),
            TextButton(TextButtonKind.Filled, Hex(palette.Primary), palette.PrimaryFg, palette, border: Hex(palette.Primary)),
            TextButton(TextButtonKind.Plain, null, palette.TitleInk, palette, border: Transparent),
            TextButton(TextButtonKind.Danger, null, palette.Danger, palette, border: Css(palette.Danger)),
            TextButton(TextButtonKind.SmallRaised, Hex(palette.SurfaceRaised), palette.TitleInk, palette),
            TextButton(TextButtonKind.SmallGhostDanger, null, palette.Danger, palette),
            TextButton(TextButtonKind.SmallGhost, null, palette.TitleInk, palette, border: Transparent),
            TextButton(TextButtonKind.SmallFilled, Hex(palette.Primary), palette.PrimaryFg, palette, border: Hex(palette.Primary)),
            TextButton(TextButtonKind.TinyRaised, Hex(palette.SurfaceRaised), palette.TitleInk, palette),
            TextButton(TextButtonKind.TinyGhost, null, palette.TitleInk, palette, border: Transparent),
            TextButton(TextButtonKind.TinyFilled, Hex(palette.Primary), palette.PrimaryFg, palette, border: Hex(palette.Primary)),
        ],
        Fields:
        [
            new Gtk4FieldStyle(
                ControlClasses.Field,
                Metrics.Providers.FieldPaddingVertical, Metrics.Providers.FieldPaddingHorizontal, Metrics.Providers.FieldRadius, Metrics.Providers.FieldBorder,
                BorderHex: Hex(palette.BorderColor), FillHex: Hex(palette.Surface), InkHex: Hex(palette.TitleInk), PlaceholderHex: Hex(palette.TextSecondary),
                CaretHex: Hex(palette.Accent), Selection(palette), FocusBorderHex: Hex(palette.Accent)),
            new Gtk4FieldStyle(
                ControlClasses.ConnectionField,
                Metrics.Connections.FieldPaddingVertical, Metrics.Connections.FieldPaddingHorizontal, Metrics.Connections.FieldRadius, Metrics.Connections.FieldBorder,
                BorderHex: Hex(palette.BorderColor), FillHex: Hex(palette.SurfaceAlt), InkHex: Hex(palette.TitleInk), PlaceholderHex: Hex(palette.TextSecondary),
                CaretHex: Hex(palette.Accent), Selection(palette), FocusBorderHex: Hex(palette.Accent)),
            new Gtk4FieldStyle(
                ControlClasses.RuleField,
                Metrics.RuleEditor.FieldPaddingVertical, Metrics.RuleEditor.FieldPaddingHorizontal, Metrics.RuleEditor.FieldRadius, Metrics.RuleEditor.Border,
                BorderHex: Hex(palette.BorderColor), FillHex: Hex(palette.SurfaceAlt), InkHex: Hex(palette.TitleInk), PlaceholderHex: Hex(palette.TextSecondary),
                CaretHex: Hex(palette.Accent), Selection(palette), FocusBorderHex: Hex(palette.Accent)),
            new Gtk4FieldStyle(
                ControlClasses.SmallField,
                Metrics.Skills.SmallFieldPaddingVertical, Metrics.Skills.SmallFieldPaddingHorizontal, Metrics.Skills.SmallFieldRadius, Metrics.Skills.SmallFieldBorder,
                BorderHex: Hex(palette.BorderColor), FillHex: Hex(palette.Surface), InkHex: Hex(palette.TitleInk), PlaceholderHex: Hex(palette.TextSecondary),
                CaretHex: Hex(palette.Accent), Selection(palette), FocusBorderHex: Hex(palette.Accent)),
            new Gtk4FieldStyle(
                ControlClasses.SmallFieldRefused,
                Metrics.Skills.SmallFieldPaddingVertical, Metrics.Skills.SmallFieldPaddingHorizontal, Metrics.Skills.SmallFieldRadius, Metrics.Skills.SmallFieldBorder,
                BorderHex: Hex(palette.Danger), FillHex: Hex(palette.Surface), InkHex: Hex(palette.TitleInk), PlaceholderHex: Hex(palette.TextSecondary),
                CaretHex: Hex(palette.Accent), Selection(palette), FocusBorderHex: Hex(palette.Danger)),
            new Gtk4FieldStyle(
                ControlClasses.FilterField,
                PaddingVertical: 0, PaddingHorizontal: 0, CornerRadius: 0, BorderWidth: 0,
                BorderHex: Transparent, FillHex: Transparent, InkHex: Hex(palette.TitleInk), PlaceholderHex: Hex(palette.TextSecondary),
                CaretHex: Hex(palette.Accent), Selection(palette), FocusBorderHex: Transparent),
            new Gtk4FieldStyle(
                ControlClasses.BareField, PaddingVertical: 0, PaddingHorizontal: 0, CornerRadius: 0, BorderWidth: 0,
                BorderHex: Transparent, FillHex: Transparent, InkHex: Hex(palette.TitleInk), PlaceholderHex: Hex(palette.TextSecondary),
                CaretHex: Hex(palette.Accent), Selection(palette), FocusBorderHex: Transparent, DrawsFocusRing: false),
        ],
        TextAreas:
        [
            new Gtk4TextAreaStyle(
                ControlClasses.ReplyInput,
                Metrics.Composer.ReplyInputInsetVertical, Metrics.Composer.InputInsetHorizontal,
                InkHex: Hex(palette.TitleInk), CaretHex: Hex(palette.Accent), Selection(palette),
                LineHeight: Factor(TextStyles.ReplyInputLineHeight)),
            new Gtk4TextAreaStyle(
                ControlClasses.NewThreadInput,
                Metrics.Composer.NewThreadInputInsetVertical, Metrics.Composer.InputInsetHorizontal,
                InkHex: Hex(palette.TitleInk), CaretHex: Hex(palette.Accent), Selection(palette),
                LineHeight: Factor(TextStyles.NewThreadInputLineHeight)),
            new Gtk4TextAreaStyle(
                ControlClasses.DefinitionEditor,
                Metrics.Agents.EditorPaddingVertical, Metrics.Agents.EditorPaddingHorizontal,
                InkHex: Hex(palette.TextPrimary), CaretHex: Hex(palette.Accent), Selection(palette),
                LineHeight: Factor(TextStyles.DefinitionEditorLineHeight),
                PaddingLeft: Metrics.Agents.EditorPaddingLeft),
            new Gtk4TextAreaStyle(
                ControlClasses.ConnectionArguments, 0, 0,
                InkHex: Hex(palette.TitleInk), CaretHex: Hex(palette.Accent), Selection(palette),
                LineHeight: Factor(TextStyles.ConnectionArgumentsLineHeight)),
            new Gtk4TextAreaStyle(
                ControlClasses.CommitMessage, 0, 0,
                InkHex: Hex(palette.TitleInk), CaretHex: Hex(palette.Accent), Selection(palette),
                LineHeight: Factor(TextStyles.CommitEditorLineHeight)),
        ],
        ScrollBar: new Gtk4ScrollBarStyle(Css(palette.ScrollThumb), Metrics.Composer.ScrollBarWidth, Metrics.Composer.ScrollBarRadius, Metrics.ReplyTable.BarRoom),
        Selection: Selection(palette));

    /// <summary>
    /// A variant whose content draws its own fill changes that fill itself (<see cref="ContentButton.PointerState"/>),
    /// so the stylesheet paints no hover or pressed under it.
    /// </summary>
    private static Gtk4ButtonStyle ButtonStyle(ButtonVariantShape shape, SaffronPalette palette)
    {
        ButtonStateColours colours = ButtonStates.ColoursOf(shape.Kind, palette);
        return new Gtk4ButtonStyle(
            shape.Name,
            shape.CornerRadius,
            HoverColour: colours.ContentDrawsFill ? null : Css(colours.Hover),
            PressColour: colours.ContentDrawsFill ? null : Css(colours.Pressed),
            FocusColour: Css(colours.Focus),
            DisabledOpacity: shape.DisabledOpacity);
    }

    private const double InheritedLineHeight = 1.45;
    private const int FactorDecimals = 5;

    /// <summary>A CSS colour for a border or a fill that is not drawn.</summary>
    private const string Transparent = "transparent";

    private static Gtk4TextButtonStyle TextButton(TextButtonKind kind, string? fillHex, Color ink, SaffronPalette palette, string? border = null)
    {
        ButtonStateColours colours = ButtonStates.ColoursOf(ButtonStates.KindOf(kind), palette);
        bool small = kind is TextButtonKind.SmallRaised or TextButtonKind.SmallGhostDanger or TextButtonKind.SmallGhost or TextButtonKind.SmallFilled;
        bool tiny = kind is TextButtonKind.TinyRaised or TextButtonKind.TinyGhost or TextButtonKind.TinyFilled;
        return new Gtk4TextButtonStyle(
            ButtonStates.ClassOf(kind),
            tiny ? Metrics.TextButton.TinyPaddingVertical : small ? Metrics.TextButton.SmallPaddingVertical : Metrics.TextButton.PaddingVertical,
            tiny ? Metrics.TextButton.TinyPaddingHorizontal : small ? Metrics.TextButton.SmallPaddingHorizontal : Metrics.TextButton.PaddingHorizontal, Metrics.TextButton.Radius, Metrics.TextButton.Border,
            BorderHex: border ?? Hex(palette.BorderColor), FillHex: fillHex, InkHex: Hex(ink), LabelLineHeight: Factor(InheritedLineHeight),
            HoverColour: Css(colours.Hover), PressColour: Css(colours.Pressed));
    }

    private static Gtk4SelectionStyle Selection(SaffronPalette palette) =>
        new(Hex(palette.SelectionBg), Math.Round(palette.SelectionBg.Alpha, 2), Hex(palette.TitleInk));

    // Pango's factor multiplies the font's own line height, not the font size (backend gap 5).
    private static double Factor(double cssLineHeight) =>
        Math.Round(TextStyles.LineHeightFactor(cssLineHeight, TextRendering.Gtk4Pango), FactorDecimals);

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
            ContainersAreNotKeyboardStops.BuildCss(Css(_palette.FocusRing), ButtonStates.FocusRingWidth, ButtonStates.FocusRingGap),
            error => StylesheetRejected(logger, error));
        foreach (IVisualTreeElement element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
        {
            // One that is read by itself was made a stop with its handler, and says when it has the focus (a reply's table).
            if (element is View view && KeyboardStop.GetKeys(view) is not null && !KeyboardStop.GetIsRead(view) && view.Handler?.PlatformView is Gtk.Widget widget)
            {
                ContainersAreNotKeyboardStops.Attach(widget, focused => KeyboardStop.SetFocused(view, focused), KeyboardStop.GetRingOutside(view));
            }
        }

        VirtualList.IsScrolledByUser = () => keyboard.IsScrolling;
        KeyboardStop.IsMovedByUser = () => keyboard.IsMovingFocus;
        KeyboardStop.FocusRequested = static view => view.Handler?.PlatformView is Gtk.Widget widget && widget.GrabFocus();
        foreach (string key in KeyboardStop.KeyNamesOffered)
        {
            KeyChord chord = new(KeyModifiers.None, key);
            keyboard.Register(chord, () => KeyboardStop.Offer(chord));
        }

        // Only a stop that uses one takes it; anywhere else the key goes on to what has the focus.
        foreach (KeyChord chord in KeyboardStop.ChordsOffered)
        {
            keyboard.Register(chord, () => KeyboardStop.Offer(chord));
        }
    }

    // MAUI says neither where a held pointer goes nor whether Shift is held (feature 0044): the terminal's lines, its splitter and the panel's.
    private static void AttachPointerDrags(Page page)
    {
        foreach (IVisualTreeElement element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
        {
            if (element is View view && PointerDrag.GetDrag(view) is { } drag && view.Handler?.PlatformView is Gtk.Widget widget)
            {
                PointerDragsAreNotTold.Attach(
                    widget,
                    (x, y, windowX, windowY, shift) => drag.Began(new PointerSpot(x, y, windowY, shift) { WindowX = windowX }),
                    (x, y, windowX, windowY, shift) => drag.Moved(new PointerSpot(x, y, windowY, shift) { WindowX = windowX }),
                    drag.Ended,
                    drag.DoublePressed,
                    drag.ResizesRows ? PointerDragsAreNotTold.RowResizeCursor : drag.ResizesColumns ? PointerDragsAreNotTold.ColumnResizeCursor : null);
            }
        }
    }

    // A thread's selection is made over many labels, and over what can be pressed (feature 0048).
    private static void AttachTextDrags(Page page)
    {
        foreach (IVisualTreeElement element in ((IVisualTreeElement)page).GetVisualTreeDescendants())
        {
            if (element is View view && TextDrag.GetDrag(view) is { } drag && view.Handler?.PlatformView is Gtk.Widget widget)
            {
                APressOnTextIsTheWidgets.Attach(
                    widget,
                    (x, y, windowY, shift, count) => drag.Pressed(new PointerSpot(x, y, windowY, shift), count) switch
                    {
                        TextPress.Selects => PressTaken.Now,
                        TextPress.MayBecome => PressTaken.Later,
                        _ => PressTaken.No,
                    },
                    (x, y, windowY, shift) => drag.Moved(new PointerSpot(x, y, windowY, shift)),
                    drag.Released,
                    drag.Broken);
            }

            if (element is View menu && SecondPress.GetPressed(menu) is { } second && menu.Handler?.PlatformView is Gtk.Widget over)
            {
                ASecondPressIsTheWidgets.Attach(over, (x, y, windowY) => second(new PointerSpot(x, y, windowY, Shift: false)));
            }
        }
    }

    // A view that takes away what has the keyboard asks where it is (feature 0040).
    // A dialog drawn in the window gives keyboard focus back to the widget that had it (frame Dialogs), and Delete on a
    // focused side-panel row deletes its thread after asking (DQ-23).
    private void AttachDialogs(Gtk.Window window)
    {
        DialogHost.CaptureFocus = () => window.GetFocus() is { } widget ? () => FocusScrollsPastWhatIsTall.StayingPut(widget is Gtk.Text text ? text.GrabFocusWithoutSelecting : widget.GrabFocus) : null;
        KeyboardFocus.IsInPlatform = view => view.Handler?.PlatformView is Gtk.Widget widget && window.GetFocus() is { } focused
            && (focused.Handle.DangerousGetHandle() == widget.Handle.DangerousGetHandle() || focused.IsAncestor(widget));
        KeyboardFocus.HolderInPlatform = window.GetFocus;
        KeyboardFocus.LeaveInPlatform = () => window.SetFocus(null);
        KeyboardFocus.MoveFromInPlatform = (view, isBack) => view.Handler?.PlatformView is Gtk.Widget widget && TabBeginsAtTheFirstStop.MoveFrom(window, widget, isBack);
        KeyboardFocus.KeepOutInPlatform = (view, isOut) => KeyboardIsKeptOut.Set(window, view.Handler?.PlatformView as Gtk.Widget, isOut);
        KeyboardRing ring = new(window);
        KeyboardFocus.IsShownInPlatform = () => ring.IsShown;
        KeyboardFocus.KeepShownInPlatform = ring.Keep;
        KeyboardFocus.GiveToFieldInPlatform = view => view.Handler?.PlatformView is Gtk.Entry entry && entry.GrabFocusWithoutSelecting();
        KeyboardFocus.IsInTextInPlatform = () => window.GetFocus() is Gtk.Text or Gtk.TextView;
        KeyboardFocus.FieldInPlatform = () => window.GetFocus() switch
        {
            { } hidden when WhatAFieldWouldCopy.IsHidden(hidden) => FieldWithKeys.Password,
            { } field when WhatAFieldWouldCopy.HasSelection(field) => FieldWithKeys.Selected,
            Gtk.Text or Gtk.TextView => FieldWithKeys.NothingSelected,
            _ => FieldWithKeys.None,
        };
        KeyChord delete = new(KeyModifiers.None, KeyNames.Delete);
        keyboard.Register(delete, () => ContentButton.OfferDelete() || KeyboardStop.Offer(delete));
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

    private static Gdk.RGBA Rgba(Color color) => new() { Red = color.Red, Green = color.Green, Blue = color.Blue, Alpha = color.Alpha };

    private static string Hex(Color color) => string.Create(
        CultureInfo.InvariantCulture,
        $"#{Channel(color.Red):x2}{Channel(color.Green):x2}{Channel(color.Blue):x2}");

    /// <summary>A CSS colour: "#rrggbb" when opaque, else "rgba(r, g, b, a)".</summary>
    private static string Css(Color color) => color.Alpha >= 1
        ? Hex(color)
        : string.Create(CultureInfo.InvariantCulture, $"rgba({Channel(color.Red)}, {Channel(color.Green)}, {Channel(color.Blue)}, {Math.Round(color.Alpha, 3)})");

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
