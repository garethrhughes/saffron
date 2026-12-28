using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>
/// The variant of a restyled stock control (a text-only <see cref="Button"/>, an <see cref="Entry"/>, an
/// <see cref="Editor"/>). UI code only names the variant; each head turns it into its platform's styling
/// (on Linux a stylesheet class, spike S6).
/// </summary>
public static class ControlClasses
{
    public const string TextRaised = "text-raised";

    /// <summary>
    /// A wrapped label whose breaks inside a word add no hyphen: literal text, where a hyphen would read as part of it (the
    /// file view, DQ-198). On Linux, Saffron.Platform.Linux's LabelHyphenatesAtCharacterWraps.
    /// </summary>
    public const string NoHyphens = "no-hyphens";

    /// <summary>
    /// A <see cref="SelectableLabel"/> whose text is too long to select, read when its text is set, so it is given before that. On Linux,
    /// Saffron.Platform.Linux's SelectableLabelHandler.
    /// </summary>
    public const string NoSelection = "no-selection";

    /// <summary>
    /// A <see cref="SelectableLabel"/> that Tab passes by, one of many in something that is a stop itself (a reply's table): its text is selected and copied
    /// with the pointer. Also the scroll view of such a stop. On Linux, Saffron.Platform.Linux's SelectableLabelHandler and ContainersAreNotKeyboardStops.
    /// </summary>
    public const string NoStop = "no-stop";

    /// <summary>A part read by itself (<see cref="KeyboardStop.IsReadProperty"/>) that reaches the window's edge: its focus ring is inside its own. On Linux, ContainersAreNotKeyboardStops.</summary>
    public const string RingInside = "ring-inside";

    /// <summary>A small raised text button, 12 px in 5 by 10: a connection's Restart (Connections).</summary>
    public const string TextSmallRaised = "text-small-raised";

    /// <summary>A small text button with a border, no fill and the danger ink: a connection's Remove (Connections).</summary>
    public const string TextSmallGhostDanger = "text-small-ghost-danger";

    /// <summary>A small text button with no border and no fill: Cancel, Take it out (ConnectionsAdd).</summary>
    public const string TextSmallGhost = "text-small-ghost";

    /// <summary>A small filled text button: Save (ConnectionsAdd).</summary>
    public const string TextSmallFilled = "text-small-filled";

    /// <summary>The settings pages' buttons beside a row (SettingsProjectCommands, SettingsSandbox): 12 px in 4 by 9, raised, ghost and filled.</summary>
    public const string TextTinyRaised = "text-tiny-raised";
    public const string TextTinyGhost = "text-tiny-ghost";
    public const string TextTinyFilled = "text-tiny-filled";
    public const string TextGhost = "text-ghost";
    public const string TextGhostDanger = "text-ghost-danger";

    /// <summary>"Use this version anyway" (docs/design/ProvidersCard.dc.html, DQ-29): no fill, no visible border, warn ink.</summary>
    public const string TextGhostWarn = "text-ghost-warn";
    /// <summary>A filled text button: Quit on a start-up page.</summary>
    public const string TextFilled = "text-filled";
    /// <summary>A dialog's quiet button (Cancel): no border, no fill (docs/design/Dialogs.dc.html).</summary>
    public const string TextPlain = "text-plain";

    /// <summary>A dialog's destructive button: the danger ink and a danger border (docs/design/Dialogs.dc.html).</summary>
    public const string TextDanger = "text-danger";

    /// <summary>The Events view's filter field: no frame of its own, its border is drawn around it with the icon.</summary>
    public const string FilterField = "filter-field";

    /// <summary>The bordered single-line field (docs/design/Providers.dc.html, the Bedrock card's inputs).</summary>
    public const string Field = "field";

    /// <summary>The small bordered field (SkillsDetails): Add a file's box and the Git address boxes, 7 by 10, radius 8.</summary>
    public const string SmallField = "small-field";

    /// <summary>A <see cref="SmallField"/> whose text was refused: its border in <c>danger</c> (DQ-140).</summary>
    public const string SmallFieldRefused = "small-field-refused";

    /// <summary>A frameless field inside a box its owner draws: the popover's filter (DQ-48).</summary>
    public const string BareField = "bare-field";

    /// <summary>A connection's field (Connections): Geist Mono 12 on surface-alt, 8 by 10, radius 8.</summary>
    public const string ConnectionField = "connection-field";

    /// <summary>What counts as passing for a reviewer (CommitMessages, DQ-218): Geist Mono 12 on surface-alt, 6 by 10, radius 8.</summary>
    public const string RuleField = "rule-field";

    /// <summary>A connection's arguments, one on each line: no frame of its own, inside its bordered box.</summary>
    public const string ConnectionArguments = "connection-arguments";

    /// <summary>A thread's message box and the new-thread form's: no frame of its own; the frames give each its own line height.</summary>
    public const string ReplyInput = "reply-input";
    public const string NewThreadInput = "new-thread-input";

    /// <summary>The Agents and skills destination's Markdown view: its box is drawn by its owner (feature 0010).</summary>
    public const string DefinitionEditor = "definition-editor";

    /// <summary>The Commit panel's message and rule boxes (WsDone): no fill or inset of their own, inside their bordered box.</summary>
    public const string CommitMessage = "commit-message";

    public static readonly BindableProperty ClassProperty =
        BindableProperty.CreateAttached("Class", typeof(string), typeof(ControlClasses), null);

    public static string? GetClass(BindableObject control) => (string?)control.GetValue(ClassProperty);

    public static void SetClass(BindableObject control, string? value) => control.SetValue(ClassProperty, value);
}
