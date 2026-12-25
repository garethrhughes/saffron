using System.Runtime.InteropServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// What the handler needs to know about the UI's content-button type, supplied by the head so this project
/// never references Saffron.UI.
/// </summary>
/// <param name="Activate">Called when the native button is clicked, or activated with Space or Enter.</param>
/// <param name="CssClass">The stylesheet class of the button's variant (see <see cref="Gtk4Stylesheet"/>).</param>
/// <param name="MappedProperties">Names of the view's properties that change the class or the name.</param>
/// <param name="PointerChanged">Told whether the pointer is over the button and whether it is pressed, each time either changes.</param>
/// <param name="FocusChanged">Told when keyboard focus enters (true) or leaves (false) the button.</param>
/// <param name="FocusVisibleChanged">
/// Told when focus on the button starts or stops being shown: GTK's focus-visible, set when focus came from the keyboard,
/// not a click (a tooltip shows at once then, DQ-92).
/// </param>
/// <param name="KeyboardActivate">
/// Called in place of <paramref name="Activate"/> when the click came from the button's activate signal (Space, Enter, or an
/// assistive technology's activate action), not a pointer (feature 0027, infosec L-1); null uses <paramref name="Activate"/>.
/// </param>
/// <param name="KeyShortcuts">
/// The button's keys as the menus spell them, given to GTK as the accessible key shortcuts (aria-keyshortcuts, DQ-92);
/// empty for none. <paramref name="KeyShortcutsProperty"/> names the property whose change re-reads it.
/// </param>
/// <param name="KeyboardPressBegan">Told at the activate signal, which GTK sends 250 ms before the click it brings (feature 0041).</param>
/// <param name="PointerPressBegan">Told as a pointer goes down on the button; <paramref name="Activate"/> comes when it is let go there.</param>
/// <param name="IsLink">Whether a screen reader is told that the button is a link; asked once, as the native button is made.</param>
public sealed record ContentButtonAdapter<TButton>(
    Action<TButton> Activate,
    Func<TButton, string> CssClass,
    IReadOnlyList<string> MappedProperties,
    Action<TButton, bool, bool>? PointerChanged = null,
    Action<TButton, bool>? FocusChanged = null,
    Action<TButton, bool>? FocusVisibleChanged = null,
    Func<TButton, string>? KeyShortcuts = null,
    string? KeyShortcutsProperty = null,
    Action<TButton>? KeyboardActivate = null,
    Func<TButton, bool>? IsLink = null,
    Action<TButton>? KeyboardPressBegan = null,
    Action<TButton>? PointerPressBegan = null)
    where TButton : ContentView;

