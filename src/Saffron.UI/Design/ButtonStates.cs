using Saffron.UI.Controls;

namespace Saffron.UI.Design;

/// <summary>A button variant's name for the platform's styling and the corner radius its states are drawn with.</summary>
public sealed record ButtonVariantShape(ButtonVariant Variant, string Name, double CornerRadius, ButtonInk Ink = ButtonInk.Rail);

/// <summary>Which role a button's hover and pressed washes are mixed from: the ink of what it sits on.</summary>
public enum ButtonInk
{
    /// <summary>On the top bar or the rail, which are dark in every theme.</summary>
    Rail,

    /// <summary>On a surface or a panel.</summary>
    Title,

    /// <summary>On the primary fill.</summary>
    PrimaryFg,
}

/// <summary>A text-only button's look: a stock button with a stylesheet class (spike S6).</summary>
public enum TextButtonKind
{
    /// <summary>Pause, Replace token, Save token: the raised surface with a border.</summary>
    Raised,

    /// <summary>Events, Cancel: a border and no fill.</summary>
    Ghost,

    /// <summary>Disconnect, Delete: a border, no fill, the danger ink.</summary>
    GhostDanger,
}

/// <summary>
/// PLACEHOLDER interaction states. The frames draw no hover, pressed, focused or disabled state for any
/// button (design question DQ-7), so these are the smallest set that makes a button usable, built only from
/// existing roles: a wash of the button's own ink for hover and pressed, the plan's FocusRing role for
/// keyboard focus, and half opacity for disabled. Replace every value here when the designer draws the states.
/// </summary>
public static class PlaceholderButtonStates
{
    /// <summary>Hover: the button's ink at this alpha, under its content.</summary>
    public const double HoverWashAlpha = 0.08;

    /// <summary>Pressed: the button's ink at this alpha, under its content.</summary>
    public const double PressedWashAlpha = 0.16;

    public const double DisabledOpacity = 0.5;

    /// <summary>Keyboard focus: the frames' one focus treatment, <c>0 0 0 2px</c> of accent at 35% (FocusRing).</summary>
    public const double FocusRingWidth = 2;

    public static IReadOnlyList<ButtonVariantShape> Shapes { get; } =
    [
        new(ButtonVariant.TopBarToggle, "top-bar-toggle", Metrics.TopBar.ToggleRadius),
        new(ButtonVariant.CommandField, "command-field", Metrics.TopBar.CommandFieldRadius),
        new(ButtonVariant.WindowControl, "window-control", Metrics.FullyRounded),
        new(ButtonVariant.Rail, "rail", Metrics.Rail.ButtonRadius),
        new(ButtonVariant.RailAction, "rail-action", Metrics.Rail.ButtonRadius),
        new(ButtonVariant.SidePanelRow, "side-panel-row", Metrics.SidePanel.RowRadius, ButtonInk.Title),
        new(ButtonVariant.Chip, "chip", Metrics.Composer.ChipRadius, ButtonInk.Title),
        new(ButtonVariant.Primary, "primary", Metrics.Composer.SendButtonRadius, ButtonInk.PrimaryFg),
        new(ButtonVariant.Raised, "raised", Metrics.ApprovalCard.RaisedRadius, ButtonInk.Title),
        new(ButtonVariant.HeaderToggle, "header-toggle", Metrics.ThreadHeader.ButtonRadius, ButtonInk.Title),
        new(ButtonVariant.Segment, "segment", Metrics.DiffPanel.ScopeButtonRadius, ButtonInk.Title),
        new(ButtonVariant.FileRow, "file-row", Metrics.DiffPanel.FileRowRadius, ButtonInk.Title),
    ];

    /// <summary>The stylesheet class of each text-only button kind. None may repeat a name in <see cref="Shapes"/>.</summary>
    public static string ClassOf(TextButtonKind kind) => kind switch
    {
        TextButtonKind.Raised => ControlClasses.TextRaised,
        TextButtonKind.Ghost => ControlClasses.TextGhost,
        _ => ControlClasses.TextGhostDanger,
    };

    public static ButtonVariantShape ShapeOf(ButtonVariant variant) => Shapes.First(shape => shape.Variant == variant);
}
