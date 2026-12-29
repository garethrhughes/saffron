using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Design.Generated;

namespace Saffron.UI.Design;

/// <summary>A button variant's name for the platform's styling, the corner radius its states are drawn with, and its kind.</summary>
/// <param name="DisabledOpacity">
/// The button's opacity when disabled, for a variant whose content draws its own disabled look; null for the table's
/// <see cref="ButtonStates.DisabledOpacity"/>.
/// </param>
public sealed record ButtonVariantShape(ButtonVariant Variant, string Name, double CornerRadius, ButtonKind Kind, double? DisabledOpacity = null);

/// <summary>
/// The kinds of the designer's states table (DELTA-2026-12-01-design-answers.md, item 1, frame States). Each kind has
/// one rule for hover, pressed and focus; disabled is always half opacity with no hover.
/// </summary>
public enum ButtonKind
{
    /// <summary>Ghost, chip, row, icon: hover-wash and press-wash fills, the focus ring.</summary>
    Transparent,

    /// <summary>surface-raised with a border: the washes over the fill.</summary>
    Raised,

    /// <summary>The primary fill: primary-hover and primary-press.</summary>
    Filled,

    /// <summary>Danger text and border: danger at 12% and 20%.</summary>
    Danger,

    /// <summary>Top bar and rail icons: bar-hover, bar-press and the bar-focus ring.</summary>
    Bar,

    /// <summary>The rail's New thread tile: rail-action-hover and rail-action-press, the bar-focus ring.</summary>
    RailAction,

    /// <summary>The Linux window buttons: white at .20 and .28 over their resting .12, the bar-focus ring.</summary>
    WindowControl,

    /// <summary>
    /// A link (DQ-101): no wash; its face draws link, then link-hover and a 2 px underline when hovered or pressed
    /// (<see cref="Controls.LinkFace"/>); the focus ring.
    /// </summary>
    Link,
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

    /// <summary>Use this version anyway (DQ-29): a transparent border, no fill, the warn ink.</summary>
    GhostWarn,
    /// <summary>Quit on a start-up page: the primary fill and ink, a border of its own fill (DQ-24, frame Dialogs).</summary>
    Filled,

    /// <summary>A dialog's Cancel: no border, no fill (docs/design/Dialogs.dc.html).</summary>
    Plain,

    /// <summary>A dialog's destructive answer: the danger ink and border (docs/design/Dialogs.dc.html).</summary>
    Danger,

    /// <summary>A connection's Restart: <see cref="Raised"/> at 12 px (docs/design/Connections.dc.html).</summary>
    SmallRaised,

    /// <summary>A connection's Remove: <see cref="GhostDanger"/> at 12 px (docs/design/Connections.dc.html).</summary>
    SmallGhostDanger,

    /// <summary>The quiet choice beside a small raised or filled one (docs/design/ConnectionsAdd.dc.html).</summary>
    SmallGhost,

    /// <summary>Save under a field, where nothing beside it warns (docs/design/ConnectionsAdd.dc.html).</summary>
    SmallFilled,

    /// <summary><see cref="SmallRaised"/> in 4 by 9: Detect again, Add (SettingsProjectCommands, SettingsSandbox).</summary>
    TinyRaised,

    /// <summary><see cref="SmallGhost"/> in 4 by 9: Remove, Change, Clear (SettingsProjectCommands, SettingsSandbox).</summary>
    TinyGhost,

    /// <summary><see cref="SmallFilled"/> in 4 by 9: Save beside a project's command (SettingsProjectCommands).</summary>
    TinyFilled,
}

/// <summary>Where a button's pointer is: what its content's fill follows when the content draws the fill.</summary>
public enum ButtonPointerState
{
    Rest,
    Hover,
    Pressed,
}

/// <summary>
/// One kind's state colours. <see cref="Rest"/> is set when the button's content draws its own fill (filled,
/// raised, the New thread tile): a fill drawn by the content hides anything the native button paints under it,
/// so such content takes <see cref="Hover"/> and <see cref="Pressed"/> itself (<see cref="ContentButton.PointerState"/>).
/// </summary>
public sealed record ButtonStateColours(Color? Rest, Color Hover, Color Pressed, Color Focus)
{
    public bool ContentDrawsFill => Rest is not null;
}