/// <summary>
/// Stock MAUI <c>Button</c> is text plus an image and the GTK4 handler does not wire the image, so it only
/// covers text-only buttons (spike S6). Most buttons in the frames have content: an icon, a key cap, a
/// chevron. This maps a MAUI content view to a native <c>Gtk.Button</c> whose child is the content's native
/// widget, which keeps keyboard focus, Tab order, Space and Enter activation and the accessible role.
/// It also sets GTK's accessible label from <c>SemanticProperties.Description</c>: the backend maps that to
/// the accessible description, which leaves an icon-only button with no name.
/// </summary>
public sealed partial class ContentButtonHandler<TButton> : GtkViewHandler<TButton, Gtk.Button>
    where TButton : ContentView
{
    private const string AccessibleNameKey = "AccessibleName";
    private const string CssClassKey = "CssClass";

    private readonly ContentButtonAdapter<TButton> _adapter;
    private string? _appliedClass;
    private bool _focused;
    private bool _focusVisible;

    // Whether a click came from the keyboard (round 3, infosec L-4); a pointer press seen in the capture phase clears it.
    private readonly ClickOrigin _origin = new();
    private Gtk.GestureClick? _pointer;

    public ContentButtonHandler(ContentButtonAdapter<TButton> adapter)
        : base(CreateMapper(adapter))
    {
        _adapter = adapter;
    }

    public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        // Size the native child to the MAUI content; the stylesheet gives the button no padding, border or
        // minimum size of its own, so the button is exactly its content.
        if (VirtualView?.Content is IView content && PlatformView.GetChild() is { } child)
        {
            Size size = content.Measure(widthConstraint, heightConstraint);
            child.SetSizeRequest((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
            return size;
        }

        return base.GetDesiredSize(widthConstraint, heightConstraint);
    }

    public override void PlatformArrange(Rect rect)
    {
        base.PlatformArrange(rect);
        if (VirtualView?.Content is IView content)
        {
            content.Arrange(new Rect(0, 0, rect.Width, rect.Height));
        }
    }

    protected override Gtk.Button CreatePlatformView()
    {
        Gtk.Button button = Gtk.Button.New();
        button.AddCssClass(Gtk4Stylesheet.ButtonClass);
        if (VirtualView is { } view && _adapter.IsLink?.Invoke(view) == true)
        {
            // GTK takes a role only before the widget is first shown.
            GenericContainersHaveNoAccessibleName.SetRole(button.Handle.DangerousGetHandle(), GenericContainersHaveNoAccessibleName.NativeRole("link"));
        }

        return button;
    }

    protected override void ConnectHandler(Gtk.Button platformView)
    {
        base.ConnectHandler(platformView);
        platformView.OnClicked += OnClicked;
        platformView.OnActivate += OnActivate;
        platformView.OnUnrealize += OnUnrealize;
        platformView.OnStateFlagsChanged += OnStateFlagsChanged;

        // Watches presses only: it claims nothing, so the button's own gesture still handles the click.
        _pointer = Gtk.GestureClick.New();
        _pointer.SetButton(0);
        _pointer.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _pointer.OnPressed += OnPointerPressed;
        platformView.AddController(_pointer);
    }

    protected override void DisconnectHandler(Gtk.Button platformView)
    {
        platformView.OnClicked -= OnClicked;
        platformView.OnActivate -= OnActivate;
        platformView.OnUnrealize -= OnUnrealize;
        platformView.OnStateFlagsChanged -= OnStateFlagsChanged;
        if (_pointer is not null)
        {
            _pointer.OnPressed -= OnPointerPressed;
            platformView.RemoveController(_pointer);
            _pointer = null;
        }

        _origin.Forget();
        base.DisconnectHandler(platformView);
    }

    private static PropertyMapper<TButton, ContentButtonHandler<TButton>> CreateMapper(ContentButtonAdapter<TButton> adapter)
    {
        PropertyMapper<TButton, ContentButtonHandler<TButton>> mapper = new(ViewMapper)
        {
            [nameof(ContentView.Content)] = MapContent,
            [CssClassKey] = MapCssClass,
            [AccessibleNameKey] = MapAccessibleName,
            [SemanticProperties.DescriptionProperty.PropertyName] = MapAccessibleName,

            // Never the backend's reset of a cleared hint (the "needs you" pill): it crashes the AT-SPI bridge.
            [nameof(IView.Semantics)] = (handler, view) => AccessibleTextResetCrashes.Map(handler, view),
            [nameof(IToolTipElement.ToolTip)] = (handler, view) => AccessibleTextResetCrashes.MapTooltip(handler, view),
        };
        foreach (string property in adapter.MappedProperties)
        {
            mapper[property] = MapCssClass;
        }

        if (adapter.KeyShortcutsProperty is { } keys)
        {
            mapper[keys] = MapKeyShortcuts;
        }

        return mapper;
    }

    private static void MapContent(ContentButtonHandler<TButton> handler, TButton view)
    {
        if (view.Content is not IView content || handler.MauiContext is not { } context)
        {
            handler.PlatformView.SetChild(null);
            return;
        }

        Gtk.Widget child = (Gtk.Widget)content.ToPlatform(context);
        child.SetHalign(Gtk.Align.Fill);
        child.SetValign(Gtk.Align.Fill);
        handler.PlatformView.SetChild(child);
    }

    private static void MapCssClass(ContentButtonHandler<TButton> handler, TButton view)
    {
        string cssClass = handler._adapter.CssClass(view);
        if (handler._appliedClass == cssClass)
        {
            return;
        }

        if (handler._appliedClass is { } previous)
        {
            handler.PlatformView.RemoveCssClass(previous);
        }

        handler.PlatformView.AddCssClass(cssClass);
        handler._appliedClass = cssClass;
    }

    private static void MapAccessibleName(ContentButtonHandler<TButton> handler, TButton view)
    {
        if (SemanticProperties.GetDescription(view) is { Length: > 0 } name)
        {
            Gtk4Accessibility.SetLabel(handler.PlatformView, name);
        }

        AccessibleTextResetCrashes.MapTexts(handler, view);
    }

    private static void MapKeyShortcuts(ContentButtonHandler<TButton> handler, TButton view)
    {
        if (handler._adapter.KeyShortcuts?.Invoke(view) is { } keys)
        {
            Gtk4Accessibility.SetKeyShortcuts(handler.PlatformView, keys);
        }
    }

    // GTK's own hover (prelight) and pressed (active) flags, so the content follows exactly what the stylesheet's
    // :hover and :active would; a filled button's content hides anything the stylesheet paints under it.
    private void OnStateFlagsChanged(Gtk.Widget sender, Gtk.Widget.StateFlagsChangedSignalArgs args)
    {
        if (VirtualView is not { } view)
        {
            return;
        }

        Gtk.StateFlags flags = sender.GetStateFlags();
        _adapter.PointerChanged?.Invoke(view, flags.HasFlag(Gtk.StateFlags.Prelight), flags.HasFlag(Gtk.StateFlags.Active));
        bool focused = flags.HasFlag(Gtk.StateFlags.Focused);
        if (focused != _focused)
        {
            _focused = focused;
            _adapter.FocusChanged?.Invoke(view, focused);
        }

        bool focusVisible = focused && flags.HasFlag(Gtk.StateFlags.FocusVisible);
        if (focusVisible != _focusVisible)
        {
            _focusVisible = focusVisible;
            _adapter.FocusVisibleChanged?.Invoke(view, focusVisible);
        }
    }

    private void OnActivate(Gtk.Button sender, EventArgs args)
    {
        if (_origin.Activated() && VirtualView is { } view)
        {
            _adapter.KeyboardPressBegan?.Invoke(view);
        }
    }

    private void OnPointerPressed(Gtk.GestureClick sender, Gtk.GestureClick.PressedSignalArgs args)
    {
        _origin.PointerPressed();
        if (VirtualView is { } view)
        {
            _adapter.PointerPressBegan?.Invoke(view);
        }
    }

    private void OnUnrealize(Gtk.Widget sender, EventArgs args) => _origin.Forget();

    private void OnClicked(Gtk.Button sender, EventArgs args)
    {
        bool byKey = _origin.Clicked();
        if (VirtualView is not { } view)
        {
            return;
        }

        if (byKey && _adapter.KeyboardActivate is { } keyboard)
        {
            keyboard(view);
            return;
        }

        _adapter.Activate(view);
    }
}

/// <summary>
/// GirCore 0.8.1 has no public wrapper for setting an accessible property, and the backend reaches it by
/// reflection. This calls GTK's array form directly (the variadic form is not safe to call from managed code).
/// </summary>
public static partial class Gtk4Accessibility
{
    private const string GtkLibrary = "libgtk-4.so.1";
    private const string GObjectLibrary = "libgobject-2.0.so.0";

    // GTK_ACCESSIBLE_PROPERTY_KEY_SHORTCUTS and GTK_ACCESSIBLE_PROPERTY_LABEL in gtkenums.h.
    private const int AccessiblePropertyKeyShortcuts = 3;
    private const int AccessiblePropertyLabel = 4;

    // G_TYPE_STRING: fundamental type 16, shifted by G_TYPE_FUNDAMENTAL_SHIFT (2).
    private static readonly nuint StringType = 16 << 2;

    /// <summary>Sets the accessible name of <paramref name="widget"/>, as a screen reader announces it.</summary>
    public static void SetLabel(Gtk.Widget widget, string label) => SetText(widget, AccessiblePropertyLabel, label);

    /// <summary>Sets the keys that activate <paramref name="widget"/>, as a screen reader announces them (aria-keyshortcuts).</summary>
    public static void SetKeyShortcuts(Gtk.Widget widget, string keys) => SetText(widget, AccessiblePropertyKeyShortcuts, keys);

    /// <summary>
    /// Sets an accessible text property (GtkAccessibleProperty) of <paramref name="widget"/>. There is deliberately no reset:
    /// GTK 4.22's AT-SPI bridge crashes on one (<see cref="AccessibleTextResetCrashes"/>); a text that clears is set empty.
    /// </summary>
    public static void SetText(Gtk.Widget widget, int property, string text)
    {
        ArgumentNullException.ThrowIfNull(widget);
        GValue value = default;
        g_value_init(ref value, StringType);
        try
        {
            g_value_set_string(ref value, text);
            gtk_accessible_update_property_value(widget.Handle.DangerousGetHandle(), 1, ref property, ref value);
        }
        finally
        {
            g_value_unset(ref value);
        }
    }

    [LibraryImport(GtkLibrary)]
    private static partial void gtk_accessible_update_property_value(nint self, int count, ref int properties, ref GValue values);

    [LibraryImport(GObjectLibrary)]
    private static partial nint g_value_init(ref GValue value, nuint type);

    [LibraryImport(GObjectLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial void g_value_set_string(ref GValue value, string text);

    [LibraryImport(GObjectLibrary)]
    private static partial void g_value_unset(ref GValue value);

    /// <summary>GValue: a GType followed by two 64-bit data slots (gobject/gvalue.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GValue
    {
        public nuint Type;
        public ulong Data0;
        public ulong Data1;
    }
}
