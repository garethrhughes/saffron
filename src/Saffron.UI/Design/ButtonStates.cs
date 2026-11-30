using Saffron.UI.Controls;

namespace Saffron.UI.Design;

/// <summary>A button variant's name for the platform's styling and the corner radius its states are drawn with.</summary>
public sealed record ButtonVariantShape(ButtonVariant Variant, string Name, double CornerRadius);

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
    ];

    public static ButtonVariantShape ShapeOf(ButtonVariant variant) => Shapes.First(shape => shape.Variant == variant);
}