/// <summary>
/// The designer's button states (DELTA-2026-12-01-design-answers.md, item 1). Focus shows for keyboard focus
/// only, as a solid ring <see cref="FocusRingWidth"/> wide and <see cref="FocusRingGap"/> outside the control,
/// following its radius; inside the Windows window buttons, which touch the window's edge.
/// </summary>
public static class ButtonStates
{
    public const double DisabledOpacity = 0.5;

    public const double FocusRingWidth = 2;

    public const double FocusRingGap = 2;

    public static IReadOnlyList<ButtonVariantShape> Shapes { get; } =
    [
        new(ButtonVariant.TopBarToggle, "top-bar-toggle", Metrics.TopBar.ToggleRadius, ButtonKind.Bar),
        new(ButtonVariant.CommandField, "command-field", Metrics.TopBar.CommandFieldRadius, ButtonKind.Bar),
        new(ButtonVariant.WindowControl, "window-control", Metrics.FullyRounded, ButtonKind.WindowControl),
        new(ButtonVariant.Rail, "rail", Metrics.Rail.ButtonRadius, ButtonKind.Bar),
        new(ButtonVariant.RailAction, "rail-action", Metrics.Rail.ButtonRadius, ButtonKind.RailAction),
        new(ButtonVariant.SidePanelRow, "side-panel-row", Metrics.SidePanel.RowRadius, ButtonKind.Transparent),
        new(ButtonVariant.Chip, "chip", Metrics.Composer.ChipRadius, ButtonKind.Transparent),
        new(ButtonVariant.Primary, "primary", Metrics.Composer.SendButtonRadius, ButtonKind.Filled),
        new(ButtonVariant.Raised, "raised", Metrics.ApprovalCard.RaisedRadius, ButtonKind.Raised),
        new(ButtonVariant.HeaderToggle, "header-toggle", Metrics.ThreadHeader.ButtonRadius, ButtonKind.Transparent),
        new(ButtonVariant.Segment, "segment", Metrics.DiffPanel.ScopeButtonRadius, ButtonKind.Transparent),
        new(ButtonVariant.FileRow, "file-row", Metrics.DiffPanel.FileRowRadius, ButtonKind.Transparent),
        new(ButtonVariant.DiffFileHeader, "diff-file-header", 0, ButtonKind.Transparent),
        new(ButtonVariant.TopBarPill, "top-bar-pill", Metrics.FullyRounded, ButtonKind.Bar),
        new(ButtonVariant.MenuRow, "menu-row", Metrics.PopupMenu.RowRadius, ButtonKind.Transparent),
        new(ButtonVariant.Link, "link", Metrics.Link.FocusRadius, ButtonKind.Link),
        new(ButtonVariant.SmallToggle, "small-toggle", Metrics.ReturnedBlock.ToggleRadius, ButtonKind.Transparent),
        new(ButtonVariant.FoldRow, "fold-row", Metrics.RoundsFold.Radius, ButtonKind.Transparent),
        new(ButtonVariant.CardGhost, "card-ghost", Metrics.ApprovalCard.RaisedRadius, ButtonKind.Transparent),
        new(ButtonVariant.StripPill, "strip-pill", Metrics.FullyRounded, ButtonKind.Transparent),
        new(ButtonVariant.RaisedPill, "raised-pill", Metrics.FullyRounded, ButtonKind.Raised),

        // WorkflowRows (DQ-124): a row that can't be chosen draws its words at 55% itself, so the button stays opaque.
        new(ButtonVariant.PopoverRow, "popover-row", Metrics.Popover.RowRadius, ButtonKind.Transparent, DisabledOpacity: 1),
        // A command row that cannot open (refused or denied) looks as any tool row; off, it is not a tab stop.
        new(ButtonVariant.CommandRow, "command-row", Metrics.ToolBox.RowRadius, ButtonKind.Transparent, DisabledOpacity: 1),
        new(ButtonVariant.SmallPrimary, "small-primary", Metrics.Terminal.SmallButtonRadius, ButtonKind.Filled),
        new(ButtonVariant.Switch, "switch", Metrics.CommitPanel.SwitchRadius, ButtonKind.Transparent),
    ];

    /// <summary>The stylesheet class of each text-only button kind. None may repeat a name in <see cref="Shapes"/>.</summary>
    public static string ClassOf(TextButtonKind kind) => kind switch
    {
        TextButtonKind.Raised => ControlClasses.TextRaised,
        TextButtonKind.Ghost => ControlClasses.TextGhost,
        TextButtonKind.GhostWarn => ControlClasses.TextGhostWarn,
        TextButtonKind.Filled => ControlClasses.TextFilled,
        TextButtonKind.Plain => ControlClasses.TextPlain,
        TextButtonKind.Danger => ControlClasses.TextDanger,
        TextButtonKind.SmallRaised => ControlClasses.TextSmallRaised,
        TextButtonKind.SmallGhostDanger => ControlClasses.TextSmallGhostDanger,
        TextButtonKind.SmallGhost => ControlClasses.TextSmallGhost,
        TextButtonKind.SmallFilled => ControlClasses.TextSmallFilled,
        TextButtonKind.TinyRaised => ControlClasses.TextTinyRaised,
        TextButtonKind.TinyGhost => ControlClasses.TextTinyGhost,
        TextButtonKind.TinyFilled => ControlClasses.TextTinyFilled,
        _ => ControlClasses.TextGhostDanger,
    };

    /// <summary>The kind of the states table a text-only button follows.</summary>
    public static ButtonKind KindOf(TextButtonKind kind) => kind switch
    {
        TextButtonKind.Raised or TextButtonKind.SmallRaised or TextButtonKind.TinyRaised => ButtonKind.Raised,
        TextButtonKind.Ghost or TextButtonKind.GhostWarn or TextButtonKind.Plain or TextButtonKind.SmallGhost or TextButtonKind.TinyGhost => ButtonKind.Transparent,
        TextButtonKind.Filled or TextButtonKind.SmallFilled or TextButtonKind.TinyFilled => ButtonKind.Filled,
        _ => ButtonKind.Danger,
    };

    public static ButtonVariantShape ShapeOf(ButtonVariant variant) => Shapes.First(shape => shape.Variant == variant);

    /// <summary>The states table, one row per kind, in <paramref name="palette"/>'s colours.</summary>
    public static ButtonStateColours ColoursOf(ButtonKind kind, SaffronPalette palette) => kind switch
    {
        ButtonKind.Raised => new(palette.SurfaceRaised, palette.RaisedHover, palette.RaisedPress, palette.FocusRing),
        ButtonKind.Filled => new(palette.Primary, palette.PrimaryHover, palette.PrimaryPress, palette.FocusRing),
        ButtonKind.Danger => new(null, palette.DangerHover, palette.DangerPress, palette.FocusRing),
        ButtonKind.Bar => new(null, palette.BarHover, palette.BarPress, palette.BarFocus),
        ButtonKind.RailAction => new(palette.RailAction, palette.RailActionHover, palette.RailActionPress, palette.BarFocus),
        ButtonKind.WindowControl => new(null, palette.TopBarControlHover, palette.TopBarControlPress, palette.BarFocus),
        ButtonKind.Link => new(palette.Link, palette.LinkHover, palette.LinkHover, palette.FocusRing),
        _ => new(null, palette.HoverWash, palette.PressWash, palette.FocusRing),
    };

    /// <summary>
    /// The resource key of the fill a content-drawn fill takes in <paramref name="state"/>, or null when the
    /// variant's content draws no fill and the native button paints the state.
    /// </summary>
    public static string? FillKeyOf(ButtonVariant variant, ButtonPointerState state) => (ShapeOf(variant).Kind, state) switch
    {
        (ButtonKind.Filled, ButtonPointerState.Rest) => "Color.Primary",
        (ButtonKind.Filled, ButtonPointerState.Hover) => "Color.PrimaryHover",
        (ButtonKind.Filled, ButtonPointerState.Pressed) => "Color.PrimaryPress",
        (ButtonKind.Raised, ButtonPointerState.Rest) => "Color.SurfaceRaised",
        (ButtonKind.Raised, ButtonPointerState.Hover) => "Color.RaisedHover",
        (ButtonKind.Raised, ButtonPointerState.Pressed) => "Color.RaisedPress",
        (ButtonKind.RailAction, ButtonPointerState.Rest) => "Color.RailAction",
        (ButtonKind.RailAction, ButtonPointerState.Hover) => "Color.RailActionHover",
        (ButtonKind.RailAction, ButtonPointerState.Pressed) => "Color.RailActionPress",
        _ => null,
    };
}
